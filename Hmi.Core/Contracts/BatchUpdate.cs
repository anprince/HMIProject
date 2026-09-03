namespace Hmi.Core;

/// <summary>批次更新事件——轮询结果经 Channel 管道分发给报警/趋势等下游订阅者（与技术方案 §7.2 对齐）。TagId 为分组.变量名（FullName）。</summary>
public readonly record struct BatchUpdate(
    string TagId,
    DataType DataType,
    object? Raw,
    double TransformedValue,
    Quality Quality,
    DateTime Timestamp
);
