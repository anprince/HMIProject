using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 饼图的装配层：把「扇区模型 + 变量实时值」解析成待绘制扇区（标签/颜色/排序/占比），
/// 再交给 <see cref="PiePlot"/> 绘制。
/// </summary>
/// <remarks>
/// <para>
/// 变量值由调用方（运行端）从实时缓存里取好、按 <see cref="PieChartWidget.Slices"/> 同序传入：
/// 渲染层不依赖引擎，与趋势控件"渲染层只吃样本序列"的立场一致。
/// </para>
/// <para>
/// 颜色按**扇区在模型里的序号**分配（而不是排序后的位置）：数值大小来回波动时颜色不会跟着跳，
/// 否则同一个扇区这一秒是蓝的、下一秒变橙的，看图的人会以为数据变了。
/// </para>
/// </remarks>
public static class PieChart
{
    /// <summary>绘图区元素在渲染树中的 Tag（运行端据此取用，约定同 <c>TrendChart</c>/<c>HistoryChart</c>）。</summary>
    public const string ChartTag = "PieChart";

    /// <summary>
    /// 建饼图元素。
    /// </summary>
    /// <param name="designMode">
    /// 设计态：没有实时值，按静态值（未填则等权）画示意扇形 + 说明文字，保证设计画布与预览图能看出这是个饼图。
    /// </param>
    public static FrameworkElement Create(PieChartWidget widget, bool designMode)
    {
        var plot = new PiePlot
        {
            Tag = ChartTag,
            DesignMode = designMode,
            ShowPercent = widget.ShowPercent,
            ShowLegend = widget.ShowLegend,
        };

        Fill(plot, widget, values: null, statusOverride: null, designMode);

        var root = new Grid { Background = Brushes.White, ClipToBounds = true };
        root.Children.Add(plot);

        plot.InvalidateVisual();   // 设计态首帧就要画出来（预览图走 RenderTargetBitmap，不会等下一次布局）
        return ScreenRenderer.SafeDesign(root, designMode);
    }

    /// <summary>
    /// 套用一批实时值：与 <see cref="PieChartWidget.Slices"/> **同序**，
    /// <c>null</c> 表示该扇区当前没有可用数值（变量没解析到 / 质量位非良）。
    /// </summary>
    /// <param name="chartHost"><see cref="Create"/> 返回的元素，或已被剥过一层的绘图区本身。</param>
    /// <param name="statusOverride">由调用方接管状态文案（如"变量未被识别：…"）。</param>
    public static void Apply(FrameworkElement chartHost, PieChartWidget widget,
        IReadOnlyList<double?>? values, string? statusOverride = null)
    {
        var plot = chartHost as PiePlot ?? ScreenRenderer.FindTaggedChild<PiePlot>(chartHost, ChartTag);
        if (plot == null) return;

        Fill(plot, widget, values, statusOverride, designMode: false);
        plot.InvalidateVisual();
    }

    private static void Fill(PiePlot plot, PieChartWidget widget, IReadOnlyList<double?>? values,
        string? statusOverride, bool designMode)
    {
        plot.ShowPercent = widget.ShowPercent;
        plot.ShowLegend = widget.ShowLegend;
        plot.DesignMode = designMode;

        plot.Slices.Clear();
        foreach (var slice in ResolveSlices(widget.Slices, values, widget.SortByValue, TrendChart.Palette, designMode))
            plot.Slices.Add(slice);

        plot.StatusText = statusOverride ?? BuildStatusText(widget.Slices, values, designMode);
    }

    /// <summary>
    /// 解析扇区：取值（变量值 → 静态值）、定标签、定颜色、按需排序。
    /// </summary>
    /// <param name="values">与 <paramref name="slices"/> 同序的实时值；null 或缺项按"该扇区无值"处理。</param>
    /// <param name="palette">位序调色板（未指定颜色的扇区按模型序号取色）。</param>
    public static IReadOnlyList<PieSliceValue> ResolveSlices(
        IReadOnlyList<PieSlice> slices, IReadOnlyList<double?>? values, bool sortByValue,
        Color[] palette, bool designMode = false)
    {
        var resolved = new List<PieSliceValue>(slices.Count);

        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];

            double value;
            if (values != null && i < values.Count && values[i] is { } v)
                value = v;
            else if (designMode && !string.IsNullOrWhiteSpace(slice.TagName))
                value = 1;          // 设计态：绑变量的扇区按等权画示意，避免整张饼是空的
            else
                value = slice.Value; // 运行态：没拿到变量值时退回静态值（不绑变量的扇区本来就该用它）

            var label = ResolveLabel(slice, i);
            var color = slice.Color is { } c
                ? Color.FromArgb(c.A, c.R, c.G, c.B)
                : palette.Length > 0 ? palette[i % palette.Length] : Colors.SteelBlue;

            resolved.Add(new PieSliceValue(label, value, color));
        }

        if (sortByValue)
            resolved = resolved.OrderByDescending(s => s.Value).ToList();   // LINQ OrderBy 是稳定排序：同值保持原序

        return resolved;
    }

    /// <summary>标签优先级：手填标签 → 变量名 → "扇区 N"（空标签在图上只是一个看不懂的色块）。</summary>
    public static string ResolveLabel(PieSlice slice, int index)
    {
        if (!string.IsNullOrWhiteSpace(slice.Label)) return slice.Label.Trim();
        if (!string.IsNullOrWhiteSpace(slice.TagName)) return slice.TagName.Trim();
        return $"扇区 {index + 1}";
    }

    /// <summary>
    /// 状态/提示文案。空串表示"有值，正常画"。
    /// </summary>
    public static string BuildStatusText(IReadOnlyList<PieSlice> slices, IReadOnlyList<double?>? values, bool designMode)
    {
        if (slices.Count == 0)
            return "未配置扇区：在属性面板的「扇区」里添加（可绑变量，也可直接填静态值）";

        if (designMode)
            return $"设计预览：运行时按扇区绑定的变量实时值显示占比（共 {slices.Count} 个扇区，静态值扇区直接显示数值）";

        var total = 0.0;
        var missing = new List<string>();
        for (var i = 0; i < slices.Count; i++)
        {
            var hasValue = values != null && i < values.Count && values[i] is { } v;
            if (hasValue)
                total += values![i]!.Value;
            else if (!string.IsNullOrWhiteSpace(slices[i].TagName))
                missing.Add(ResolveLabel(slices[i], i));
            else
                total += slices[i].Value;
        }

        if (total <= 0)
            return "没有可用数值：请检查扇区绑定的变量是否已连接并产生数值（不绑变量时可直接填静态值）";

        return missing.Count == 0
            ? string.Empty
            : $"等待数据：{string.Join("、", missing)}（变量名写法需与其它控件一致，通常是「分组.变量名」）";
    }
}
