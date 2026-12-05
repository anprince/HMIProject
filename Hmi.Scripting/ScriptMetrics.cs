using System.Collections.Concurrent;
using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>单个脚本的累计运行统计（进程生命周期内累计，重载工程不清零）</summary>
public sealed class ScriptRunStats
{
    public long Executions;
    public long Failures;
    public long Abandoned;
    public long TotalExecutionMs;
    public long LastExecutedAtUtcTicks;
    public string? LastError;
    public long LastErrorAtUtcTicks;
}

/// <summary>
/// 脚本执行指标注册表：由 <see cref="CSharpScriptEngine.ExecuteAsync"/> 在每次执行后记录，
/// 供 Runtime 的 MCP script_status 工具与未来的监控面板查询。
/// 全部 Interlocked 计数，脚本热路径开销可忽略。
/// </summary>
public sealed class ScriptMetrics
{
    private readonly ConcurrentDictionary<string, ScriptRunStats> _stats = new();

    internal ScriptRunStats GetOrAdd(string scriptId) => _stats.GetOrAdd(scriptId, _ => new ScriptRunStats());

    /// <summary>全部脚本的统计快照（字典实例只增不减；LastError 为不可变字符串，共享安全）</summary>
    public IReadOnlyDictionary<string, ScriptRunStats> Snapshot() => _stats;
}

/// <summary>脚本运行状态条目（定义 + 引擎指标 + 隔离状态），MCP/监控面板的查询结果</summary>
public sealed record ScriptStatusEntry(
    string Id,
    string Name,
    ScriptTriggerType TriggerType,
    string? TriggerCondition,
    bool Enabled,
    bool Quarantined,
    long Executions,
    long Failures,
    long Abandoned,
    double AvgExecutionMs,
    DateTime? LastExecutedAtUtc,
    string? LastError,
    DateTime? LastErrorAtUtc);
