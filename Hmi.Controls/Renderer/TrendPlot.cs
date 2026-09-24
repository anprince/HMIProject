using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 实时趋势的绘图区：网格、时间/数值刻度、曲线、图例，全部用 <see cref="DrawingContext"/> 画。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 LiveCharts</b>：实测 <c>CartesianChart</c>（LiveChartsCore.SkiaSharpView.WPF 2.0.5）
/// 在 <c>RenderTargetBitmap</c> 下画不出任何可捕获像素（有数据、有明确轴范围也照样 0 个非白像素），
/// 而设计预览 PNG、离线预览、运行端截图**全都走 RenderTargetBitmap** ——
/// 用它就等于"曲线在屏幕上或许看得见，但在任何截图与预览里永远是空的"，AI 侧无法自查、无法交付证据。
/// 纯 WPF 绘制没有这个限制（<c>OnRender</c> 直接进 WPF 的绘制管线，天然可捕获），
/// 顺带去掉 Skia 帧回调的时序不确定性，且投影数学能拆成纯函数单测。
/// </para>
/// <para>
/// 自适应尺寸：几何全部由 <see cref="ActualWidth"/>/<see cref="ActualHeight"/> 现算，
/// 设计器里改尺寸、运行时按模型尺寸，都不需要重建控件。
/// </para>
/// </remarks>
public sealed class TrendPlot : FrameworkElement
{
    private const double PadLeft = 48;
    private const double PadTop = 10;
    private const double PadRight = 10;
    private const double PadBottom = 22;

