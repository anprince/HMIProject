using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 实时趋势的纯计算部分（投影、Y 轴范围、状态文案）与"能被 RenderTargetBitmap 捕获"这条硬前提。
/// </summary>
/// <remarks>
/// <para>
/// 为什么要钉住"可捕获"：设计预览 PNG、离线预览、运行端截图全都通过 RenderTargetBitmap 出图。
/// 实测 LiveCharts 的 <c>CartesianChart</c>（LiveChartsCore.SkiaSharpView.WPF 2.0.5）在这条路径上
/// 画出 0 个非白像素——有数据、有明确轴范围也一样，于是"曲线在屏幕上或许看得见，
/// 但在任何截图与预览里永远是空的"。因此绘制改为纯 WPF（<see cref="TrendPlot"/>），
/// 并由本文件的像素断言守住这个前提，防止将来有人换回 Skia 承载。
/// </para>
/// <para>
/// 投影算错的表现是"曲线画到可视区之外"，屏幕上同样是一片空白，所以这部分也必须有断言。
/// </para>
/// </remarks>
public class TrendChartTests
{
    private static TrendSample Sample(double value, long ms) => new(value, ms);

    // ─── 投影与 Y 轴范围 ───

    [Fact]
    public void Project_MapsWindowEndpointsToPlotEdges()
    {
        var plot = new Rect(10, 20, 100, 50);

        var first = TrendPlot.Project(Sample(0, 1000), 1000, 2000, 0, 100, plot);
        var last = TrendPlot.Project(Sample(100, 2000), 1000, 2000, 0, 100, plot);

        Assert.Equal(plot.Left, first.X, 3);          // 窗口起点 → 左边界
        Assert.Equal(plot.Bottom, first.Y, 3);        // 最小值 → 底边
        Assert.Equal(plot.Right, last.X, 3);          // 窗口终点 → 右边界
        Assert.Equal(plot.Top, last.Y, 3);            // 最大值 → 顶边
    }

    [Fact]
    public void Project_MidWindowPoint_IsProportional()
    {
        var plot = new Rect(0, 0, 100, 50);

        var p = TrendPlot.Project(Sample(25, 1500), 1000, 2000, 0, 100, plot);

        Assert.Equal(50, p.X, 3);
        Assert.Equal(37.5, p.Y, 3);
    }

    [Fact]
    public void ResolveYRange_UsesWindowSamplesWithPadding()
    {
        var series = new[] { new[] { Sample(20, 1000), Sample(80, 1500) } };

        var (min, max) = TrendPlot.ResolveYRange(series, 1000, 2000, null, null);

        Assert.Equal(20 - (80 - 20) * 0.05, min, 3);   // 留 5% 余量，曲线不贴边框
        Assert.Equal(80 + (80 - 20) * 0.05, max, 3);
    }

    [Fact]
    public void ResolveYRange_HonoursFixedLimits_AndIgnoresOutOfWindowSamples()
    {
        var series = new[] { new[] { Sample(-999, 10), Sample(50, 1500), Sample(9999, 9000) } };

        var (min, max) = TrendPlot.ResolveYRange(series, 1000, 2000, 0.0, 100.0);

        Assert.Equal(0, min);
        Assert.Equal(100, max);
    }

    [Fact]
    public void ResolveYRange_ConstantData_GetsSpanInsteadOfFlatLineOnBorder()
    {
        // 转速恒定（模拟 PLC 停车）时也要画成一条居中的横线，而不是压在边框上看不见
        var series = new[] { new[] { Sample(1347, 1000), Sample(1347, 1500) } };

        var (min, max) = TrendPlot.ResolveYRange(series, 1000, 2000, null, null);

        Assert.True(max > min, "恒定值必须给出非零跨度");
        Assert.True(min < 1347 && max > 1347);
    }

    [Fact]
    public void ResolveYRange_NoSamples_FallsBackToDefaults()
    {
        var (min, max) = TrendPlot.ResolveYRange(
            Array.Empty<IReadOnlyList<TrendSample>>(), 1000, 2000, null, null);

        Assert.Equal(0, min);
        Assert.Equal(1, max);
    }

    // ─── 上限解析 / 状态文案 / 变量清洗 ───

    [Theory]
    [InlineData(double.NaN, null)]
    [InlineData(0.0, 0.0)]      // 注意写成 double 字面量：InlineData 里的 int 装箱后与 double? 比较不相等
    [InlineData(-40.0, -40.0)]
    [InlineData(1200.5, 1200.5)]
    public void ResolveLimit_MapsNaNToAuto(double configured, double? expected)
        => Assert.Equal(expected, TrendChart.ResolveLimit(configured));

