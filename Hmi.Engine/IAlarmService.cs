using Hmi.Core;

namespace Hmi.Engine;

/// <summary>报警服务契约——管理报警全生命周期（评估/Ack/持久化/声光通知）</summary>
public interface IAlarmService
{
    /// <summary>报警变更事件（Raised / Cleared / Acknowledged）</summary>
    event Action<AlarmEvent>? OnAlarmChanged;

    /// <summary>加载报警定义并热更新评估器</summary>
    void LoadDefinitions(IEnumerable<AlarmDef> defs);

    /// <summary>启动报警服务（开始订阅 Channel 评估）</summary>
    void Start();

    /// <summary>停止报警服务</summary>
    void Stop();

    /// <summary>确认单个报警</summary>
    bool Ack(string alarmId, string operatorName);

    /// <summary>确认所有活跃报警，返回确认数量</summary>
    int AckAll(string operatorName);

    /// <summary>获取当前活跃报警列表</summary>
    IReadOnlyList<AlarmEvent> GetActiveAlarms();

    /// <summary>获取报警统计摘要</summary>
    AlarmStats GetStats();

    /// <summary>请求播放报警声音（由 UI 层实现）</summary>
    event Action<string?>? OnSoundRequested;

    /// <summary>请求停止报警声音（由 UI 层实现）</summary>
    event Action? OnSoundStopRequested;

    /// <summary>报警闪烁状态（由 UI 层 500ms 定时器翻转）</summary>
    bool IsBlinkActive { get; }
}
