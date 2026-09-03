using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Tests;

/// <summary>
/// HslDeviceDriver 写路径契约（2026-09-03 真异步化后锁定）：
/// 失败/取消一律返回 false 或提前终止，绝不抛异常逃逸（"失败隔离"铁律）。
/// 用预取消的 CancellationToken 验证取消守卫，无需真实 PLC（守卫在网络调用之前）。
/// </summary>
public class HslDeviceDriverTests
{
    private static HslDeviceDriver CreateDriver() => new(new DeviceConfig
    {
        Id = "UT_Hsl",
        PlcType = PlcType.ModbusTcp,
        Host = "127.0.0.1",
        Port = 1, // 不会真正连接：预取消的 ct 在网络调用之前就短路
    });

    [Fact]
    public async Task WriteAsync_PreCancelled_ReturnsFalseWithoutThrow()
    {
        var driver = CreateDriver();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var ok = await driver.WriteAsync("D0", 1, DataType.Int16, cts.Token);

        Assert.False(ok);
    }

    [Fact]
    public async Task WriteBatchAsync_PreCancelled_ReturnsZeroImmediately()
    {
        var driver = CreateDriver();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var refs = new[]
        {
            new TagRef("T1", "D0", DataType.Int16),
            new TagRef("T2", "D1", DataType.Int16),
        };
        var values = new object[] { 1, 2 };

        var count = await driver.WriteBatchAsync(refs, values, cts.Token);

        Assert.Equal(0, count);
    }
}