    // 共享画笔/钢笔必须 Freeze：WPF 的 Freezable 默认绑定创建线程，未冻结的实例跨线程使用会抛
    // 「无法使用属于与父 Freezable 不同的线程的 DependencyObject」（单测每个用例一个 STA 线程，
    // 第二个用例就会撞上；生产中渲染只在 UI 线程，问题不会显形，但不该留着）。
    private static readonly Brush AxisBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75)));
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)), 1));
    private static readonly Pen FramePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)), 1));
    private static readonly Brush LegendBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x42, 0x42, 0x42)));

    /// <summary>冻结共享 Freezable，使其可跨线程复用。</summary>
    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>与 <see cref="Tags"/> 同序的曲线数据（时间正序）。</summary>
    public List<IReadOnlyList<TrendSample>> Series { get; } = new();

    /// <summary>曲线名（图例用）。</summary>
    public List<string> Tags { get; } = new();

    /// <summary>时间窗口（Unix 毫秒）。</summary>
    public long WindowStartMs { get; set; }

    public long WindowEndMs { get; set; }

    /// <summary>固定 Y 轴范围；null = 自动适应窗口内数据。</summary>
    public double? FixedYMin { get; set; }

    public double? FixedYMax { get; set; }

    /// <summary>曲线配色（与 <see cref="TrendChart"/> 的调色板同源，按序号取）。</summary>
    public Color[] Palette { get; set; } = Array.Empty<Color>();

    /// <summary>设计态：不画曲线，只画坐标轴与网格。</summary>
    public bool DesignMode { get; set; }

    /// <summary>
    /// 时间轴刻度格式（默认 <c>HH:mm:ss</c>）。跨天/跨班次的历史趋势要带日期（<c>MM-dd HH:mm</c>），
    /// 否则一整天的刻度全是 00:00:00 这种看不出日期的时刻。
    /// </summary>
    public string TimeLabelFormat { get; set; } = "HH:mm:ss";

    /// <summary>
    /// 居中提示/状态文字（"等待采样…"、设计态说明）。空字符串表示不显示。
    /// </summary>
    /// <remarks>
    /// 提示刻意**画在绘图控件内部**而不是叠一个 TextBlock：运行端拿到的宿主元素可能是被
    /// <c>UnwrapBorderRadius</c> 剥过一层的元素，再去遍历找第二个元素不可靠
    /// （实测踩到：曲线已在滚动，但"等待采样"的提示一直挂在上面不消失）。
    /// 只依赖"能找到绘图控件本身"这一条，就没有这个风险。
    /// </remarks>
    public string StatusText { get; set; } = "";

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 8 || height < 8) return;

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));

        var plot = new Rect(PadLeft, PadTop, Math.Max(1, width - PadLeft - PadRight), Math.Max(1, height - PadTop - PadBottom));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var windowStart = WindowStartMs;
        var windowEnd = Math.Max(WindowEndMs, WindowStartMs + 1);
        var (yMin, yMax, ticks) = BuildTicks(windowStart, windowEnd, plot, dpi);

        DrawGrid(dc, plot, ticks, windowStart, windowEnd, yMin, yMax, dpi);

        if (!DesignMode)
        {
            dc.PushClip(new RectangleGeometry(plot));
            for (var i = 0; i < Series.Count; i++)
            {
                var samples = Series[i];
                if (samples.Count < 2) continue;

                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(Project(samples[0], windowStart, windowEnd, yMin, yMax, plot), false, false);
                    for (var p = 1; p < samples.Count; p++)
                        ctx.LineTo(Project(samples[p], windowStart, windowEnd, yMin, yMax, plot), true, false);
                }

                geometry.Freeze();
                var color = Palette.Length > 0 ? Palette[i % Palette.Length] : Colors.SteelBlue;
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.8), geometry);
            }
            dc.Pop();

            DrawLegend(dc, plot, dpi);
        }

        DrawStatus(dc, plot, dpi);
    }

    /// <summary>居中提示/状态：半透明白底 + 文字，压在曲线之上。</summary>
    private void DrawStatus(DrawingContext dc, Rect plot, double dpi)
    {
        if (string.IsNullOrEmpty(StatusText)) return;

        var box = new Rect(
            plot.Left + plot.Width * 0.08,
            plot.Top + plot.Height / 2 - 16,
            plot.Width * 0.84,
            32);

        var text = new FormattedText(StatusText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, AxisBrush, dpi)
        {
            MaxTextWidth = Math.Max(40, box.Width - 16),
            TextAlignment = TextAlignment.Center,
        };

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), null, box, 4, 4);
        dc.DrawText(text, new Point(box.Left + 8, box.Top + (box.Height - text.Height) / 2));
    }

    /// <summary>
    /// Y 轴范围与刻度：固定值优先，否则取窗口内数据的极值（含 5% 余量；无数据时退回 0..1）。
    /// </summary>
    /// <remarks>纯计算，可单测——范围算错的表现是"曲线画在可视区之外"，屏幕上就是空白。</remarks>
    public static (double Min, double Max) ResolveYRange(
        IEnumerable<IReadOnlyList<TrendSample>> series, long windowStartMs, long windowEndMs,
        double? fixedMin, double? fixedMax)
    {
        var min = double.MaxValue;
        var max = double.MinValue;

        foreach (var samples in series)
        {
            foreach (var s in samples)
            {
                if (s.TimestampMs < windowStartMs || s.TimestampMs > windowEndMs) continue;
                if (s.Value < min) min = s.Value;
                if (s.Value > max) max = s.Value;
            }
        }

        if (min > max)   // 窗口内没有任何样本：给一个干净的回退范围（不再套余量，否则会得到 -0.05..1.05 这种怪值）
            return (fixedMin ?? 0, fixedMax ?? 1);

        // 固定值优先覆盖对应端（只填了一端时另一端仍自适应）
        min = fixedMin ?? min;
        max = fixedMax ?? max;

        if (max - min < 1e-9)
        {
            // 常量数据（转速恒定）也要能画成一条居中的横线，而不是压在边框上
            var center = min;
            var span = Math.Abs(center) > 1e-9 ? Math.Abs(center) * 0.05 : 1;
            min = center - span;
            max = center + span;
        }
        else
        {
            var pad = (max - min) * 0.05;
            if (fixedMin == null) min -= pad;
            if (fixedMax == null) max += pad;
        }

        return (min, max);
    }

    /// <summary>把一个样本投影到绘图区像素坐标。</summary>
    public static Point Project(TrendSample sample, long windowStartMs, long windowEndMs,
        double yMin, double yMax, Rect plot)
    {
        var spanMs = Math.Max(1, windowEndMs - windowStartMs);
        var x = plot.Left + (sample.TimestampMs - windowStartMs) / (double)spanMs * plot.Width;

        var spanY = Math.Max(1e-9, yMax - yMin);
        var y = plot.Bottom - (sample.Value - yMin) / spanY * plot.Height;
        return new Point(x, y);
    }

    private (double Min, double Max, double[] Ticks) BuildTicks(long windowStart, long windowEnd, Rect plot, double dpi)
    {
        var (min, max) = ResolveYRange(Series, windowStart, windowEnd, FixedYMin, FixedYMax);

        var ticks = new double[5];
        for (var i = 0; i < ticks.Length; i++)
            ticks[i] = min + (max - min) * i / (ticks.Length - 1);

        return (min, max, ticks);
    }

    private void DrawGrid(DrawingContext dc, Rect plot, double[] ticks, long windowStart, long windowEnd,
        double yMin, double yMax, double dpi)
    {
        // Typeface 每次渲染新建：它是线程相关的字体对象，不做静态共享（每帧几次分配，代价可忽略）
        var typeface = new Typeface("Segoe UI");

        // 横线 + Y 轴数值
        for (var i = 0; i < ticks.Length; i++)
        {
            var y = plot.Bottom - (i / (double)(ticks.Length - 1)) * plot.Height;
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));

            var text = FormatAxisValue(ticks[i]);
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, 10, AxisBrush, dpi);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
        }

        // 竖线 + 时间标签
        for (var i = 0; i < ticks.Length; i++)
        {
            var x = plot.Left + (i / (double)(ticks.Length - 1)) * plot.Width;
            dc.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));

            var ms = windowStart + (long)((windowEnd - windowStart) * (i / (double)(ticks.Length - 1)));
            var text = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString(TimeLabelFormat);
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, 10, AxisBrush, dpi);
            dc.DrawText(ft, new Point(x - ft.Width / 2, plot.Bottom + 3));
        }

        // 边框
        dc.DrawRectangle(null, FramePen, plot);
    }

    private void DrawLegend(DrawingContext dc, Rect plot, double dpi)
    {
        if (Tags.Count == 0) return;

        var typeface = new Typeface("Segoe UI");
        var x = plot.Left + 8;
        var y = plot.Top + 6;
        for (var i = 0; i < Tags.Count; i++)
        {
            var color = Palette.Length > 0 ? Palette[i % Palette.Length] : Colors.SteelBlue;
            dc.DrawLine(new Pen(new SolidColorBrush(color), 2), new Point(x, y + 6), new Point(x + 16, y + 6));

            var ft = new FormattedText(Tags[i], CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, 11, LegendBrush, dpi);
            dc.DrawText(ft, new Point(x + 22, y));
            x += 22 + ft.Width + 16;
        }
    }

    private static string FormatAxisValue(double value)
        => Math.Abs(value) >= 1000
            ? value.ToString("F0", CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
}
