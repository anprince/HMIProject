using System.Threading.Channels;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>M2 趋势缓冲测试——刷盘、历史查询</summary>
public class M2_TrendTests
{
    [Fact]
    public void TrendBuffer_AddAndGet_Works()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);

        buffer.Add("T1", 42.5);
        buffer.Add("T1", 43.0);

        var data = buffer.Get("T1");
        Assert.Equal(42.5, data[0]);
        Assert.Equal(43.0, data[1]);
    }

    [Fact]
    public void TrendBuffer_Snapshot_ReturnsAllTags()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 50);

        buffer.Add("A", 1.0);
        buffer.Add("B", 2.0);
        buffer.Add("C", 3.0);

        var snap = buffer.Snapshot().ToList();
        Assert.Equal(3, snap.Count);
    }

    [Fact]
    public void TrendBuffer_CircularBuffer_WrapsCorrectly()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 3);

        buffer.Add("X", 1.0);
        buffer.Add("X", 2.0);
        buffer.Add("X", 3.0);
        buffer.Add("X", 4.0); // wraps, overwrites pos 0

        var data = buffer.Get("X");
        Assert.Equal(4.0, data[0]); // newest at wrapped pos
        Assert.Equal(2.0, data[1]);
        Assert.NotEqual(1.0, data[0]); // overwritten
    }

    [Fact]
    public async Task TrendBuffer_Configure_FiltersTags()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);
        buffer.Configure(new[] { "TagA" });
        buffer.Start();

        await channel.Writer.WriteAsync(new BatchUpdate("TagA", DataType.Double, 10.0, 10.0, Quality.Good, DateTime.UtcNow));
        await channel.Writer.WriteAsync(new BatchUpdate("TagB", DataType.Double, 20.0, 20.0, Quality.Good, DateTime.UtcNow));
        await Task.Delay(100);

        buffer.Stop();
        channel.Writer.TryComplete();

        var dataA = buffer.Get("TagA");
        var dataB = buffer.Get("TagB");
        Assert.Equal(10.0, dataA[0]);
        Assert.Empty(dataB); // TagB not tracked
    }

    [Fact]
    public void TrendBuffer_BadQuality_NotRecorded()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);
        buffer.Configure(new[] { "T1" });
        buffer.Start();

        // Write a bad quality update
        channel.Writer.TryWrite(new BatchUpdate("T1", DataType.Double, null, 99.0, Quality.Bad, DateTime.UtcNow));

        // Give it time
        Task.Delay(50).Wait();
        buffer.Stop();

        // Bad quality should be filtered
        var data = buffer.Get("T1");
        Assert.All(data, d => Assert.Equal(0, d));
    }

    [Fact]
    public void TrendBuffer_TrackedTags_Available()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);
        buffer.Configure(new[] { "V1", "V2" });

        Assert.Equal(2, buffer.TrackedTags.Count);
        Assert.Contains("V1", buffer.TrackedTags);
        Assert.Contains("V2", buffer.TrackedTags);
    }
}
