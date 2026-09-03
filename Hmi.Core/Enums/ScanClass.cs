namespace Hmi.Core;

/// <summary>采集扫描类（周期 ms）</summary>
public enum ScanClass : int
{
    Fast   = 100,
    Normal = 200,
    Slow   = 500,
    Event  = 0   // 非周期采集，事件驱动
}
