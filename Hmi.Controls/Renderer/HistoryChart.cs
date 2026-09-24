using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 历史趋势的装配层：按**固定的起止时刻**建时间窗，把 SQLite 落盘的历史样本喂给
/// <see cref="TrendPlot"/>（绘图能力与实时趋势共用同一个实现）。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="TrendChart"/> 的差异只在"窗口从哪来、数据怎么来"：实时趋势是「最近 N 秒 + 每 200ms 增量推点」，
/// 历史趋势是「固定 From..To + 低频整段重查」。把两者塞进一个类会立刻变成条件分支泥团，
/// 所以装配层分开、绘图层共用。
/// </para>
/// <para>
/// 时间口径：控件属性是本地 <see cref="DateTime"/>，落盘样本是 Unix 毫秒；换算一律走
/// <see cref="UnixTime"/>（曲线整体偏移一个时区差肉眼看不出来，只能靠单一实现 + 单测守）。
/// </para>
/// </remarks>
public static class HistoryChart
{
    /// <summary>绘图区元素在渲染树中的 Tag（运行端据此取用，约定同 <c>TrendChart</c>）。</summary>
    public const string ChartTag = "HistoryChart";

    /// <summary>查询/绘制的默认点数上限（运行端按控件宽度推导，见 <see cref="ResolveMaxPointCount"/>）。</summary>
    public const int DefaultMaxPointCount = 800;

    /// <summary>跨度超过这个值就带上日期标签：一整天的刻度全显示 00:00:00 是读不出来的。</summary>
    private const long DateLabelThresholdMs = 6 * 60 * 60 * 1000L;

    /// <summary>
    /// 建图表元素。
    /// </summary>
    /// <param name="designMode">
    /// 设计态：只画坐标轴/网格 + 说明文字（禁用命中，让画布能选中控件）。
    /// 时间窗取配置的 From..To；配置不合法时退回"最近 1 小时"作示意，保证预览图不是一片空白。
    /// </param>
    public static FrameworkElement Create(HistoricalTrendWidget widget, bool designMode)
    {
        var tags = TrendChart.CleanTags(widget.TagNames);
        var rangeValid = IsRangeValid(widget.From, widget.To);
        var (startMs, endMs) = rangeValid
            ? ResolveWindow(widget.From, widget.To)
            : ResolveWindow(DateTime.Now.AddHours(-1), DateTime.Now);

        var (yMin, yMax) = ResolveLimits(widget);

        var plot = new TrendPlot
        {
            Tag = ChartTag,
            Palette = TrendChart.Palette,
            DesignMode = designMode,
            WindowStartMs = startMs,
            WindowEndMs = endMs,
            FixedYMin = yMin,
            FixedYMax = yMax,
            TimeLabelFormat = ResolveTimeLabelFormat(endMs - startMs),
            StatusText = BuildStatusText(tags, Array.Empty<int>(), designMode, rangeValid),
        };
        plot.Tags.AddRange(tags);

        var root = new Grid { Background = Brushes.White, ClipToBounds = true };
        root.Children.Add(plot);

        plot.InvalidateVisual();   // 设计态首帧就要画出来（预览图走 RenderTargetBitmap，不会等下一次布局）
        return ScreenRenderer.SafeDesign(root, designMode);
    }

    /// <summary>
    /// 套用一批历史样本：与 <see cref="HistoricalTrendWidget.TagNames"/> **同序**（清洗后）逐条set 曲线，
    /// 并刷新时间窗、Y 轴范围与状态提示。
    /// </summary>
    /// <param name="chartHost">
    /// <see cref="Create"/> 返回的元素（渲染器把控件模型挂在它的 Tag 上，运行端据此取回绘图区）；
    /// 也接受已被 <c>UnwrapBorderRadius</c> 剥过的绘图区本身。
    /// </param>
    /// <param name="samplesPerTag">每个变量的历史样本（时间正序，来自降采样查询）；缺项按"无数据"处理。</param>
    /// <param name="statusOverride">
    /// 由调用方接管状态文案（例如"历史查询失败：…"，或变量名没解析到"变量未被识别：…"）。
    /// 非空时覆盖默认文案。
    /// </param>
    public static void Apply(FrameworkElement chartHost, HistoricalTrendWidget widget,
        IReadOnlyList<IReadOnlyList<TrendSample>> samplesPerTag, string? statusOverride = null)
    {
        var plot = chartHost as TrendPlot ?? ScreenRenderer.FindTaggedChild<TrendPlot>(chartHost, ChartTag);
        if (plot == null) return;

        var tags = TrendChart.CleanTags(widget.TagNames);
        var rangeValid = IsRangeValid(widget.From, widget.To);
        var (startMs, endMs) = rangeValid
            ? ResolveWindow(widget.From, widget.To)
            : ResolveWindow(DateTime.Now.AddHours(-1), DateTime.Now);

        plot.Tags.Clear();
        plot.Tags.AddRange(tags);
        plot.Series.Clear();
        for (var i = 0; i < tags.Count; i++)
            plot.Series.Add(i < samplesPerTag.Count ? samplesPerTag[i] : Array.Empty<TrendSample>());

        plot.WindowStartMs = startMs;
        plot.WindowEndMs = endMs;
        var (yMin, yMax) = ResolveLimits(widget);
        plot.FixedYMin = yMin;
        plot.FixedYMax = yMax;
        plot.TimeLabelFormat = ResolveTimeLabelFormat(endMs - startMs);

        var counts = plot.Series.Select(s => s.Count).ToArray();
        plot.StatusText = statusOverride
            ?? BuildStatusText(tags, counts, designMode: false, rangeValid);

        plot.InvalidateVisual();
    }

