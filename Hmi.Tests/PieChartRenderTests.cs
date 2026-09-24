using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 饼图：扇区解析（变量值/静态值/标签/配色/排序）、占比文本、状态文案，以及"能被截图捕获"这条硬前提。
/// </summary>
/// <remarks>
/// 原实现把扇区**等分**且完全不读变量值——数值大小在画面上毫无体现，所以"值 → 占比"这条链路
/// 既要有纯计算断言，也要有像素断言（等分与按值分的图在像素上完全不同）。
/// </remarks>
public class PieChartRenderTests
{
    private static readonly Color[] Palette =
    {
        Colors.Red, Colors.Green, Colors.Blue, Colors.Yellow,
    };

    private static PieSlice Slice(string label, string tag, double value = 0, ColorArgb? color = null)
        => new() { Label = label, TagName = tag, Value = value, Color = color };

    // ─── 扇区解析 ───

    [Fact]
    public void ResolveSlices_UsesProvidedValuesAndPaletteByModelIndex()
    {
        var slices = new[] { Slice("合格", "数值.合格数"), Slice("不合格", "数值.不良数") };

        var resolved = PieChart.ResolveSlices(slices, new double?[] { 30, 10 }, sortByValue: false, Palette);

        Assert.Equal(2, resolved.Count);
        Assert.Equal(30, resolved[0].Value);
        Assert.Equal(10, resolved[1].Value);
        Assert.Equal(Palette[0], resolved[0].Color);   // 未指定颜色 → 按**模型序号**取色
        Assert.Equal(Palette[1], resolved[1].Color);
    }

    [Fact]
    public void ResolveSlices_SortsByValueDescending_WhenEnabled()
    {
        var slices = new[] { Slice("小", "T1"), Slice("大", "T2"), Slice("中", "T3") };

        var sorted = PieChart.ResolveSlices(slices, new double?[] { 1, 100, 50 }, sortByValue: true, Palette);

        Assert.Equal(new[] { "大", "中", "小" }, sorted.Select(s => s.Label).ToArray());
        // 颜色跟着扇区走（按模型序号），不随排序位置跳：否则数值波动时颜色会整体换位
        Assert.Equal(Palette[1], sorted[0].Color);
        Assert.Equal(Palette[2], sorted[1].Color);
        Assert.Equal(Palette[0], sorted[2].Color);

        var unsorted = PieChart.ResolveSlices(slices, new double?[] { 1, 100, 50 }, sortByValue: false, Palette);
        Assert.Equal(new[] { "小", "大", "中" }, unsorted.Select(s => s.Label).ToArray());
    }

    [Fact]
    public void ResolveSlices_FallsBackToStaticValueWhenVariableHasNoValue()
    {
        var slices = new[]
        {
            Slice("绑了变量但没值", "T1", value: 7),
            Slice("纯静态", "", value: 3),
        };

        var resolved = PieChart.ResolveSlices(slices, new double?[] { null, null }, sortByValue: false, Palette);

        Assert.Equal(7, resolved[0].Value);   // 变量没值 → 退回静态值，而不是让扇区凭空消失
        Assert.Equal(3, resolved[1].Value);
    }

    [Fact]
    public void ResolveSlices_HonoursConfiguredColor()
    {
        var slices = new[] { Slice("A", "T1", color: new ColorArgb(255, 1, 2, 3)) };

        var resolved = PieChart.ResolveSlices(slices, new double?[] { 5 }, sortByValue: false, Palette);

        Assert.Equal(Color.FromRgb(1, 2, 3), resolved[0].Color);
    }

    [Fact]
    public void ResolveSlices_DesignMode_GivesVariableSlicesEqualWeight()
    {
        // 设计态没有实时值：绑变量的扇区按等权画示意，否则设计画布上整张饼是空的
        var slices = new[] { Slice("A", "T1"), Slice("B", "T2"), Slice("C", "", value: 5) };

        var resolved = PieChart.ResolveSlices(slices, values: null, sortByValue: false, Palette, designMode: true);

        Assert.Equal(1, resolved[0].Value);
        Assert.Equal(1, resolved[1].Value);
        Assert.Equal(5, resolved[2].Value);
    }

