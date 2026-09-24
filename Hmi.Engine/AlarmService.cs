using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>报警服务——包装 AlarmEvaluator + 持久化 + 声光调度</summary>
public sealed class AlarmService : IAlarmService, IDisposable
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly AlarmEvaluator _evaluator;
    private readonly IDataRecordRepository? _repository;
    private readonly ConcurrentDictionary<string, PendingAlarm> _pendingRecords = new(); // alarmId → in-progress record
    private Timer? _blinkTimer;
    private int _blinkTick;
    private volatile bool _hasUnackedActiveAlarm;

    /// <summary>
    /// 一次报警生命周期的历史行：记录对象 + 插入任务。
    /// 插入任务必须留着——UPDATE 按行 Id 定位，而行 Id 由插入回填，
    /// 因此更新要串在插入之后执行（见 <see cref="UpdateAfterInsertAsync"/>）。
    /// </summary>
    private sealed class PendingAlarm
    {
        public required AlarmRecord Record { get; init; }
        public required Task<long> InsertTask { get; init; }
    }

    public event Action<AlarmEvent>? OnAlarmChanged;
    public event Action<string?>? OnSoundRequested;
    public event Action? OnSoundStopRequested;

    public bool IsBlinkActive => _hasUnackedActiveAlarm && (_blinkTick % 2 == 0);

    public AlarmService(ChannelReader<BatchUpdate> reader,
                        IEnumerable<AlarmDef> defs,
                        IDataRecordRepository? repository = null)
    {
        _evaluator = new AlarmEvaluator(reader, defs);
        _repository = repository;
        _evaluator.OnEvent += HandleAlarmEvent;
    }

    public void LoadDefinitions(IEnumerable<AlarmDef> defs)
        => _evaluator.LoadDefinitions(defs);

    public void Start()
    {
        _evaluator.Start();
        _blinkTimer = new Timer(_ => { _blinkTick++; }, null, 500, 500);
        Logger.Info("AlarmService started");
    }

    public void Stop()
    {
        _evaluator.Stop();
        _blinkTimer?.Dispose();
        _blinkTimer = null;
        Logger.Info("AlarmService stopped");
    }

    public bool Ack(string alarmId, string operatorName)
    {
        // 落库统一由 OnAlarmAcknowledged 事件处理：单条确认与 AckAll 走同一条路径，
        // 以前这里单独写库、AckAll 却绕过了它，导致「全部确认」一条历史都不更新。
        var result = _evaluator.Ack(alarmId, operatorName);
        return result;
    }

    public int AckAll(string operatorName)
    {
        var count = _evaluator.AckAll(operatorName);
        if (count > 0) UpdateSoundState();
        return count;
    }

    public IReadOnlyList<AlarmEvent> GetActiveAlarms()
        => _evaluator.GetActiveAlarms().ToList();

    public AlarmStats GetStats()
        => _evaluator.GetStats();

    public void Dispose()
    {
        Stop();
    }

    // ─── 内部处理 ───

    private void HandleAlarmEvent(AlarmEvent evt)
    {
        switch (evt.Type)
        {
            case AlarmEventType.Raised:
                OnAlarmRaised(evt);
                break;
            case AlarmEventType.Cleared:
                OnAlarmCleared(evt);
                break;
            case AlarmEventType.Acknowledged:
                OnAlarmAcknowledged(evt);
                break;
        }
        OnAlarmChanged?.Invoke(evt);
    }

    private void OnAlarmRaised(AlarmEvent evt)
    {
        var record = new AlarmRecord
        {
            AlarmId = evt.AlarmId,
            Raised = evt.Timestamp,
            Value = evt.Value,
            Priority = evt.Priority,
            Message = evt.Message,
            GroupName = evt.Group
        };

        // 异步持久化（fire-and-forget，但失败要记日志而不是抛成未观察异常）
        var insertTask = _repository != null
            ? InsertSafeAsync(_repository, record)
            : Task.FromResult(0L);

        _pendingRecords[evt.AlarmId] = new PendingAlarm { Record = record, InsertTask = insertTask };

        // 更新声光状态
        _hasUnackedActiveAlarm = true;
        UpdateSoundState();
    }

    private void OnAlarmCleared(AlarmEvent evt)
    {
        if (_pendingRecords.TryRemove(evt.AlarmId, out var pending))
        {
            pending.Record.Cleared = evt.Timestamp;
            UpdateAfterInsert(pending);
        }
        UpdateSoundState();
    }

    private void OnAlarmAcknowledged(AlarmEvent evt)
    {
        // 单条确认与 AckAll 都会走到这里（AckAll 在评估器里逐条触发 Acknowledged 事件）
        if (_pendingRecords.TryGetValue(evt.AlarmId, out var pending))
        {
            pending.Record.Acked = evt.AckedAt ?? evt.Timestamp;
            pending.Record.Operator = evt.Operator;
            UpdateAfterInsert(pending);
        }
        UpdateSoundState();
    }

    /// <summary>插入历史行：给插入任务加异常兜底，避免 fire-and-forget 变成未观察异常</summary>
    private static async Task<long> InsertSafeAsync(IDataRecordRepository repository, AlarmRecord record)
    {
        try
        {
            return await repository.InsertAlarmRecordAsync(record).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "报警历史插入失败：{AlarmId}", record.AlarmId);
            return 0;
        }
    }

    /// <summary>排队更新：等插入完成（行 Id 已回填）后再 UPDATE，避免更新落到 Id=0 上而丢失</summary>
    private void UpdateAfterInsert(PendingAlarm pending)
    {
        var repository = _repository;
        if (repository == null) return;
        _ = UpdateAfterInsertAsync(repository, pending);
    }

    private static async Task UpdateAfterInsertAsync(IDataRecordRepository repository, PendingAlarm pending)
    {
        try
        {
            await pending.InsertTask.ConfigureAwait(false);
            await repository.UpdateAlarmRecordAsync(pending.Record).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "报警历史更新失败：{AlarmId}", pending.Record.AlarmId);
        }
    }

    private void UpdateSoundState()
    {
        var activeAlarms = _evaluator.GetActiveAlarms().ToList();
        _hasUnackedActiveAlarm = activeAlarms.Any(a => a.Type == AlarmEventType.Raised);

        if (_hasUnackedActiveAlarm)
        {
            // 找最高优先级的报警播放声音
            var topAlarm = activeAlarms
                .Where(a => a.Type == AlarmEventType.Raised)
                .OrderByDescending(a => a.Priority)
                .FirstOrDefault();

            var def = topAlarm != null ? _evaluator.GetDefinition(topAlarm.AlarmId) : null;
            OnSoundRequested?.Invoke(def?.SoundFile);
        }
        else
        {
            OnSoundStopRequested?.Invoke();
        }
    }
}
