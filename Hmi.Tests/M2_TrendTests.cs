using System.Threading.Channels;
using Hmi.Controls;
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
    public async Task TrendBuffer_BadQuality_NotRecorded()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);
        buffer.Configure(new[] { "T1" });
        buffer.Start();

        // 坏质量样本 + 紧随其后的好样本：通道有序，好样本出现即证明消费者已处理过坏样本，
        // 否则"没消费"与"被过滤"无法区分（旧写法用固定延时 + 空集合断言，空集合恒真）
        channel.Writer.TryWrite(new BatchUpdate("T1", DataType.Double, null, 99.0, Quality.Bad, DateTime.UtcNow));
        channel.Writer.TryWrite(new BatchUpdate("T1", DataType.Double, 1.0, 1.0, Quality.Good, DateTime.UtcNow));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (buffer.SampleCount("T1") == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        buffer.Stop();

        Assert.Equal(1, buffer.SampleCount("T1"));
        var last = buffer.GetLast("T1");
        Assert.NotNull(last);
        Assert.Equal(1.0, last!.Value.Value);
        Assert.DoesNotContain(99.0, buffer.Get("T1"));   // 坏质量样本一个槽位都没占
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

    // ─── 时间正序读取器（GetRecent / GetLast / SampleCount）───

    /// <summary>构造确定性的时间戳：第 i 个样本的采样时刻。</summary>
    private static DateTime At(int i)
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return start.AddSeconds(i);
    }

    [Fact]
    public void TrendBuffer_GetRecent_ReturnsChronologicalOrder()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);

        for (var i = 0; i < 5; i++) buffer.Add("T", i + 1.0, At(i));

        var recent = buffer.GetRecent("T", 10);

        Assert.Equal(5, recent.Count);
        Assert.Equal(new[] { 1.0, 2.0, 3.0, 4.0, 5.0 }, recent.Select(s => s.Value));
        // 时间戳也必须严格递增（图表按时间轴画，顺序错了会画出回折线）
        Assert.True(recent.Zip(recent.Skip(1)).All(p => p.First.TimestampMs < p.Second.TimestampMs));
    }

    [Fact]
    public void TrendBuffer_GetRecent_AfterWrap_ReturnsNewestInOrder()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 3);   // 容量 3，写 5 个必然回绕

        for (var i = 0; i < 5; i++) buffer.Add("T", i + 1.0, At(i));

        var recent = buffer.GetRecent("T", 3);

        Assert.Equal(new[] { 3.0, 4.0, 5.0 }, recent.Select(s => s.Value));
        Assert.Equal(5, recent[^1].Value);

        // 回绕后不能再拿"整容量的旧数组"当数据源：那会把已被覆盖的槽当成新样本
        Assert.Equal(3, buffer.SampleCount("T"));
    }

    [Fact]
    public void TrendBuffer_GetRecent_ClipsToMaxPoints()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);

        for (var i = 0; i < 20; i++) buffer.Add("T", i, At(i));

        var recent = buffer.GetRecent("T", 4);

        Assert.Equal(new[] { 16.0, 17.0, 18.0, 19.0 }, recent.Select(s => s.Value));
    }

    [Fact]
    public void TrendBuffer_GetRecent_UnknownTagOrBadCount_ReturnsEmpty()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 100);

        Assert.Empty(buffer.GetRecent("没有这个变量", 10));
        Assert.Empty(buffer.GetRecent("T", 0));
        Assert.Empty(buffer.GetRecent("T", -5));
    }

    [Fact]
    public void TrendBuffer_GetLast_ReturnsNewest_OrNull()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var buffer = new TrendBuffer(channel.Reader, 3);

        Assert.Null(buffer.GetLast("T"));
        Assert.Equal(0, buffer.SampleCount("T"));

        for (var i = 0; i < 5; i++) buffer.Add("T", i + 1.0, At(i));

        var last = buffer.GetLast("T");
        Assert.NotNull(last);
        Assert.Equal(5.0, last!.Value.Value);
        Assert.Equal(new DateTimeOffset(At(4)).ToUnixTimeMilliseconds(), last.Value.TimestampMs);
    }

    // ─── 画面上的趋势变量收集（给 TrendBuffer.Configure 用）───

    [Fact]
    public void Screen_GetTrendTagNames_CollectsOnlyMultiValueBindings()
    {
        var screen = new Screen { Name = "S1", Width = 800, Height = 600 };
        screen.Widgets.Add(new RealtimeTrendWidget { TagNames = { "Speed", "Temp" }, X = 10, Y = 10 });
        // 单值绑定与直接地址不该进趋势缓冲（按变量分配环形缓冲，无关变量不该占用）
        screen.Widgets.Add(new LedWidget { TagName = "Unrelated" });
        screen.Widgets.Add(new RectangleWidget { Name = "装饰" });

        var names = Screen.GetTrendTagNames(new[] { screen });

        Assert.Equal(2, names.Count);
        Assert.Contains("Speed", names);
        Assert.Contains("Temp", names);
        Assert.DoesNotContain("Unrelated", names);
    }

    [Fact]
    public void Screen_GetTrendTagNames_RecursesIntoGroupContainers()
    {
        var group = new GroupContainerWidget { Name = "组" };
        group.Children.Add(new RealtimeTrendWidget { TagNames = { "Inner" } });

        var screen = new Screen { Name = "S1" };
        screen.Widgets.Add(group);

        var names = Screen.GetTrendTagNames(new[] { screen });

        Assert.Single(names);
        Assert.Contains("Inner", names);
    }
}
