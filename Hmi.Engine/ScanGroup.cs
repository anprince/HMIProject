using Hmi.Core;

namespace Hmi.Engine;

/// <summary>一个扫描类 = 一组 TagRef + 采集周期</summary>
public sealed class ScanGroup
{
    public string Id { get; } = Guid.NewGuid().ToString();
    public string DeviceId { get; init; } = "";
    public int PeriodMs { get; init; } = 200;
    public List<TagRef> RefList { get; init; } = new();
}
