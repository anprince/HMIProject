using System.Reflection;

namespace Hmi.Core;

/// <summary>画面定义（所有窗口平等，通过引用关系决定运行时层级）</summary>
public sealed class Screen
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "Screen1";
    public int ScreenNumber { get; set; }
    public double Width { get; set; } = 1024;
    public double Height { get; set; } = 768;
    public ColorArgb? BackgroundColor { get; set; }
    public List<Widget> Widgets { get; set; } = new();
    public int MinSecurityLevel { get; set; }
    public string? Transition { get; set; } // None / Fade / Slide
    public int TransitionMs { get; set; } = 200;

    // ─── 重叠窗口引用（EBPro 三层语义，从下到上） ───

    /// <summary>底层窗口 ID（可为 null）：位于主画面背景色之上、中层画面之下（公共底图/装饰等）</summary>
    public string? BottomScreenId { get; set; }

    /// <summary>中层窗口 ID（可为 null）：位于主画面背景色之上、主画面控件之下</summary>
    public string? MiddleScreenId { get; set; }

    /// <summary>顶层窗口 ID（可为 null）：位于主画面所有控件之上</summary>
    public string? TopScreenId { get; set; }

    /// <summary>是否显示半透明遮罩</summary>
    public bool ShowOverlay { get; set; }

    /// <summary>遮罩颜色（默认半透明黑）</summary>
    public ColorArgb? OverlayColor { get; set; } = new ColorArgb(128, 0, 0, 0);

    // ─── 工具方法 ───

    /// <summary>
    /// 按画面顺序递归枚举全部控件（含 <c>GroupContainer</c> 内的子控件）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="GetAllReferencedTagNames"/> 的收集口径一致：子控件靠反射读 <c>Children</c>，
    /// 因为 Hmi.Core 不能引用 Hmi.Controls（控件具体类型在更上层）。
    /// 运行时解析地址偏移、收集直接地址元数据都走这一份遍历，避免"组内控件被漏掉"。
    /// </remarks>
    public static IEnumerable<Widget> EnumerateWidgets(IEnumerable<Screen> screens)
    {
        foreach (var screen in screens)
        {
            if (screen == null) continue;
            foreach (var w in EnumerateWidgets(screen.Widgets))
                yield return w;
        }
    }

    /// <summary>递归枚举控件集合（含组容器子控件）。</summary>
    public static IEnumerable<Widget> EnumerateWidgets(IEnumerable<Widget> widgets)
    {
        foreach (var w in widgets)
        {
            if (w == null) continue;
            yield return w;

            var childrenProp = w.GetType().GetProperty("Children", BindingFlags.Public | BindingFlags.Instance);
            if (childrenProp?.GetValue(w) is IEnumerable<Widget> children)
            {
                foreach (var child in EnumerateWidgets(children))
                    yield return child;
            }
        }
    }

    /// <summary>
    /// 收集指定画面列表中所有控件引用的 TagName / DirectAddress / Bindings.TagName。
    /// 递归处理 GroupContainerWidget 内的子控件。
    /// </summary>
    public static HashSet<string> GetAllReferencedTagNames(IEnumerable<Screen> screens)
    {
        var names = new HashSet<string>();

        foreach (var screen in screens)
        {
            if (screen == null) continue;
            CollectFromWidgets(screen.Widgets, names);
        }

        return names;
    }

    private static void CollectFromWidgets(IEnumerable<Widget> widgets, HashSet<string> names)
    {
        foreach (var w in widgets)
        {
            if (w == null) continue;

            // 1. 按 DataSource 路由：直接地址模式 → 收生效地址（含偏移）；变量模式 → 收 TagName
            if (w is IHasDataBinding d)
            {
                if (d.DataSource == DataSourceType.DirectAddress)
                {
                    // 必须收「偏移解析后」的地址：控件运行时读的是这个 key，
                    // 收基址会建出一个没人用的虚拟 Tag，控件永远读不到值。
                    var effectiveAddress = d.EffectiveDirectAddress;
                    if (!string.IsNullOrEmpty(effectiveAddress))
                        names.Add(effectiveAddress);

                    // 索引变量本身也要常驻轮询，否则运行时拿不到它的值，偏移永远不生效。
                    if (!string.IsNullOrEmpty(d.DirectAddressOffsetTag))
                        names.Add(d.DirectAddressOffsetTag);
                }
                else
                {
                    if (!string.IsNullOrEmpty(d.TagName))
                        names.Add(d.TagName);
                }
            }

            // 2. 子类 TagNames（多值绑定，如 RealtimeTrendWidget，始终为变量模式）
            var tagNamesProp = w.GetType().GetProperty("TagNames", BindingFlags.Public | BindingFlags.Instance);
            if (tagNamesProp?.GetValue(w) is IEnumerable<string> tagNamesList)
            {
                foreach (var tn in tagNamesList)
                    if (!string.IsNullOrEmpty(tn)) names.Add(tn);
            }

            // 2.5 IExtraTagNamesSource（多绑定扩展点，如气缸控件的到位信号；始终为变量模式）
            if (w is IExtraTagNamesSource extraSource)
            {
                foreach (var tn in extraSource.GetExtraTagNames())
                    if (!string.IsNullOrEmpty(tn)) names.Add(tn);
            }

            // 3. 子类 Slices（如 PieChartWidget 的 List<(string Label, string TagName)>，始终为变量模式）
            var slicesProp = w.GetType().GetProperty("Slices", BindingFlags.Public | BindingFlags.Instance);
            if (slicesProp?.GetValue(w) is IEnumerable<object> slices)
            {
                foreach (var slice in slices)
                {
                    var tn = slice?.GetType().GetProperty("TagName")?.GetValue(slice) as string;
                    if (!string.IsNullOrEmpty(tn)) names.Add(tn);
                }
            }

            // 3.5 子类 Bars（如柱状图 BarGraphWidget 的 List<BarItem>，始终为变量模式）
            var barsProp = w.GetType().GetProperty("Bars", BindingFlags.Public | BindingFlags.Instance);
            if (barsProp?.GetValue(w) is IEnumerable<object> bars)
            {
                foreach (var bar in bars)
                {
                    var tn = bar?.GetType().GetProperty("TagName")?.GetValue(bar) as string;
                    if (!string.IsNullOrEmpty(tn)) names.Add(tn);
                }
            }

            // 4. Bindings 列表（始终为变量模式）
            foreach (var b in w.Bindings)
            {
                if (!string.IsNullOrEmpty(b.TagName))
                    names.Add(b.TagName);
            }

            // 5. 递归处理 GroupContainerWidget 的子控件
            var childrenProp = w.GetType().GetProperty("Children", BindingFlags.Public | BindingFlags.Instance);
            if (childrenProp?.GetValue(w) is IEnumerable<Widget> children)
                CollectFromWidgets(children, names);
        }
    }

    /// <summary>
    /// 收集画面列表中所有**多值绑定**控件的变量名（即 <c>TagNames</c>，如趋势控件），
    /// 供趋势缓冲 <c>Configure</c> 使用。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="GetAllReferencedTagNames"/> 的区别是刻意**不**收敛值绑定与直接地址：
    /// 趋势缓冲按变量分配环形缓冲（容量 3600 点时每个约 57KB），无关变量不该占用，
    /// 而字符串类、快照类变量进缓冲也没有意义。
    /// 与既有采集一样用反射读属性——Hmi.Core 不能引用 Hmi.Controls，控件类型在更上层。
    /// </remarks>
    public static HashSet<string> GetTrendTagNames(IEnumerable<Screen> screens)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var screen in screens)
        {
            if (screen == null) continue;
            CollectMultiValueTagNames(screen.Widgets, names);
        }

        return names;
    }

    private static void CollectMultiValueTagNames(IEnumerable<Widget> widgets, HashSet<string> names)
    {
        foreach (var w in widgets)
        {
            if (w == null) continue;

            // TagNames（RealtimeTrendWidget / HistoricalTrendWidget）
            var tagNamesProp = w.GetType().GetProperty("TagNames", BindingFlags.Public | BindingFlags.Instance);
            if (tagNamesProp?.GetValue(w) is IEnumerable<string> tagNamesList)
            {
                foreach (var tn in tagNamesList)
                    if (!string.IsNullOrEmpty(tn)) names.Add(tn);
            }

            // 递归处理 GroupContainerWidget 的子控件
            var childrenProp = w.GetType().GetProperty("Children", BindingFlags.Public | BindingFlags.Instance);
            if (childrenProp?.GetValue(w) is IEnumerable<Widget> children)
                CollectMultiValueTagNames(children, names);
        }
    }
}
