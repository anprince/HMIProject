using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 实时趋势的装配层：建「状态提示 + 绘图区」，并把样本与时间窗口喂给绘图区。
/// </summary>
/// <remarks>
/// <para>
/// 绘制本身在 <see cref="TrendPlot"/>（纯 WPF）。本类不持有任何跨帧状态——
/// 状态就是绘图区元素上的「当前窗口 + 样本」，元素被移出视觉树即随之释放，不需要全局表。
/// </para>
/// <para>
/// 每帧都传「窗口内的全部样本」而不是增量：一帧内的去重与裁剪交给绘图区按时间戳过滤，
/// 这样切回画面、改窗口、改 Y 轴范围都不需要额外的状态机，也天然修掉"整窗样本被重复描点"。
/// </para>
/// </remarks>
public static class TrendChart
{
    /// <summary>绘图区元素在渲染树中的 Tag（与 GaugeNeedle / LedPanel 同一约定，运行端据此取用）。</summary>
    public const string ChartTag = "TrendChart";

    /// <summary>状态/提示文本（画在绘图控件内部，见 <see cref="TrendPlot.StatusText"/>）。</summary>

    /// <summary>曲线配色：按变量序号取，保证同一条曲线每次渲染颜色稳定。历史趋势/饼图共用同一套（internal 共享）。</summary>
    internal static readonly Color[] Palette =
    {
        Color.FromRgb(0x21, 0x96, 0xF3), // 蓝
        Color.FromRgb(0xFF, 0x70, 0x43), // 橙
        Color.FromRgb(0x66, 0xBB, 0x6A), // 绿
        Color.FromRgb(0xAB, 0x47, 0xBC), // 紫
        Color.FromRgb(0xFF, 0xCA, 0x28), // 黄
        Color.FromRgb(0x26, 0xA6, 0x9A), // 青
        Color.FromRgb(0xEC, 0x40, 0x7A), // 粉
        Color.FromRgb(0x8D, 0x6E, 0x63), // 棕
    };

    /// <summary>
    /// 建图表元素。
    /// </summary>
    /// <param name="designMode">
    /// 设计态：只画坐标轴/网格与提示（并禁用命中，让画布能选中控件），时间轴取"最近 10 秒"作示意；
    /// 运行态：画空坐标轴，等运行端 <see cref="Apply"/> 推点。
    /// </param>
    public static FrameworkElement Create(RealtimeTrendWidget widget, bool designMode)
    {
        var tags = CleanTags(widget.TagNames);
        var now = DateTime.Now;

        var plot = new TrendPlot
        {
            Tag = ChartTag,
            Palette = Palette,
            DesignMode = designMode,
            StatusText = BuildStatusText(tags, Array.Empty<int>(), designMode),
        };
        plot.Tags.AddRange(tags);

        if (designMode)
        {
            // 设计态没有数据：给一段固定范围，让网格与刻度画出来（否则图上只有一片白）
            plot.WindowStartMs = ToUnixMs(now.AddSeconds(-10));
            plot.WindowEndMs = ToUnixMs(now);
            plot.FixedYMin = ResolveLimit(widget.YMin) ?? 0;
            plot.FixedYMax = ResolveLimit(widget.YMax) ?? 100;
        }
        else
        {
            plot.WindowStartMs = ToUnixMs(now.AddSeconds(-Math.Max(1, widget.TimeWindowSec)));
            plot.WindowEndMs = ToUnixMs(now);
            plot.FixedYMin = ResolveLimit(widget.YMin);
            plot.FixedYMax = ResolveLimit(widget.YMax);
        }

        var root = new Grid { Background = Brushes.White, ClipToBounds = true };
        root.Children.Add(plot);

        plot.InvalidateVisual();   // 设计态首帧就要画出来（预览图走 RenderTargetBitmap，不会等下一次布局）
        return ScreenRenderer.SafeDesign(root, designMode);
    }