    /// <summary>起止时间是否可用（结束必须晚于开始；相等会得到零宽窗口，画不出来）。</summary>
    public static bool IsRangeValid(DateTime from, DateTime to) => to > from;

    /// <summary>把本地起止时间转成绘图用的 Unix 毫秒窗口。</summary>
    public static (long StartMs, long EndMs) ResolveWindow(DateTime from, DateTime to)
        => (UnixTime.ToMilliseconds(from), UnixTime.ToMilliseconds(to));

    /// <summary>
    /// Y 轴范围：<see cref="HistoricalTrendWidget.AutoScale"/> 打开时按数据自适应
    /// （填了 YMin/YMax 的一端仍按其固定）；关闭时固定到 YMin/YMax，未填则退回 0..100。
    /// </summary>
    public static (double? Min, double? Max) ResolveLimits(HistoricalTrendWidget widget)
    {
        var min = TrendChart.ResolveLimit(widget.YMin);
        var max = TrendChart.ResolveLimit(widget.YMax);

        if (!widget.AutoScale)
        {
            min ??= 0;
            max ??= 100;
        }

        return (min, max);
    }

    /// <summary>
    /// 单条曲线的点数上限：取绘图宽度像素量级（一个像素一个点就够，多给也没有分辨率收益），
    /// 并设上下限防止控件被拉到极小/极大时查询量失控。
    /// </summary>
    public static int ResolveMaxPointCount(HistoricalTrendWidget widget, double? pixelWidth = null)
        => Math.Clamp((int)Math.Round(pixelWidth ?? widget.Width), 120, 2000);

    /// <summary>跨度较大时时间刻度带日期（否则跨天刻度全是同样的时刻，读不出是哪一天）。</summary>
    public static string ResolveTimeLabelFormat(long windowMs)
        => windowMs >= DateLabelThresholdMs ? "MM-dd HH:mm" : "HH:mm:ss";

    /// <summary>
    /// 状态/提示文案。空串表示"有数据，正常画"。
    /// </summary>
    /// <param name="pointsPerTag">每条曲线的点数（与 tags 同序）。</param>
    /// <param name="rangeValid">见 <see cref="IsRangeValid"/>。</param>
    public static string BuildStatusText(IReadOnlyList<string> tags, IReadOnlyList<int> pointsPerTag,
        bool designMode, bool rangeValid)
    {
        if (tags.Count == 0)
            return "未绑定变量：在属性面板的「变量列表」里填变量名（可多个）";

        if (!rangeValid)
            return "时间范围不合法：请把「结束时间」设为晚于「开始时间」";

        if (designMode)
            return $"设计预览：运行时在此显示 {tags.Count} 条历史曲线（{string.Join("、", tags)}）";

        if (pointsPerTag.Count == 0 || pointsPerTag.All(c => c == 0))
            return "该时间段没有历史采样（采样每 5 秒落盘一次，请确认运行端在这段时间采集过这些变量）";

        var missing = new List<string>();
        for (var i = 0; i < tags.Count && i < pointsPerTag.Count; i++)
            if (pointsPerTag[i] == 0) missing.Add(tags[i]);

        return missing.Count == 0
            ? string.Empty
            : $"暂无采样数据：{string.Join("、", missing)}（变量名需与其它控件一致，通常是「分组.变量名」）";
    }
}
