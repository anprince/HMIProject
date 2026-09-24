namespace Hmi.Core;

/// <summary>一个趋势采样点：值 + 采样时刻（Unix 毫秒）。</summary>
/// <remarks>
/// 放在 Hmi.Core 是为了让生产端（Hmi.Engine 的 TrendBuffer）与消费端（Hmi.Controls 的图表、
/// Hmi.Runtime 的推点）共用同一个类型，而不把 Controls 反向依赖到 Engine。
/// </remarks>
public readonly record struct TrendSample(double Value, long TimestampMs);
