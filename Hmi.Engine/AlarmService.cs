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
    private readonly ConcurrentDictionary<string, AlarmRecord> _pendingRecords = new(); // alarmId → in-progress record
    private Timer? _blinkTimer;
    private int _blinkTick;
    private volatile bool _hasUnackedActiveAlarm;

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
        var result = _evaluator.Ack(alarmId, operatorName);
        if (result)
        {
            // 更新持久化记录（UPDATE 而非 INSERT）
            if (_pendingRecords.TryGetValue(alarmId, out var record))
            {
                record.Acked = DateTime.UtcNow;
                record.Operator = operatorName;
                _ = _repository?.UpdateAlarmRecordAsync(record);
            }
            UpdateSoundState();
        }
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
            Message = evt.Message
        };
        _pendingRecords[evt.AlarmId] = record;

        // 异步持久化
        if (_repository != null)
            _ = _repository.InsertAlarmRecordAsync(record);

        // 更新声光状态
        _hasUnackedActiveAlarm = true;
        UpdateSoundState();
    }

    private void OnAlarmCleared(AlarmEvent evt)
    {
        if (_pendingRecords.TryRemove(evt.AlarmId, out var record))
        {
            record.Cleared = evt.Timestamp;
            // 更新数据库记录（UPDATE 而非 INSERT）
            if (_repository != null)
                _ = _repository.UpdateAlarmRecordAsync(record);
        }
        UpdateSoundState();
    }

    private void OnAlarmAcknowledged(AlarmEvent evt)
    {
        UpdateSoundState();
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