    [Theory]
    [InlineData("标签", "T1", "标签")]
    [InlineData("", "数值.合格数", "数值.合格数")]
    [InlineData("   ", "", "扇区 2")]   // 空标签在图上只是一个看不懂的色块
    public void ResolveLabel_PrefersLabelThenTagThenIndex(string label, string tag, string expected)
    {
        Assert.Equal(expected, PieChart.ResolveLabel(Slice(label, tag), index: 1));
    }

    // ─── 占比 ───

    [Theory]
    [InlineData(1, 3, "33.3%")]
    [InlineData(1, 4, "25%")]
    [InlineData(0, 0, "0%")]      // 总值为 0 不得产出 NaN%
    public void FormatPercent_RoundsToOneDecimal(double value, double total, string expected)
        => Assert.Equal(expected, PiePlot.FormatPercent(value, total));

    // ─── 状态文案 ───

    [Fact]
    public void BuildStatusText_CoversEachFailureMode()
    {
        var slices = new[] { Slice("A", "T1"), Slice("B", "", value: 2) };

        Assert.Contains("未配置扇区", PieChart.BuildStatusText(Array.Empty<PieSlice>(), null, designMode: false));
        Assert.Contains("设计预览", PieChart.BuildStatusText(slices, null, designMode: true));
        // 全都没有值/全为 0 → 明确说"没有可用数值"，而不是画一张空白的饼让人猜
        Assert.Contains("没有可用数值", PieChart.BuildStatusText(
            new[] { Slice("A", "T1"), Slice("B", "T2") }, new double?[] { null, null }, designMode: false));
        Assert.Contains("等待数据", PieChart.BuildStatusText(new[] { Slice("A", "T1"), Slice("B", "T2") },
            new double?[] { 5, null }, designMode: false));
        Assert.Equal(string.Empty, PieChart.BuildStatusText(slices, new double?[] { 5, null }, designMode: false));
    }

    // ─── 几何 ───

    [Fact]
    public void PointOnCircle_ZeroIsTwelveOClock_AndNinetyIsThreeOClock()
    {
        var center = new Point(100, 100);

        var top = PiePlot.PointOnCircle(center, 50, 0);
        var right = PiePlot.PointOnCircle(center, 50, 90);
        var bottom = PiePlot.PointOnCircle(center, 50, 180);

        Assert.Equal(100, top.X, 3);
        Assert.Equal(50, top.Y, 3);
        Assert.Equal(150, right.X, 3);
        Assert.Equal(100, right.Y, 3);
        Assert.Equal(100, bottom.X, 3);
        Assert.Equal(150, bottom.Y, 3);
    }

    [Fact]
    public void BuildSectorGeometry_FullCircleCoversWholeDisc()
    {
        // 只有一个扇区（占比 100%）时扫过角是 360°：ArcSegment 画不出整圆，必须走单独分支，
        // 否则这张饼会画成一条线甚至整个消失
        var geometry = PiePlot.BuildSectorGeometry(new Point(50, 50), 40, 0, 360);
        var bounds = geometry.Bounds;

        Assert.Equal(10, bounds.Left, 2);
        Assert.Equal(90, bounds.Right, 2);
        Assert.Equal(10, bounds.Top, 2);
        Assert.Equal(90, bounds.Bottom, 2);
    }

    [Fact]
    public void BuildSectorGeometry_QuarterSector_StaysWithinRadius()
    {
        var geometry = PiePlot.BuildSectorGeometry(new Point(50, 50), 40, 0, 90);
        var bounds = geometry.Bounds;

        Assert.Equal(50, bounds.Left, 2);    // 0°→90°（12点→3点）只覆盖右上象限
        Assert.Equal(90, bounds.Right, 2);
        Assert.Equal(10, bounds.Top, 2);
        Assert.Equal(50, bounds.Bottom, 2);
    }

