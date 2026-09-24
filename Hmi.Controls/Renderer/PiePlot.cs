using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 饼图的一个待绘制扇区：标签、数值、颜色（占比在绘制时按总和现算）。
/// </summary>
/// <remarks>
/// 值已由装配层解析完毕（变量实时值或静态值），绘图区只负责几何与文字——
/// 这样"占比与排序"这类纯计算可以脱离视觉树单测。
/// </remarks>
public readonly record struct PieSliceValue(string Label, double Value, Color Color);

/// <summary>
/// 饼图绘图区：扇形、百分比/数值标注、图例，全部用 <see cref="DrawingContext"/> 画。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="TrendPlot"/> 同构（共享 Freezable 一律冻结、状态提示画在控件内部、几何按
/// <see cref="FrameworkElement.ActualWidth"/>/<see cref="ActualHeight"/> 现算），
/// 理由也一样：任何截图与预览都走 <c>RenderTargetBitmap</c>，纯 WPF 绘制才画得出来。
/// </para>
/// <para>
/// 扇区少的场景（2~3 个）与扇区多的场景（8+）都要能用：小扇区不画标注（标注会互相压在一起），
/// 改由图例兜住可读性。
/// </para>
/// </remarks>
public sealed class PiePlot : FrameworkElement
{
    /// <summary>小于这个角度就不在扇区上标注（文字比扇区还宽，只会糊成一团）。</summary>
    private const double MinLabelSweepDeg = 18;

