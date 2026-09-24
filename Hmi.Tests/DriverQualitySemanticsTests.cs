using System.Net;
using System.Net.Sockets;
using Hmi.Core;
using Hmi.Drivers;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// 读失败的质量位语义（统一口径）：
/// · 请求已下发但拿不到可用数据（断线 / 超时 / 无响应 / 响应非法）→ <see cref="Quality.CommError"/>；
/// · 请求根本没发出（数据类型不支持等定义问题）→ <see cref="Quality.Bad"/>。
/// <para>
/// 回归背景：原先协议失败分支给 Bad、未连接分支给 CommError，同一次断线会先出现 Bad，
/// 等连续整批失败把 _connected 置 false 之后才变 CommError（现场表现为"先显示坏值，数秒后才报通信错误"）。
/// </para>
/// </summary>
public class DriverQualitySemanticsTests
{
    /// <summary>
    /// 黑洞端点：接受 TCP 连接但永不回包 —— 模拟"连着但读不到数据"（断线/超时的第一现场）。
    /// 此时 _connected 仍为 true，读数走的是协议失败分支（回归要覆盖的正是这一支）。
    /// </summary>
    [Fact]
    public async Task ProtocolFailure_ReportsCommError_UnsupportedType_ReportsBad()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = listener.AcceptTcpClientAsync();

        try
        {
            var config = new DeviceConfig
            {
                Id = "BlackHole",
                Name = "BlackHole",
                PlcType = PlcType.XinJE,
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 300,
                Options = { ["Station"] = "1" }
            };

            await using var driver = new HslDeviceDriver(config);
            await driver.ConnectAsync();
            Assert.True(driver.IsConnected, $"黑洞端点应能建立 TCP 连接：{driver.LastError}");

            // ① 未支持的数据类型：请求根本没发出去 → Bad（定义问题，不是通信问题）
            var unsupported = await driver.ReadBatchAsync(new[] { new TagRef("T1", "D0", (DataType)999) })
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(Quality.Bad, unsupported[0].Quality);

            // ② 已下发但无响应（超时）：必须报 CommError，而不是 Bad
            var timedOut = await driver.ReadBatchAsync(new[] { new TagRef("T2", "D0", DataType.Int16) })
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(Quality.CommError, timedOut[0].Quality);
        }
        finally
        {
            // 收尾：Stop 会让未完成的 accept 以异常结束，统一在延续里释放连接并观察异常
            _ = accepted.ContinueWith(
                t =>
                {
                    if (t.IsCompletedSuccessfully) t.Result.Dispose();
                    else _ = t.Exception;
                },
                TaskScheduler.Default);
            listener.Stop();
        }
    }
}