    [Fact]
    public void BuildStatusText_NoTags_PromptsBinding()
    {
        var text = TrendChart.BuildStatusText(Array.Empty<string>(), Array.Empty<int>(), designMode: false);

        Assert.Contains("未绑定变量", text);
    }

    [Fact]
    public void BuildStatusText_DesignMode_ListsTags()
    {
        var text = TrendChart.BuildStatusText(new[] { "Speed", "Temp" }, Array.Empty<int>(), designMode: true);

        Assert.Contains("2 条", text);
        Assert.Contains("Speed", text);
    }

    [Fact]
    public void BuildStatusText_Runtime_WaitsThenReportsMissingTag()
    {
        Assert.Contains("等待采样",
            TrendChart.BuildStatusText(new[] { "Speed" }, Array.Empty<int>(), designMode: false));

        Assert.Contains("等待采样",
            TrendChart.BuildStatusText(new[] { "Speed" }, new[] { 0 }, designMode: false));

        // 部分变量没数据：要说清是哪个，而不是整块空白让人猜
        var partial = TrendChart.BuildStatusText(new[] { "Speed", "Temp" }, new[] { 12, 0 }, designMode: false);
        Assert.Contains("Temp", partial);
        Assert.DoesNotContain("Speed", partial);

        // 都有数据：不显示提示
        Assert.Equal(string.Empty,
            TrendChart.BuildStatusText(new[] { "Speed" }, new[] { 5 }, designMode: false));
    }

    [Fact]
    public void BuildStatusText_UntrackedTag_SaysNameIsWrong()
    {
        // 变量名解析不到（漏了分组前缀）时，提示必须指出"名字不对"而不是笼统的"等待采样"——
        // 实测最常见的错法就是只写变量名 "Speed"，而工程里的全名是 "数值.Speed"
        var text = TrendChart.BuildStatusText(new[] { "Speed" }, new[] { 0 }, designMode: false,
            untracked: new[] { "Speed" });

        Assert.Contains("变量未被识别", text);
        Assert.Contains("分组.变量名", text);
        Assert.DoesNotContain("等待采样", text);
    }

    [Fact]
    public void CleanTags_TrimsDropsBlanksAndDuplicates()
    {
        var tags = TrendChart.CleanTags(new[] { " Speed ", "", "  ", "Temp", "Speed" });

        Assert.Equal(new[] { "Speed", "Temp" }, tags);
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(60, 1200)]
    [InlineData(3600, 3600)]
    public void WindowPointCap_BoundedByBufferCapacity(int windowSec, int expected)
        => Assert.Equal(expected, TrendChart.WindowPointCap(windowSec));

    // ─── 硬前提：图表必须能被 RenderTargetBitmap 捕获 ───

    [Fact]
    public void TrendChart_WithData_DrawsCurvePixels()
    {
        RunInSta(() =>
        {
            var trend = new RealtimeTrendWidget { Width = 260, Height = 140 };
            trend.TagNames.Add("Speed");
            var host = Layout(TrendChart.Create(trend, designMode: false), 260, 140);

            var now = DateTime.Now;
            var samples = new List<TrendSample>();
            for (var i = 0; i < 40; i++)
                samples.Add(new TrendSample(1200 + i * 8, TrendChart.ToUnixMs(now.AddMilliseconds(-2000 + i * 50))));

            TrendChart.Apply(host, trend, new IReadOnlyList<TrendSample>[] { samples }, now);
            host.UpdateLayout();

            // 数"偏蓝"的像素（第一条曲线是 #2196F3）；网格与刻度是灰的（三通道相等），不会被计入
            var curvePixels = CountPixels(host, 260, 140, (r, g, b) => b > r + 20 && b > g + 10);

            Assert.True(curvePixels > 30,
                $"曲线未画出可被 RenderTargetBitmap 捕获的像素（曲线色像素 {curvePixels} 个）——预览图与截图就看不到趋势了");
        });
    }

    [Fact]
    public void TrendChart_DesignMode_DrawsAxesAndGrid()
    {
        RunInSta(() =>
        {
            var trend = new RealtimeTrendWidget { Width = 260, Height = 140 };
            trend.TagNames.Add("Speed");
            var host = Layout(TrendChart.Create(trend, designMode: true), 260, 140);

            // 设计画布与预览图上不能是一块空白：要有坐标轴、网格与刻度文字
            var inkPixels = CountPixels(host, 260, 140, (r, g, b) => r < 245 || g < 245 || b < 245);

            Assert.True(inkPixels > 100, $"设计态没有画出坐标轴与网格（非白像素 {inkPixels} 个）");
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

    /// <summary>在专用 STA 线程上执行（WPF 元素要求 STA），异常回传到测试线程。</summary>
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
