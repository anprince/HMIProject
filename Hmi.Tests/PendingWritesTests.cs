using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 在途写入跟踪器测试——退出流程靠它在关闭进程前等待 fire-and-forget 的落库写入收尾，
/// 避免"最后一条审计/报警记录被 Shutdown 截断"。
/// </summary>
public class PendingWritesTests
{
    [Fact]
    public async Task DrainAsync_WithNoPendingWrites_ReturnsTrue()
    {
        var tracker = new PendingWritesTracker();

        Assert.True(await tracker.DrainAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task DrainAsync_WaitsForTrackedWritesToFinish()
    {
        var tracker = new PendingWritesTracker();
        var write = new TaskCompletionSource();
        tracker.Track(write.Task);

        var drain = tracker.DrainAsync(TimeSpan.FromSeconds(5));

        Assert.False(drain.IsCompleted); // 写入未结束前不得放行

        write.SetResult();

        Assert.True(await drain);
        Assert.Equal(0, tracker.InFlight);
    }

    [Fact]
    public async Task DrainAsync_TimesOut_WhenWriteNeverFinishes()
    {
        var tracker = new PendingWritesTracker();
        tracker.Track(new TaskCompletionSource().Task); // 永不完成的写入

        var drained = await tracker.DrainAsync(TimeSpan.FromMilliseconds(100));

        Assert.False(drained); // 超时返回 false，退出流程据此放弃等待
    }

    [Fact]
    public async Task DrainAsync_FaultedWrite_StillDrains()
    {
        var tracker = new PendingWritesTracker();
        tracker.Track(Task.FromException(new InvalidOperationException("write failed")));

        // 写入失败也必须出账，否则退出流程会一直等到超时
        Assert.True(await tracker.DrainAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, tracker.InFlight);
    }
}