    // ─── 硬前提：能被 RenderTargetBitmap 捕获 ───

    [Fact]
    public void PieChart_WithValues_FillsSectorsWithValueProportionalArea()
    {
        RunInSta(() =>
        {
            var widget = new PieChartWidget { Width = 240, Height = 160, ShowLegend = false };
            widget.Slices.Add(Slice("A", "T1", color: new ColorArgb(255, 255, 0, 0)));   // 红：3/4
            widget.Slices.Add(Slice("B", "T2", color: new ColorArgb(255, 0, 0, 255)));   // 蓝：1/4

            var host = Layout(PieChart.Create(widget, designMode: false), 240, 160);
            PieChart.Apply(host, widget, new double?[] { 75, 25 });
            host.UpdateLayout();

            var red = CountPixels(host, 240, 160, (r, g, b) => r > 180 && g < 90 && b < 90);
            var blue = CountPixels(host, 240, 160, (r, g, b) => b > 180 && r < 90 && g < 90);

            Assert.True(red > 100 && blue > 30, $"扇区没有画出可捕获像素（红 {red} / 蓝 {blue}）");
            // 3:1 的两块必须明显不等——等分扇区（旧实现）的红蓝像素会几乎相等，这条断言就是防它回来的
            Assert.True(red > blue * 2, $"扇区面积未按数值占比分配（红 {red} / 蓝 {blue}）");
        });
    }

    [Fact]
    public void PieChart_NoValues_ShowsReadableHint()
    {
        RunInSta(() =>
        {
            var widget = new PieChartWidget { Width = 240, Height = 160 };
            widget.Slices.Add(Slice("A", "T1"));
            var host = Layout(PieChart.Create(widget, designMode: false), 240, 160);

            PieChart.Apply(host, widget, new double?[] { null });

            var plot = ScreenRenderer.FindTaggedChild<PiePlot>(host, PieChart.ChartTag);
            Assert.NotNull(plot);
            Assert.Contains("没有可用数值", plot!.StatusText);

            // 提示是画出来的（不是靠外层 TextBlock）：预览图里必须看得到
            var ink = CountPixels(host, 240, 160, (r, g, b) => r < 245 || g < 245 || b < 245);
            Assert.True(ink > 100, $"空数据状态在截图里是空白（非白像素 {ink}）");
        });
    }

    [Fact]
    public void PieChart_DesignMode_DrawsSampleSectors()
    {
        RunInSta(() =>
        {
            var widget = new PieChartWidget { Width = 240, Height = 160 };
            widget.Slices.Add(Slice("A", "T1"));
            widget.Slices.Add(Slice("B", "T2"));

            var host = Layout(PieChart.Create(widget, designMode: true), 240, 160);
            host.UpdateLayout();

            var ink = CountPixels(host, 240, 160, (r, g, b) => r < 245 || g < 245 || b < 245);
            Assert.True(ink > 200, $"设计态没有画出扇形与图例（非白像素 {ink}）");
        });
    }

    // ─── 变量引用采集（Core 的反射路径）───

    [Fact]
    public void Screen_GetAllReferencedTagNames_CollectsPieSliceTags()
    {
        var screen = new Screen { Name = "S1" };
        var pie = new PieChartWidget();
        pie.Slices.Add(Slice("合格", "数值.合格数"));
        pie.Slices.Add(Slice("不合格", ""));
        screen.Widgets.Add(pie);

        var names = Screen.GetAllReferencedTagNames(new[] { screen });

        // 旧实现里 Slices 是 (Label, TagName) 元组：元素是**字段** Item2，反射按 "TagName" 取不到，
        // 饼图变量因此从未进入引用清单。换成显式类型后这条路径才真正生效。
        Assert.Contains("数值.合格数", names);
        Assert.Single(names);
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
