namespace Hmi.Core;

/// <summary>批次更新事件——轮询结果经 Channel 管道分发给报警/趋势等下游订阅者（与技术方案 §7.2 对齐）。TagId 为分组.变量名（FullName）。</summary>
/// <param name="ScriptCascadeDepth">脚本级联深度：0 表示来自轮询/操作员等非脚本来源；每经过一次脚本写入 +1。
/// 达到 <c>ScriptExecutor.MaxCascadeDepth</c> 的更新不再触发 OnTagChange 脚本（联动循环熔断）。</param>
public readonly record struct BatchUpdate(
    string TagId,
    DataType DataType,
    object? Raw,
    double TransformedValue,
    Quality Quality,
    DateTime Timestamp,
    int ScriptCascadeDepth = 0
);