    private static readonly Brush LabelBrush = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush LegendTextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x42, 0x42, 0x42)));
    private static readonly Brush LegendValueBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75)));
    private static readonly Brush SectorStroke = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush HintTextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75)));
    private static readonly Pen SectorPen = Frozen(new Pen(SectorStroke, 1));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>待绘制扇区（已排序、已配色；占比由 <see cref="Value"/> 之和现算）。</summary>
    public List<PieSliceValue> Slices { get; } = new();

    /// <summary>是否在扇区上标注"标签 + 占比"，以及在图例里带数值。</summary>
    public bool ShowPercent { get; set; } = true;

    /// <summary>是否绘制右侧图例（颜色 + 标签 + 数值）。</summary>
    public bool ShowLegend { get; set; } = true;

    /// <summary>设计态：不显示"无数据"这类运行期提示。</summary>
    public bool DesignMode { get; set; }

    /// <summary>居中提示文字（空串表示不显示），画在控件内部（理由见 <see cref="TrendPlot.StatusText"/>）。</summary>
    public string StatusText { get; set; } = "";

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 8 || height < 8) return;

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var total = Slices.Sum(s => s.Value);

        // 绘图区：需要图例时在右侧预留固定宽度（图例文字长度不可控，按比例留更稳）
        var legendWidth = ShowLegend && Slices.Count > 0
            ? Math.Min(width * 0.42, 150)
            : 0;
        var pieArea = new Rect(0, 0, Math.Max(1, width - legendWidth), height);

        if (Slices.Count > 0 && total > 0)
        {
            DrawSectors(dc, pieArea, total, dpi);
            if (legendWidth > 0)
                DrawLegend(dc, new Rect(pieArea.Right, 0, legendWidth, height), total, dpi);

            // 提示只压在饼图上：横跨整幅会把右侧图例糊掉（图例是"小扇区看不清"时的唯一补偿）
            DrawStatus(dc, pieArea, dpi);
        }
        else
        {
            // 没有扇区可画时才占满整幅（此时没有图例会被遮）
            DrawStatus(dc, new Rect(0, 0, width, height), dpi);
        }
    }

    private void DrawSectors(DrawingContext dc, Rect area, double total, double dpi)
    {
        var radius = Math.Max(1, Math.Min(area.Width, area.Height) / 2 - 6);
        var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);

        var startAngle = 0.0;   // 0 = 12 点方向，顺时针递增：与常见饼图读法一致
        var typeface = new Typeface("Segoe UI");

        foreach (var slice in Slices)
        {
            var sweep = slice.Value / total * 360.0;
            if (sweep <= 0) continue;

            var pieGeometry = BuildSectorGeometry(center, radius, startAngle, sweep);
            dc.DrawGeometry(new SolidColorBrush(slice.Color), SectorPen, pieGeometry);

            if (ShowPercent && sweep >= MinLabelSweepDeg)
            {
                var anchor = PointOnCircle(center, radius * 0.62, startAngle + sweep / 2);

                var ft = new FormattedText(FormatPercent(slice.Value, total), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, typeface, 12, LabelBrush, dpi);
                dc.DrawText(ft, new Point(anchor.X - ft.Width / 2, anchor.Y - ft.Height / 2));
            }

            startAngle += sweep;
        }
    }

    private void DrawLegend(DrawingContext dc, Rect area, double total, double dpi)
    {
        var typeface = new Typeface("Segoe UI");
        var y = area.Top + 8;
        var x = area.Left + 8;
        var maxWidth = Math.Max(20, area.Width - 16);

        foreach (var slice in Slices)
        {
            if (y + 16 > area.Bottom) break;   // 放不下就不画（宁缺勿挤）

            dc.DrawRectangle(new SolidColorBrush(slice.Color), null, new Rect(x, y + 1, 10, 10));

            var label = new FormattedText(slice.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, 11, LegendTextBrush, dpi)
            {
                MaxTextWidth = Math.Max(10, maxWidth - 16),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            dc.DrawText(label, new Point(x + 15, y));

            if (ShowPercent)
            {
                var valueText = $"{slice.Value:0.##}（{FormatPercent(slice.Value, total)}）";
                var ft = new FormattedText(valueText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    typeface, 10, LegendValueBrush, dpi);
                dc.DrawText(ft, new Point(x + 15, y + label.Height));
                y += label.Height + ft.Height + 6;
            }
            else
            {
                y += label.Height + 6;
            }
        }
    }

    /// <summary>居中提示：半透明白底 + 文字（与 <see cref="TrendPlot"/> 的提示同一形态）。</summary>
    private void DrawStatus(DrawingContext dc, Rect area, double dpi)
    {
        if (string.IsNullOrEmpty(StatusText)) return;

        var box = new Rect(
            area.Left + area.Width * 0.06,
            area.Top + area.Height / 2 - 16,
            area.Width * 0.88,
            32);

        var text = new FormattedText(StatusText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, HintTextBrush, dpi)
        {
            MaxTextWidth = Math.Max(40, box.Width - 16),
            TextAlignment = TextAlignment.Center,
        };

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), null, box, 4, 4);
        dc.DrawText(text, new Point(box.Left + 8, box.Top + (box.Height - text.Height) / 2));
    }

    /// <summary>
    /// 构造一个扇形几何（圆心 + 起始角 + 扫过角，角度以 12 点方向为 0、顺时针为正）。
    /// </summary>
    /// <remarks>
    /// 纯几何、可单测：扫过角 ≥360° 时退化成整圆（ArcSegment 画不出 360°，必须单独处理，
    /// 否则"只有一个扇区"的饼图会画成一条线或整个消失）。
    /// </remarks>
    public static Geometry BuildSectorGeometry(Point center, double radius, double startAngleDeg, double sweepDeg)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            if (sweepDeg >= 359.999)
            {
                ctx.BeginFigure(center, true, true);
                var circleStart = PointOnCircle(center, radius, 0);
                ctx.LineTo(circleStart, true, false);
                // 两段半圆拼成整圆（单段 ArcSegment 无法表达 360°）
                ctx.ArcTo(PointOnCircle(center, radius, 180), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                ctx.ArcTo(circleStart, new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                var start = PointOnCircle(center, radius, startAngleDeg);
                var end = PointOnCircle(center, radius, startAngleDeg + sweepDeg);
                ctx.BeginFigure(center, true, true);
                ctx.LineTo(start, true, false);
                ctx.ArcTo(end, new Size(radius, radius), 0,
                    isLargeArc: sweepDeg > 180, SweepDirection.Clockwise, true, false);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>占比文本（一位小数；总值为 0 时返回 0%，不产生 NaN%）。</summary>
    public static string FormatPercent(double value, double total)
        => total <= 0 ? "0%" : $"{value / total * 100:0.#}%";

    /// <summary>圆周上的点（角度以 12 点方向为 0、顺时针为正）。</summary>
    public static Point PointOnCircle(Point center, double radius, double angleDeg)
    {
        var rad = (angleDeg - 90) * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }
}
