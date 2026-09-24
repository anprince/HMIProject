using Hmi.Engine;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// 重连退避策略：指数退避 1s 起、上限 10s。
/// <para>
/// 上限从 60s 降到 10s 的原因：退避过长时，线路恢复后要等满当前退避才会再试一次连接——
/// 实测 60s 上限下出现过"线路恢复后仍等 15.4s 才回 Good"，现场操作员无法接受；
/// 10s 上限保证离线期间最坏 10s 内必再试一次（代价是永久失联设备每 10s 一次连接尝试）。
/// </para>
/// </summary>
public class ReconnectBackoffTests
{
    [Fact]
    public void ReconnectDelay_DoublesFromOneSecond()
    {
        Assert.Equal(1_000, DeviceManager.ReconnectDelayMs(0));
        Assert.Equal(2_000, DeviceManager.ReconnectDelayMs(1));
        Assert.Equal(4_000, DeviceManager.ReconnectDelayMs(2));
        Assert.Equal(8_000, DeviceManager.ReconnectDelayMs(3));
    }

    [Fact]
    public void ReconnectDelay_CapsAt10Seconds()
    {
        Assert.Equal(10_000, DeviceManager.ReconnectDelayMs(4));
        Assert.Equal(10_000, DeviceManager.ReconnectDelayMs(10));
        Assert.Equal(10_000, DeviceManager.ReconnectDelayMs(1000));
    }

    [Fact]
    public void ReconnectDelay_NegativeAttempt_TreatedAsFirstAttempt()
    {
        Assert.Equal(1_000, DeviceManager.ReconnectDelayMs(-5));
    }
}
