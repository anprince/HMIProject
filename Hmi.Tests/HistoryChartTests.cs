using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 历史趋势：固定时间窗取数、Y 轴取值范围、状态文案，以及"曲线能被 RenderTargetBitmap 捕获"这条硬前提。
/// </summary>
/// <remarks>
/// 时间口径是本控件最容易静默出错的地方——按 UTC 建窗、按本地取数会让曲线整体偏一个时区差，
/// 界面上只是"数据看起来对不上"，所以窗口换算与投影都单独有断言。
/// </remarks>
public class HistoryChartTests
{
    private static HistoricalTrendWidget NewWidget(DateTime from, DateTime to, params string[] tags)
    {
        var widget = new HistoricalTrendWidget { Width = 280, Height = 150, From = from, To = to };
        widget.TagNames.AddRange(tags);
        return widget;
    }

    // ─── 时间窗与取值范围（纯计算） ───

    [Fact]
    public void IsRangeValid_RequiresEndAfterStart()
    {
        var t = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Local);

        Assert.True(HistoryChart.IsRangeValid(t, t.AddMinutes(1)));
        Assert.False(HistoryChart.IsRangeValid(t, t));                  // 零宽窗口画不出来
        Assert.False(HistoryChart.IsRangeValid(t, t.AddMinutes(-1)));
    }

    [Fact]
    public void ResolveWindow_UsesLocalTimeSemantics()
    {
        var from = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Unspecified);
        var to = from.AddHours(8);

        var (startMs, endMs) = HistoryChart.ResolveWindow(from, to);

        Assert.Equal(UnixTime.ToMilliseconds(from), startMs);
        Assert.Equal(UnixTime.ToMilliseconds(to), endMs);
        Assert.Equal(8 * 3600 * 1000L, endMs - startMs);
    }

    [Fact]
    public void ResolveLimits_FollowAutoScaleAndConfiguredBounds()
    {
        var widget = NewWidget(DateTime.Today, DateTime.Today.AddHours(1));

        // 自动缩放 + 未填 → 两端都自适应
        Assert.Equal(((double?)null, (double?)null), HistoryChart.ResolveLimits(widget));

        // 自动缩放 + 只填下限 → 只固定下限
        widget.YMin = 0;
        Assert.Equal(((double?)0, null), HistoryChart.ResolveLimits(widget));

        // 关闭自动缩放 + 未填 → 传统 0~100
        widget.AutoScale = false;
        widget.YMin = double.NaN;
        Assert.Equal(((double?)0, (double?)100), HistoryChart.ResolveLimits(widget));

        // 关闭自动缩放 + 填了值 → 按填的来
        widget.YMin = 5;
        widget.YMax = 95;
        Assert.Equal(((double?)5, (double?)95), HistoryChart.ResolveLimits(widget));
    }

    [Theory]
    [InlineData(10, 120)]      // 控件被拉得极小：仍给一个最小查询量，否则曲线几乎没有分辨率
    [InlineData(400, 400)]
    [InlineData(10000, 2000)]  // 控件极大：查询量封顶，避免一次拉几万个点
    public void ResolveMaxPointCount_ClampedToSaneRange(double width, int expected)
    {
        var widget = NewWidget(DateTime.Today, DateTime.Today.AddHours(1));
        widget.Width = width;

        Assert.Equal(expected, HistoryChart.ResolveMaxPointCount(widget));
    }

    [Fact]
    public void ResolveTimeLabelFormat_AddsDateForLongSpans()
    {
        Assert.Equal("HH:mm:ss", HistoryChart.ResolveTimeLabelFormat(60 * 60 * 1000L));      // 1 小时
        Assert.Equal("MM-dd HH:mm", HistoryChart.ResolveTimeLabelFormat(12 * 60 * 60 * 1000L)); // 12 小时：跨半天必须带日期
    }

    // ─── 状态文案 ───

    [Fact]
    public void BuildStatusText_CoversEachFailureMode()
    {
        var tags = new[] { "Speed" };

        Assert.Contains("未绑定变量", HistoryChart.BuildStatusText(Array.Empty<string>(), Array.Empty<int>(), false, true));
        Assert.Contains("时间范围不合法", HistoryChart.BuildStatusText(tags, new[] { 10 }, false, rangeValid: false));
        Assert.Contains("设计预览", HistoryChart.BuildStatusText(tags, Array.Empty<int>(), designMode: true, rangeValid: true));
        Assert.Contains("没有历史采样", HistoryChart.BuildStatusText(tags, new[] { 0 }, false, true));
        Assert.Contains("暂无采样数据", HistoryChart.BuildStatusText(new[] { "A", "B" }, new[] { 5, 0 }, false, true));

        // 有数据 → 不显示任何提示（提示是半透明浮层，会挡住曲线）
        Assert.Equal(string.Empty, HistoryChart.BuildStatusText(tags, new[] { 42 }, false, true));
    }

    // ─── 装配与可捕获性 ───

    [Fact]
    public void Apply_SetsWindowSeriesAndClearsStatus()
    {
        RunInSta(() =>
        {
            var now = DateTime.Now;
            var from = now.AddMinutes(-10);
            var widget = NewWidget(from, now, "Speed", "Temp");
            var host = Layout(HistoryChart.Create(widget, designMode: false), 280, 150);

            var series = new List<TrendSample>();
            for (var i = 0; i < 20; i++)
                series.Add(new TrendSample(100 + i, UnixTime.ToMilliseconds(from.AddSeconds(i * 30))));
            var second = new List<TrendSample> { new(7, UnixTime.ToMilliseconds(from.AddMinutes(1))) };

            HistoryChart.Apply(host, widget, new IReadOnlyList<TrendSample>[] { series, second });

            var plot = ScreenRenderer.FindTaggedChild<TrendPlot>(host, HistoryChart.ChartTag);
            Assert.NotNull(plot);
            Assert.Equal(UnixTime.ToMilliseconds(from), plot!.WindowStartMs);
            Assert.Equal(UnixTime.ToMilliseconds(now), plot.WindowEndMs);
            Assert.Equal(new[] { "Speed", "Temp" }, plot.Tags);
            Assert.Equal(2, plot.Series.Count);
            Assert.Equal(20, plot.Series[0].Count);
            Assert.Single(plot.Series[1]);
            Assert.Empty(plot.StatusText);   // 两条都有数据 → 不该有提示浮层挡在曲线上
        });
    }

    [Fact]
    public void Apply_InvalidRange_ShowsReadableReason()
    {
        RunInSta(() =>
        {
            var now = DateTime.Now;
            // 起止时间反了：不能画成空白让人猜
            var widget = NewWidget(now, now.AddHours(-1), "Speed");
            var host = Layout(HistoryChart.Create(widget, designMode: false), 280, 150);

            HistoryChart.Apply(host, widget, Array.Empty<IReadOnlyList<TrendSample>>());

            var plot = ScreenRenderer.FindTaggedChild<TrendPlot>(host, HistoryChart.ChartTag);
            Assert.Contains("时间范围不合法", plot!.StatusText);
        });
    }

    [Fact]
    public void HistoryChart_WithData_DrawsCurvePixels()
    {
        RunInSta(() =>
        {
            var now = DateTime.Now;
            var from = now.AddMinutes(-30);
            var widget = NewWidget(from, now, "Speed");
            var host = Layout(HistoryChart.Create(widget, designMode: false), 280, 150);

            var samples = new List<TrendSample>();
            for (var i = 0; i < 60; i++)
                samples.Add(new TrendSample(500 + i * 3, UnixTime.ToMilliseconds(from.AddSeconds(i * 30))));

            HistoryChart.Apply(host, widget, new IReadOnlyList<TrendSample>[] { samples });
            host.UpdateLayout();

            // 第一条曲线是 #2196F3；网格/刻度是灰色（三通道相等）不计入
            var curvePixels = CountPixels(host, 280, 150, (r, g, b) => b > r + 20 && b > g + 10);

            Assert.True(curvePixels > 30,
                $"历史曲线没画出可被 RenderTargetBitmap 捕获的像素（曲线色像素 {curvePixels} 个）——预览图与截图里就是空白");
        });
    }

    [Fact]
    public void HistoryChart_DesignMode_DrawsAxesAndHint()
    {
        RunInSta(() =>
        {
            var now = DateTime.Now;
            var widget = NewWidget(now.AddDays(-1), now, "Speed");
            var host = Layout(HistoryChart.Create(widget, designMode: true), 280, 150);

            var inkPixels = CountPixels(host, 280, 150, (r, g, b) => r < 245 || g < 245 || b < 245);

            Assert.True(inkPixels > 100, $"设计态没有画出坐标轴/网格/说明（非白像素 {inkPixels} 个）");
        });
    }

    [Fact]
    public void HistoryChart_DesignModeWithInvalidRange_StillRendersAxes()
    {
        RunInSta(() =>
        {
            // 新建控件若起止时间没填（或反了），设计画布上仍要有可读内容，不能是一片白
            var widget = new HistoricalTrendWidget { Width = 280, Height = 150 };
            var host = Layout(HistoryChart.Create(widget, designMode: true), 280, 150);

            var inkPixels = CountPixels(host, 280, 150, (r, g, b) => r < 245 || g < 245 || b < 245);

            Assert.True(inkPixels > 100, $"起止时间不合法时设计态变成了空白（非白像素 {inkPixels} 个）");
        });
    }

    private static FrameworkElement Layout(FrameworkElement element, double width, double height)
    {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        return element;
    }

    private static int CountPixels(FrameworkElement element, int width, int height, Func<byte, byte, byte, bool> predicate)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);

        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (predicate(pixels[i + 2], pixels[i + 1], pixels[i])) count++;   // Pbgra32：B,G,R,A
        return count;
    }

    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }
}