    /// <summary>
    /// 推点：更新绘图区的时间窗口与各曲线样本，并按样本情况刷新状态提示。
    /// </summary>
    /// <param name="chartHost">
    /// <see cref="Create"/> 返回的那个元素（渲染器把控件模型挂在它的 Tag 上，运行端用它取回绘图区）。
    /// </param>
    /// <param name="samplesPerTag">
    /// 与 <see cref="RealtimeTrendWidget.TagNames"/> 同序的样本（时间正序，来自 TrendBuffer.GetRecent）。
    /// 每帧传"整窗"即可：绘图区按时间窗口过滤，切回画面时首帧就能补满历史。
    /// </param>
    /// <param name="nowLocal">当前本地时间（由调用方给，便于测试）。</param>
    public static void Apply(FrameworkElement chartHost, RealtimeTrendWidget widget,
        IReadOnlyList<IReadOnlyList<TrendSample>> samplesPerTag, DateTime nowLocal,
        IReadOnlyList<string>? untracked = null)
    {
        // 宿主可能是控件的根元素，也可能已被 UnwrapBorderRadius 剥成绘图控件本身——两种都接受
        var plot = chartHost as TrendPlot ?? ScreenRenderer.FindTaggedChild<TrendPlot>(chartHost, ChartTag);
        if (plot == null) return;

        var tags = CleanTags(widget.TagNames);
        var windowMs = Math.Max(1, widget.TimeWindowSec) * 1000L;
        var nowMs = ToUnixMs(nowLocal);

        plot.Tags.Clear();
        plot.Tags.AddRange(tags);
        plot.Series.Clear();
        for (var i = 0; i < tags.Count; i++)
            plot.Series.Add(i < samplesPerTag.Count ? samplesPerTag[i] : Array.Empty<TrendSample>());

        plot.WindowStartMs = nowMs - windowMs;
        plot.WindowEndMs = nowMs;
        plot.FixedYMin = ResolveLimit(widget.YMin);
        plot.FixedYMax = ResolveLimit(widget.YMax);

        // 有数据就不显示提示（提示是半透明白底，压在曲线上会挡视线）
        var counts = plot.Series.Select(s => s.Count).ToArray();
        plot.StatusText = BuildStatusText(tags, counts, designMode: false, untracked);

        plot.InvalidateVisual();
    }

    /// <summary>单条曲线在窗口内的点数上限（调用方据此向 TrendBuffer 取样本，避免整缓冲搬来搬去）。</summary>
    /// <remarks>按 20Hz 采样估上界；容量上限与 TrendBuffer 的一致（3600）。</remarks>
    public static int WindowPointCap(int timeWindowSec)
        => Math.Clamp(Math.Max(1, timeWindowSec) * 20, 60, 3600);

    /// <summary>NaN → 自动适应（null）；其余原样作为固定上下限。</summary>
    public static double? ResolveLimit(double configured) => double.IsNaN(configured) ? null : configured;

    /// <summary>
    /// 状态/提示文案。
    /// </summary>
    /// <param name="pointCounts">每条曲线当前点数；空数组表示"还没有数据"。设计态不使用。</param>
    /// <param name="untracked">
    /// 未被趋势缓冲追踪的变量（= 变量名解析不到，通常是漏了分组前缀）。
    /// 由调用方比对 <c>TrendBuffer.TrackedTags</c> 得出——渲染层不依赖引擎。
    /// </param>
    public static string BuildStatusText(IReadOnlyList<string> tags, IReadOnlyList<int> pointCounts,
        bool designMode, IReadOnlyList<string>? untracked = null)
    {
        if (tags.Count == 0)
            return "未绑定变量：在属性面板的「变量列表」里填变量名（可多个）";

        if (designMode)
            return $"设计预览：运行时在此显示 {tags.Count} 条实时曲线（{string.Join("、", tags)}）";

        // 变量名根本没被识别时要说清"名字不对"，而不是笼统的"等待采样"——
        // 实测最常见的错法就是只写变量名（"Speed"），而工程里的全名是"数值.Speed"。
        if (untracked is { Count: > 0 })
            return $"变量未被识别：{string.Join("、", untracked)}（写法需与其它控件一致，通常是「分组.变量名」）";

        if (pointCounts.Count == 0 || pointCounts.All(c => c == 0))
            return "等待采样…（变量已在追踪，收到第一个样本后开始绘制）";

        var missing = new List<string>();
        for (var i = 0; i < tags.Count && i < pointCounts.Count; i++)
            if (pointCounts[i] == 0) missing.Add(tags[i]);

        return missing.Count == 0
            ? string.Empty
            // 变量名要写成"分组.变量名"（与其它控件里的写法一致）——实测最常见的错法就是只写变量名
            : $"暂无采样数据：{string.Join("、", missing)}（变量名需与其它控件一致，通常是「分组.变量名」；也请检查设备连接）";
    }

    /// <summary>去掉空白项——属性面板里手填时很容易留下空行，空变量名进缓冲会白占内存。</summary>
    public static List<string> CleanTags(IEnumerable<string>? tags)
        => tags == null
            ? new List<string>()
            : tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct().ToList();

    public static long ToUnixMs(DateTime localTime)
        => new DateTimeOffset(DateTime.SpecifyKind(localTime, DateTimeKind.Local)).ToUnixTimeMilliseconds();
}
