using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>报警评估器——订阅 Channel&lt;BatchUpdate&gt;，逐条匹配报警条件，含延迟触发+回差清除+Ack确认（与技术方案 §7.2 对齐）</summary>
public sealed class AlarmEvaluator
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly ChannelReader<BatchUpdate> _reader;
    private List<AlarmDef> _defs;
    private readonly ConcurrentDictionary<string, AlarmState> _states = new(); // alarmId -> state
    private readonly ConcurrentQueue<AlarmEvent> _eventQueue = new();
    private CancellationTokenSource? _cts;

    public event Action<AlarmEvent>? OnEvent;

    public AlarmEvaluator(ChannelReader<BatchUpdate> reader, IEnumerable<AlarmDef> defs)
    {
        _reader = reader;
        _defs = defs.ToList();
    }

    /// <summary>热更新报警定义列表</summary>
    public void LoadDefinitions(IEnumerable<AlarmDef> defs)
    {
        _defs = defs.ToList();
        Logger.Info("AlarmEvaluator reloaded {Count} definitions", _defs.Count);
    }

    /// <summary>启动后台评估循环（从 Channel 消费 BatchUpdate）</summary>
    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = ProcessLoopAsync(_cts.Token);
        Logger.Info("AlarmEvaluator started with {Count} definitions", _defs.Count);
    }

    /// <summary>停止评估循环</summary>
    public void Stop()
    {
        _cts?.Cancel();
        Logger.Info("AlarmEvaluator stopped");
    }

    private async Task ProcessLoopAsync(CancellationToken ct)
    {
        var tagToAlarms = _defs
            .Where(d => !string.IsNullOrEmpty(d.GetBindingKey()))
            .GroupBy(d => d.GetBindingKey()!)
            .ToDictionary(g => g.Key, g => g.ToList());

        try
        {
            await foreach (var update in _reader.ReadAllAsync(ct))
            {
                if (!tagToAlarms.TryGetValue(update.TagId, out var alarms)) continue;

                var value = update.TransformedValue;
                foreach (var def in alarms)
                {
                    EvaluateSingle(def, value, update.Quality, update.Timestamp);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "AlarmEvaluator process loop error");
        }
    }

    /// <summary>评估单个报警定义（公开方法，用于测试和手动触发）</summary>
    public void EvaluateSingle(AlarmDef def, double value, Quality quality, DateTime? timestamp = null)
    {
        if (!def.Enabled) return;
        if (quality != Quality.Good) return;

        var now = timestamp ?? DateTime.UtcNow;
        var state = _states.GetOrAdd(def.Id, _ => new AlarmState());

        // BitOn/BitOff 按位判断
        double checkValue = value;
        if ((def.Condition == CompareOp.BitOn || def.Condition == CompareOp.BitOff) && def.BitIndex.HasValue)
        {
            checkValue = ((int)value >> def.BitIndex.Value) & 1;
        }

        // RateOfChange 使用前次值
        double? prevVal = (def.Condition == CompareOp.RateOfChange) ? state.PreviousValue : null;
        bool conditionMet = CheckCondition(def.Condition, checkValue, def.Threshold, prevVal);

        // 保存当前值（RateOfChange 下次使用）
        state.PreviousValue = value;

        // ─── 延迟触发逻辑 ───
        if (conditionMet)
        {
            if (state.ConditionFirstMetAt == null)
                state.ConditionFirstMetAt = now; // 记录条件首次满足时间

            if (state.Active) return; // 已经触发，不需要重复

            // 检查延迟是否已满足
            if (def.DelayMs > 0)
            {
                var elapsed = (now - state.ConditionFirstMetAt.Value).TotalMilliseconds;
                if (elapsed < def.DelayMs) return; // 延迟未满足
            }

            // 触发报警
            state.Active = true;
            state.Acked = false;
            state.AckedAt = null;
            state.AckOperator = null;
            state.TriggeredAt = now;
            var evt = new AlarmEvent
            {
                AlarmId = def.Id,
                Message = def.Message,
                Priority = def.Priority,
                TagName = def.GetBindingKey() ?? "",
                Value = value,
                Timestamp = now,
                Type = AlarmEventType.Raised,
                Group = def.Group
            };
            _eventQueue.Enqueue(evt);
            OnEvent?.Invoke(evt);
            Logger.Info("Alarm RAISED: {Id} Tag={Tag} Value={Value} Priority={Priority}", def.Id, def.GetBindingKey(), value, def.Priority);
        }
        else
        {
            // 条件不再满足，重置延迟计时器
            state.ConditionFirstMetAt = null;

            if (!state.Active) return;

            // ─── 回差/死区清除逻辑 ───
            if (def.Deadband > 0 && !IsClearWithDeadband(def.Condition, value, def.Threshold, def.Deadband))
                return; // 还在死区内，不清除

            // 清除报警
            state.Active = false;
            state.Acked = false;
            state.AckedAt = null;
            state.AckOperator = null;
            var evt = new AlarmEvent
            {
                AlarmId = def.Id,
                Message = def.Message,
                Priority = def.Priority,
                TagName = def.GetBindingKey() ?? "",
                Value = value,
                Timestamp = now,
                Type = AlarmEventType.Cleared,
                Group = def.Group
            };
            _eventQueue.Enqueue(evt);
            OnEvent?.Invoke(evt);
            Logger.Info("Alarm CLEARED: {Id} Tag={Tag} Value={Value}", def.Id, def.GetBindingKey(), value);
        }
    }

    /// <summary>确认报警</summary>
    public bool Ack(string alarmId, string operatorName)
    {
        if (!_states.TryGetValue(alarmId, out var state)) return false;
        if (!state.Active) return false;
        if (state.Acked) return false;

        state.Acked = true;
        var now = DateTime.UtcNow;
        state.AckedAt = now;
        state.AckOperator = operatorName;
        var evt = new AlarmEvent
        {
            AlarmId = alarmId,
            Type = AlarmEventType.Acknowledged,
            Timestamp = now,
            Operator = operatorName,
            AckedAt = now,
            Group = GetDefinition(alarmId)?.Group
        };
        _eventQueue.Enqueue(evt);
        OnEvent?.Invoke(evt);
        Logger.Info("Alarm ACKED: {Id} by {Operator}", alarmId, operatorName);
        return true;
    }

    /// <summary>确认所有活跃报警</summary>
    public int AckAll(string operatorName)
    {
        int count = 0;
        foreach (var alarmId in _states.Where(kv => kv.Value.Active && !kv.Value.Acked).Select(kv => kv.Key).ToList())
        {
            if (Ack(alarmId, operatorName))
                count++;
        }
        return count;
    }

    /// <summary>检查条件是否满足（含回差/死区反逻辑）</summary>
    private static bool IsClearWithDeadband(CompareOp op, double value, double threshold, double deadband) => op switch
    {
        CompareOp.Greater       => value <= threshold - deadband,
        CompareOp.GreaterEqual  => value < threshold - deadband,
        CompareOp.Less          => value >= threshold + deadband,
        CompareOp.LessEqual     => value > threshold + deadband,
        CompareOp.Equal         => Math.Abs(value - threshold) > deadband,
        CompareOp.BitOn         => Math.Abs(value - 1) > 0.001,
        CompareOp.BitOff        => Math.Abs(value) > 0.001,
        CompareOp.RateOfChange  => Math.Abs(value) <= deadband,
        _ => true
    };

    private static bool CheckCondition(CompareOp op, double value, double threshold, double? previousValue = null) => op switch
    {
        CompareOp.Greater => value > threshold,
        CompareOp.GreaterEqual => value >= threshold,
        CompareOp.Less => value < threshold,
        CompareOp.LessEqual => value <= threshold,
        CompareOp.Equal => Math.Abs(value - threshold) < 0.001,
        CompareOp.BitOn => Math.Abs(value - 1) < 0.001,
        CompareOp.BitOff => Math.Abs(value) < 0.001,
        CompareOp.RateOfChange => previousValue.HasValue && Math.Abs(value - previousValue.Value) > threshold,
        _ => false
    };

    /// <summary>获取所有活跃报警事件</summary>
    public IEnumerable<AlarmEvent> GetActiveAlarms()
    {
        foreach (var (alarmId, state) in _states)
        {
            if (!state.Active) continue;
            var def = _defs.FirstOrDefault(d => d.Id == alarmId);
            yield return new AlarmEvent
            {
                AlarmId = alarmId,
                Type = state.Acked ? AlarmEventType.Acknowledged : AlarmEventType.Raised,
                Message = def?.Message ?? "",
                Priority = def?.Priority ?? 0,
                TagName = def?.GetBindingKey() ?? "",
                Timestamp = state.TriggeredAt ?? DateTime.MinValue,
                // 确认时间/操作人取真实记录：以前填的是触发时间和常量 "ack"，
                // 报警列表与历史控件显示出来的确认信息因此是假的。
                Operator = state.Acked ? state.AckOperator : null,
                AckedAt = state.Acked ? state.AckedAt : null,
                Group = def?.Group
            };
        }
    }

    /// <summary>获取活跃报警统计</summary>
    public AlarmStats GetStats()
    {
        var active = _states.Values.Count(s => s.Active);
        var acked = _states.Values.Count(s => s.Active && s.Acked);
        var unacked = _states.Values.Count(s => s.Active && !s.Acked);
        var byPriority = _states
            .Where(kv => kv.Value.Active)
            .GroupBy(kv => _defs.FirstOrDefault(d => d.Id == kv.Key)?.Priority ?? 0)
            .ToDictionary(g => g.Key, g => g.Count());

        return new AlarmStats(active, acked, unacked, byPriority, _defs.Count);
    }

    public AlarmEvent? Dequeue() => _eventQueue.TryDequeue(out var e) ? e : null;

    /// <summary>获取报警定义（用于 AlarmService 查询）</summary>
    public AlarmDef? GetDefinition(string alarmId) => _defs.FirstOrDefault(d => d.Id == alarmId);

    /// <summary>内部状态记录</summary>
    private sealed class AlarmState
    {
        public bool Active;
        public bool Acked;
        public DateTime? ConditionFirstMetAt;  // 延迟计时起始点
        public DateTime? TriggeredAt;          // 实际触发时间
        public DateTime? AckedAt;              // 真实确认时间（未确认为 null）
        public string? AckOperator;            // 确认操作人
        public double? PreviousValue;          // 前次值（RateOfChange 用）
    }
}

/// <summary>报警统计</summary>
public readonly record struct AlarmStats(int ActiveCount, int AckedCount, int UnackedCount, Dictionary<int, int> ByPriority, int TotalDefinitions);

public enum AlarmEventType { Raised, Cleared, Acknowledged }

public sealed class AlarmEvent
{
    public string AlarmId { get; set; } = "";
    public string Message { get; set; } = "";
    public int Priority { get; set; }
    public string TagName { get; set; } = "";
    public double Value { get; set; }
    public DateTime Timestamp { get; set; }
    public AlarmEventType Type { get; set; }
    public string? Operator { get; set; }
    public DateTime? AckedAt { get; set; }

    /// <summary>报警类别（取自 <see cref="AlarmDef.Group"/>，可空；落库后供历史报警按类别过滤）</summary>
    public string? Group { get; set; }
}
