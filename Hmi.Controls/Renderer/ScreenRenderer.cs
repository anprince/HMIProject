using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 柱状图（图表模式）的绘图区几何与量程换算。
/// 渲染（RenderBarChart）与运行时刷新（ApplyBarChartValues）共用同一套计算，
/// 消除"设计态与运行态量程/柱高不一致"的问题。
/// </summary>
public sealed class BarChartGeometry
{
    public double Left;
    public double Top;
    public double PlotW;
    public double PlotH;
    public double Lo;
    public double Hi;
    public double FontSize;

    public double X(double t) => Left + PlotW * t;
    public double Y(double v) => Top + PlotH * (1 - (v - Lo) / Math.Max(Hi - Lo, double.Epsilon));

    /// <summary>按控件尺寸与当前各柱数值计算绘图区与量程。</summary>
    public static BarChartGeometry Compute(BarGraphWidget w, IReadOnlyList<double> values)
    {
        var width = Math.Max(w.Width, 60);
        var height = Math.Max(w.Height, 60);
        var fontSize = Math.Max(9, Math.Min(12, height * 0.09));

        var g = new BarChartGeometry
        {
            FontSize = fontSize,
            Left = fontSize * 3.4,
            Top = w.ShowValue ? fontSize * 1.6 : fontSize * 0.4
        };
        g.PlotW = Math.Max(10, width - g.Left - fontSize * 0.4);
        g.PlotH = Math.Max(10, height - g.Top - fontSize * 1.8);

        var dataMin = values.Count > 0 ? values.Min() : 0d;
        var dataMax = values.Count > 0 ? values.Max() : 0d;
        g.Lo = w.AutoScale ? Math.Min(0, dataMin) : w.Min;
        g.Hi = w.AutoScale ? g.Lo + NiceCeil(Math.Max(dataMax - g.Lo, 1e-6)) : w.Max;
        if (g.Hi <= g.Lo) g.Hi = g.Lo + 1;
        return g;
    }

    /// <summary>把量程跨度取整到"好看的刻度"（1 / 2 / 2.5 / 5 × 10^n）。</summary>
    public static double NiceCeil(double value)
    {
        if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value)) return 1;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(value)));
        var n = value / pow;
        var nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return nice * pow;
    }
}

/// <summary>
/// 温度计几何布局参数。仅依赖控件尺寸与 Min/Max（与当前值无关），
/// 渲染（RenderThermometer）与运行时刷新（UpdateThermometerValue）共用同一套计算，
/// 消除设计态/运行态几何漂移，并保证液柱自底向上对齐玻璃管与球泡。
/// </summary>
public sealed class ThermometerGeometry
{
    public double Width;
    public double Height;
    public double TubeW;
    public double TubeOuterW;
    public double BulbR;
    public double BulbD;
    public double TopPad;
    public double BotPad;
    public double TubeAvailH;
    public double TubeTop;
    public double TubeBottom;
    public double TubeCenterX;
    public double TubeLeft;
    public double TubeRight;

    public static ThermometerGeometry Compute(double width, double height, double min, double max)
    {
        const double MIN_W = 40, MIN_H = 80;
        var w = Math.Max(width, MIN_W);
        var h = Math.Max(height, MIN_H);

        var tubeW = Math.Max(w * 0.18, 10);
        var tubeOuterW = tubeW + Math.Max(w * 0.025, 2.5);
        var bulbR = tubeOuterW * 1.05;
        var bulbD = bulbR * 2;
        var topPad = Math.Max(h * 0.06, 8);
        var botPad = Math.Max(h * 0.02, 4);
        // 球泡完整落在控件高度内：球泡底 = tubeBottom + bulbR*1.6，需等于 height - botPad，
        // 故可用管长按 bulbR*1.6 预留（替代原 bulbD*0.45，原值会让球泡底部溢出控件）。
        var tubeAvailH = h - topPad - botPad - bulbR * 1.6;
        var tubeTop = topPad;
        var tubeBottom = topPad + tubeAvailH;
        var tubeCenterX = w / 2;

        return new ThermometerGeometry
        {
            Width = w,
            Height = h,
            TubeW = tubeW,
            TubeOuterW = tubeOuterW,
            BulbR = bulbR,
            BulbD = bulbD,
            TopPad = topPad,
            BotPad = botPad,
            TubeAvailH = tubeAvailH,
            TubeTop = tubeTop,
            TubeBottom = tubeBottom,
            TubeCenterX = tubeCenterX,
            TubeLeft = tubeCenterX - tubeOuterW / 2,
            TubeRight = tubeCenterX + tubeOuterW / 2,
        };
    }
}

/// <summary>
/// 仪表盘几何布局参数。仅依赖控件尺寸与弧度模式（与当前值无关），
/// 渲染（RenderGauge）与运行时刷新（UpdateGaugeValue）共用同一套计算，
/// 消除设计态/运行态几何漂移，并保证刻度、数字、指针、中央文字互不遮挡。
/// </summary>
public sealed class GaugeGeometry
{
    public double Width;
    public double Height;
    public double Cx;                   // 圆心 X
    public double Cy;                   // 圆心 Y
    public double R;                    // 刻度带中心线半径
    public double StartDeg;             // 起始极角（12 点钟为 0°，顺时针为正）：Half=-90 / ThreeQuarter=-135
    public double SweepDeg;             // 扫过角度：Half=180 / ThreeQuarter=270
    public double ArcThickness;         // 外圈刻度带弧线粗细
    public double TickOuterR;           // 刻度线外端半径（贴刻度带内沿）
    public double TickMajorInnerR;      // 主刻度线内端半径
    public double TickMinorInnerR;      // 次刻度线内端半径
    public double NumeralR;             // 刻度数字所在半径（刻意大于指针长度，指针永不会盖住数字）
    public double NeedleLen;            // 指针长度（尖端恒止于数字内圈之内）
    public double NumeralFontSize;      // 刻度数字字号
    public double TextTop;              // 中央文字块顶部 Y
    public double TextWidth;            // 中央文字块宽度
    public double ValueFontSize;        // 中央数值字号
    public double UnitFontSize;         // 单位字号
    public double TitleFontSize;        // 底部标题字号

    /// <summary>极坐标（12 点钟为 0°、顺时针为正）转笛卡尔坐标。</summary>
    public static Point Polar(double cx, double cy, double r, double deg)
    {
        var rad = deg * Math.PI / 180;
        return new Point(cx + r * Math.Sin(rad), cy - r * Math.Cos(rad));
    }

    /// <summary>把数值按 [min,max] 归一化后映射为极角（度）。越界值自动 clamp。</summary>
    public double AngleFor(double val, double min, double max)
    {
        var range = Math.Max(max - min, double.Epsilon);
        var level = Math.Clamp((val - min) / range, 0.0, 1.0);
        return StartDeg + level * SweepDeg;
    }

    /// <summary>把数值按 [min,max] 归一化为 0~1。越界值自动 clamp。</summary>
    public static double LevelFor(double val, double min, double max)
    {
        var range = Math.Max(max - min, double.Epsilon);
        return Math.Clamp((val - min) / range, 0.0, 1.0);
    }

    public static GaugeGeometry Compute(double width, double height, GaugeArcAngle arc)
    {
        const double MIN_W = 60, MIN_H = 50;
        var w = Math.Max(width, MIN_W);
        var h = Math.Max(height, MIN_H);

        var half = arc == GaugeArcAngle.Half;

        // 半圆：圆心下移，把下方约一半高度让给中央三行文字；
        // 3/4 圆：圆心居中，文字块压在圆内下部（故指针相对更短）。
        var cx = w / 2;
        var cy = half ? h * 0.52 : h / 2;
        var r = half
            ? Math.Max(Math.Min(w / 2 - 4, cy - 4), 8)
            : Math.Max(Math.Min(w / 2, h / 2) * 0.82, 8);

        var arcThickness = Math.Clamp(r * 0.09, 3, 20);
        var majorTickLen = r * 0.10;
        var minorTickLen = r * 0.05;
        var tickOuterR = r - arcThickness / 2 - 1;
        var needleLen = r * (half ? 0.70 : 0.62);
        // 数字环刻意排在指针尖端之外，从几何上杜绝指针扫过时压住读数
        var numeralR = needleLen + r * 0.06;

        return new GaugeGeometry
        {
            Width = w,
            Height = h,
            Cx = cx,
            Cy = cy,
            R = r,
            StartDeg = half ? -90 : -135,
            SweepDeg = half ? 180 : 270,
            ArcThickness = arcThickness,
            TickOuterR = tickOuterR,
            TickMajorInnerR = tickOuterR - majorTickLen,
            TickMinorInnerR = tickOuterR - minorTickLen,
            NumeralR = numeralR,
            NeedleLen = needleLen,
            NumeralFontSize = Math.Clamp(r * 0.12, 7, 24),
            TextTop = cy + (half ? r * 0.05 : r * 0.42),
            TextWidth = Math.Max(w * 0.6, 40),
            ValueFontSize = Math.Clamp(r * (half ? 0.26 : 0.22), 10, 72),
            UnitFontSize = Math.Clamp(r * (half ? 0.11 : 0.10), 8, 36),
            TitleFontSize = Math.Clamp(r * (half ? 0.13 : 0.12), 8, 42),
        };
    }
}

public sealed class ScreenRenderer : IScreenRenderer
{
    private readonly Func<string, string> _resolveText;

    /// <summary>控件注册表——渲染分派由它查表取 RenderFactory（不再用硬编码 switch）</summary>
    private readonly WidgetRegistry _registry;

    /// <summary>无参构造：使用进程级共享的默认注册表（仅供测试/兜底路径；宿主应走 DI 注入的重载）</summary>
    public ScreenRenderer() : this(WidgetRegistry.Default, null) { }

    /// <summary>指定本地化解析器的构造：使用进程级共享的默认注册表</summary>
    public ScreenRenderer(Func<string, string> resolveText) : this(WidgetRegistry.Default, resolveText) { }

    /// <summary>
    /// 完整构造：显式指定控件注册表。宿主（Studio/Runtime）必须通过 DI 传入容器里那个单例，
    /// 否则插件在 OnInitialized 注册的控件不会被本渲染器看到（退回 Default 会静默渲染失败）。
    /// </summary>
    public ScreenRenderer(WidgetRegistry registry, Func<string, string>? resolveText = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _resolveText = resolveText ?? (Func<string, string>)(static s => s);
    }

    private static Color ToMediaColor(ColorArgb c) =>
        new() { A = c.A, R = c.R, G = c.G, B = c.B };

    /// <summary>
    /// 画面 Id → 画面名（可选）。仅供设计期占位显示与提示使用：未注入时占位文案直接显示画面 Id。
    /// 宿主（Studio 设计画布 / 运行端 / 离线出图）各注入一次即可。
    /// </summary>
    public Func<string, string?>? ScreenNameResolver { get; set; }

    /// <summary>解析 @lang:key 格式的文本</summary>
    internal string T(string? text) => _resolveText(text ?? "");

    /// <summary>
    /// 供宿主（运行端刷新路径、语言切换增量刷新）复用的文本解析委托。
    /// 与 <see cref="T"/> 同一解析器，只是对外可见。
    /// </summary>
    public Func<string, string> Translate => _resolveText;

    /// <summary>
    /// 控件文本解析：显式 key（<c>TextKey</c> 等）优先，其次才是字面量里的 <c>@lang:</c> 前缀。
    /// </summary>
    /// <param name="literal">控件上的字面文本（可能带旧的 <c>@lang:</c> 前缀）。</param>
    /// <param name="key">显式词条 Key；空则走字面量解析。</param>
    /// <remarks>
    /// Key 查不到时解析器会原样返回 Key 本身，此时回退字面量——否则画面上会直接显示键名。
    /// 迁移（<c>WidgetTextKeyMigration</c>）会把旧前缀搬进 Key 并清空字面量，
    /// 这类"Key 缺失"由工程检查提前报出，不靠显示兜底。
    /// </remarks>
    public string ResolveWidgetText(string? literal, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return T(literal);

        var resolved = _resolveText(key);
        if (!string.Equals(resolved, key, StringComparison.Ordinal)) return resolved;

        return string.IsNullOrEmpty(literal) ? resolved : T(literal);
    }

    /// <summary>
    /// 语言切换时的增量刷新：原地改纯文本控件的文案，返回需要宿主按元素重建的控件及其顶层元素。
    /// </summary>
    /// <param name="root">渲染树根（运行端传 ScreenHost）。</param>
    /// <returns>需要重建的元素列表；空表示全部原地改完。</returns>
    /// <remarks>
    /// 只对"文案在渲染时一次性写死"的复杂控件（报警条/报警列表/历史报警/事件/登录/配方/声音/视频）
    /// 返回重建——它们的表头与内建文案由 <c>T("@lang:...")</c> 生成，改文本节点没有意义。
    /// 其余控件（灯、数值、趋势等）没有可切换文案，不重建，避免丢运行期状态。
    /// </remarks>
    public IReadOnlyList<(Widget Widget, FrameworkElement Element)> RefreshLocalizedTexts(DependencyObject root)
    {
        var pending = new List<(Widget, FrameworkElement)>();
        WalkForLocalizedText(root, pending);
        return pending;
    }

    private void WalkForLocalizedText(DependencyObject parent, List<(Widget, FrameworkElement)> pending)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child) continue;

            var actual = UnwrapRadius(child);
            if (actual.Tag is Widget w)
            {
                var handled = ApplyLocalizedText(actual, w);
                if (!handled && NeedsLocalizedRebuild(w))
                {
                    pending.Add((w, child));
                    continue;
                }

                // 组容器等：控件内部还挂着独立控件，继续往下走
                WalkForLocalizedText(actual, pending);
                continue;
            }

            WalkForLocalizedText(child, pending);
        }
    }

    /// <summary>原地改写控件文案；返回 false 表示该类型没有"可原地改"的文本。</summary>
    private bool ApplyLocalizedText(FrameworkElement actual, Widget w)
    {
        switch (w)
        {
            case TextLabelWidget label when actual is Border { Child: TextBlock tbLabel }:
                tbLabel.Text = ResolveWidgetText(label.Text, label.TextKey);
                return true;

            case ScrollLabelWidget scroll when actual is TextBlock tbScroll:
                tbScroll.Text = ResolveWidgetText(scroll.Text, scroll.TextKey);
                return true;

            case ButtonWidget button when actual is System.Windows.Controls.Button btn && btn.Content is string:
                btn.Content = ResolveWidgetText(button.Text, button.TextKey);
                return true;

            case ScreenJumpWidget jump when actual is System.Windows.Controls.Button jumpButton
                                             && jumpButton.Content is string:
                jumpButton.Content = ResolveWidgetText(jump.Label, jump.LabelKey);
                return true;

            case PopupWindowWidget popup when actual is System.Windows.Controls.Button popupButton
                                              && popupButton.Content is string:
                popupButton.Content = ResolveWidgetText(popup.Label, popup.LabelKey);
                return true;

            case ToggleSwitchWidget toggle:
            {
                // 当前开/关态直接从视觉树读（圆钮在第 1 列 = 开），避免依赖运行端缓存
                var thumb = FindTaggedChild<FrameworkElement>(actual, "ToggleThumb");
                if (thumb == null) return false;   // 模板还没展开，只能整元素重建
                ApplyToggleState(actual, toggle, Grid.GetColumn(thumb) == 1, _resolveText);
                return true;
            }
        }

        return false;
    }

    /// <summary>文案在渲染期一次性生成的控件——语言切换只能整元素重建。</summary>
    private static bool NeedsLocalizedRebuild(Widget w) => w is AlarmBarWidget or AlarmDisplayWidget
        or AlarmHistoryWidget or EventDisplayWidget or UserLoginWidget or RecipeCallWidget
        or SoundPlayerWidget or VideoPlayerWidget or ToggleSwitchWidget or PanelWidget
        or GaugeWidget or BitStateSetWidget;

    /// <summary>穿透 <see cref="EnsureBorderRadius"/> 产生的圆角包裹 Border。</summary>
    private static FrameworkElement UnwrapRadius(FrameworkElement fe)
        => fe is Border { Child: FrameworkElement inner } && inner.Tag is Widget ? inner : fe;

    /// <summary>
    /// 设计模式下禁用交互控件的鼠标命中，使事件穿透到 Canvas（否则设计器里点不中、选不中）。
    /// 对所有含交互的控件（按钮/输入框/下拉…）都应在渲染工厂末尾套一层；
    /// 插件程序集同样可调用，以便第三方控件的表现与内置控件一致。
    /// </summary>
    public static FrameworkElement SafeDesign(FrameworkElement fe, bool designMode)
    {
        if (designMode) fe.IsHitTestVisible = false;
        return fe;
    }

    private void ApplyCommon(Widget w, FrameworkElement fe)
    {
        // 统一几何语义：Width/Height 恒等于顶点内容包围盒，旋转中心 = 包围盒中心 = 内容几何中心。
        // 顶点型渲染器（RenderLine/RenderPolyline/RenderPolygon/RenderArcCurve）已在内部显式
        // 设置容器 Width/Height（ClipToBounds=false 防裁剪），故此处不重复设置；
        // 其余控件在此统一设置，两种路径的 Width/Height 语义完全一致，无二义。
        bool isLineType = w is LineWidget or PolylineWidget or PolygonWidget or ArcWidget;
        if (!isLineType)
        {
            fe.Width = w.Width;
            fe.Height = w.Height;
        }
        Canvas.SetLeft(fe, w.X);
        Canvas.SetTop(fe, w.Y);
        fe.Opacity = w.Opacity;
        fe.Visibility = w.Visible ? Visibility.Visible : Visibility.Collapsed;

        // IsEnabled → IHasInteraction
        if (w is IHasInteraction ia)
            fe.IsEnabled = ia.IsEnabled;

        Panel.SetZIndex(fe, w.ZIndex);
        fe.Tag = w;

        // 旋转角度 —— 绕控件几何中心旋转（与 PowerPoint/Figma 一致）
        if (Math.Abs(w.Rotation) > 0.001)
        {
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
            fe.RenderTransform = new RotateTransform(w.Rotation);
        }

        // 通用背景色 → IHasBorder
        if (w is IHasBorder b && b.BackgroundColor.HasValue)
        {
            var bg = new SolidColorBrush(ToMediaColor(b.BackgroundColor.Value));
            if (fe is Control c) c.Background = bg;
            else if (fe is Panel p) p.Background = bg;
            else if (fe is Border br) br.Background = bg;
            else if (fe is TextBlock tb) tb.Background = bg;
        }

        // 圆角半径 → IHasBorder
        if (w is IHasBorder bb && Math.Abs(bb.BorderRadius) > 0.001 && fe is Border border)
            border.CornerRadius = new CornerRadius(bb.BorderRadius);

        // 通用边框 → IHasBorder
        if (w is IHasBorder bd && fe is Control ctrl)
        {
            if (bd.BorderBrush.HasValue)
                ctrl.BorderBrush = new SolidColorBrush(ToMediaColor(bd.BorderBrush.Value));
            if (Math.Abs(bd.BorderThickness) > 0.001)
                ctrl.BorderThickness = new Thickness(bd.BorderThickness);
        }

        // 悬浮提示文本：显式 TooltipKey 优先（缺失回退 TooltipText）
        if (!string.IsNullOrWhiteSpace(w.TooltipKey))
            fe.ToolTip = ResolveWidgetText(w.TooltipText, w.TooltipKey);
        else if (!string.IsNullOrEmpty(w.TooltipText))
            fe.ToolTip = w.TooltipText;
    }

    /// <summary>
    /// 确保 BorderRadius 对所有控件类型生效。
    /// 当 BorderRadius > 0 且渲染元素不是 Border 时，用圆角 Border 包裹实现裁剪效果。
    /// </summary>
    private static FrameworkElement EnsureBorderRadius(Widget w, FrameworkElement fe)
    {
        if (w is not IHasBorder b || Math.Abs(b.BorderRadius) <= 0.001)
            return fe;
        if (fe is Border border)
        {
            border.CornerRadius = new CornerRadius(b.BorderRadius);
            return fe;
        }

        // 非Border元素 → 用圆角Border包裹，ClipToBounds实现圆角裁剪
        var wrapper = new Border
        {
            CornerRadius = new CornerRadius(b.BorderRadius),
            ClipToBounds = true,
            Child = fe
        };

        // 转移布局属性到包裹层
        wrapper.Width = fe.Width;
        wrapper.Height = fe.Height;
        Canvas.SetLeft(wrapper, Canvas.GetLeft(fe));
        Canvas.SetTop(wrapper, Canvas.GetTop(fe));
        Panel.SetZIndex(wrapper, Panel.GetZIndex(fe));
        wrapper.Opacity = fe.Opacity;
        wrapper.Visibility = fe.Visibility;
        wrapper.IsEnabled = fe.IsEnabled;
        wrapper.Tag = fe.Tag;
        wrapper.ToolTip = fe.ToolTip;
        if (fe.RenderTransform != null)
            wrapper.RenderTransform = fe.RenderTransform;
        wrapper.RenderTransformOrigin = fe.RenderTransformOrigin;

        // 转移背景和边框视觉效果到包裹层
        if (b.BackgroundColor.HasValue)
            wrapper.Background = new SolidColorBrush(ToMediaColor(b.BackgroundColor.Value));
        if (b.BorderBrush.HasValue)
            wrapper.BorderBrush = new SolidColorBrush(ToMediaColor(b.BorderBrush.Value));
        if (Math.Abs(b.BorderThickness) > 0.001)
            wrapper.BorderThickness = new Thickness(b.BorderThickness);

        // 内部元素填满包裹层、清空自身外观（圆角视觉由包裹层呈现）
        fe.Width = double.NaN;
        fe.Height = double.NaN;
        fe.HorizontalAlignment = HorizontalAlignment.Stretch;
        fe.VerticalAlignment = VerticalAlignment.Stretch;
        fe.Opacity = 1.0;
        fe.Visibility = Visibility.Visible;
        if (fe is Control ctrl)
        {
            // 控件自带背景（如按钮模板按 BackColor/渐变设置的 Background）先上移到包裹层再清空：
            // 否则圆角按钮的背景会整块消失（IHasBorder.BackgroundColor 未配时包裹层是透明的）
            if (!b.BackgroundColor.HasValue && ctrl.Background is Brush ownBackground && ownBackground != Brushes.Transparent)
                wrapper.Background = ownBackground;
            ctrl.Background = Brushes.Transparent;
            ctrl.BorderThickness = new Thickness(0);
        }

        return wrapper;
    }

    public FrameworkElement Render(Screen screen, bool designMode = false)
    {
        var canvas = new Canvas { Width = screen.Width, Height = screen.Height };
        if (screen.BackgroundColor.HasValue)
            canvas.Background = new SolidColorBrush(ToMediaColor(screen.BackgroundColor.Value));
        foreach (var widget in screen.Widgets)
        {
            // 反序列化未知 $type 时 WidgetJsonConverter 会返回 null，跳过而非让渲染崩溃
            if (widget == null) continue;
            canvas.Children.Add(Render(widget, designMode));
        }
        return canvas;
    }

    /// <summary>分层渲染（主画面背景 → 底层 → 中层 → 主控件 → 可选遮罩 → 顶层）</summary>
    /// <remarks>
    /// 每层拆分为两个元素：背景 Rectangle（IsHitTestVisible=false，纯视觉）和控件 Canvas（Background=null，穿透空区域）。
    /// 主画面必须拆开渲染：它的背景色是整张画面的"画布底"，永远最先画；底层画面再压在它之上
    /// （底层 = 主底色之上的第一内容层，可放公共底图/装饰），中层在其上、主控件之下。
    /// </remarks>
    public FrameworkElement RenderLayered(Screen? bottom, Screen? middle, Screen main, Screen? top,
        bool designMode = false)
    {
        var rootGrid = new Grid
        {
            Width = main.Width,
            Height = main.Height
        };

        // 1) 主画面背景（最下：它是画布底，底层画面允许压在它上面）
        var mainBackground = RenderBackground(main);
        if (mainBackground != null)
            rootGrid.Children.Add(mainBackground);

        // 2) 底层（主底色之上、中层之下）
        if (bottom != null)
            rootGrid.Children.Add(RenderLayer(bottom, designMode, isLockedLayer: true));

        // 3) 中层（底层之上、主控件之下）
        if (middle != null)
            rootGrid.Children.Add(RenderLayer(middle, designMode, isLockedLayer: true));

        // 4) 主画面控件
        rootGrid.Children.Add(RenderWidgets(main, designMode));

        // 5) 可选遮罩（在主控件与顶层之间）
        if (top != null && top.ShowOverlay)
        {
            var overlay = new Rectangle
            {
                Fill = new SolidColorBrush(ToMediaColor(top.OverlayColor ?? new ColorArgb(128, 0, 0, 0))),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(overlay);
        }

        // 6) 顶层（最上）
        if (top != null)
            rootGrid.Children.Add(RenderLayer(top, designMode, isLockedLayer: true));

        return rootGrid;
    }

    /// <summary>
    /// 设计模式下非主画面层（底层/中层/顶层）的不透明度——这些层在设计器里是"锁定层"，
    /// 用半透明区别于当前编辑画面。Studio 设计画布沿用同一数值，保证设计预览与离线出图一致。
    /// </summary>
    public const double DesignDimmedOpacity = 0.4;

    /// <summary>渲染单层画面：背景 Rectangle + 控件 Canvas，空区域自然穿透到下层。</summary>
    /// <param name="isLockedLayer">是否非当前编辑层（底层/中层/顶层）：设计模式下整体降透明以示"锁定"</param>
    private Grid RenderLayer(Screen screen, bool designMode, bool isLockedLayer = false)
    {
        var grid = new Grid();
        if (designMode && isLockedLayer)
            grid.Opacity = DesignDimmedOpacity;

        var background = RenderBackground(screen);
        if (background != null)
            grid.Children.Add(background);

        grid.Children.Add(RenderWidgets(screen, designMode));
        return grid;
    }

    /// <summary>背景色作为纯视觉矩形（不参与命中测试，避免阻挡下层控件）。</summary>
    private Rectangle? RenderBackground(Screen screen)
    {
        if (!screen.BackgroundColor.HasValue) return null;

        return new Rectangle
        {
            Fill = new SolidColorBrush(ToMediaColor(screen.BackgroundColor.Value)),
            IsHitTestVisible = false
        };
    }

    /// <summary>控件画布：Background=null → 空区域穿透。</summary>
    private Canvas RenderWidgets(Screen screen, bool designMode)
    {
        var canvas = new Canvas { Width = screen.Width, Height = screen.Height };
        foreach (var widget in screen.Widgets)
        {
            // 反序列化未知 $type 时 WidgetJsonConverter 会返回 null，跳过而非让渲染崩溃
            if (widget == null) continue;
            canvas.Children.Add(Render(widget, designMode));
        }
        return canvas;
    }

    /// <summary>
    /// 渲染单个控件：从 <see cref="WidgetRegistry"/> 查表取 <see cref="WidgetSchema.RenderFactory"/> 分派。
    /// 新增控件（含第三方插件）只需注册 Schema + RenderFactory，本方法无需改动。
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// 控件类型未注册到注册表，或已注册但未提供 RenderFactory 时抛出（不再静默渲染成灰块）。
    /// </exception>
    public FrameworkElement Render(Widget widget, bool designMode = false)
    {
        var schema = _registry.GetSchema(widget.GetType())
            ?? throw new InvalidOperationException(
                $"控件类型 '{widget.GetType().FullName}' 未注册到 WidgetRegistry，无法渲染。" +
                "请通过 WidgetRegistry.RegisterWidget<T>(discriminator, displayName, category, icon, renderFactory) 注册该控件" +
                "（插件可在 Prism IModule.OnInitialized 中完成注册）。");

        var factory = schema.RenderFactory
            ?? throw new InvalidOperationException(
                $"控件 '{widget.GetType().Name}'（discriminator='{schema.Discriminator}'）的 WidgetSchema 未提供 RenderFactory，无法渲染。");

        var fe = factory(this, widget, designMode);
        ApplyCommon(widget, fe);
        return EnsureBorderRadius(widget, fe);
    }

    internal FrameworkElement RenderLine(LineWidget w)
    {
        var start = w.StartPoint;
        var end = w.EndPoint;
        var line = new Line
        {
            X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y,
            Stroke = new SolidColorBrush(ToMediaColor(w.Color)),
            StrokeThickness = w.Thickness
        };
        var container = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = false };
        container.Children.Add(line);
        return container;
    }

    internal FrameworkElement RenderRect(RectangleWidget w) => new Border {
        Background = w.BackgroundColor.HasValue ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value)) : null,
        BorderBrush = w.BorderBrush.HasValue ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value)) : null,
        BorderThickness = new Thickness(w.BorderThickness) };

    internal FrameworkElement RenderEllipse(EllipseWidget w) => new Ellipse {
        Fill = w.BackgroundColor.HasValue ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value)) : null,
        Stroke = w.BorderBrush.HasValue ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value)) : null,
        StrokeThickness = w.BorderThickness };

    internal FrameworkElement RenderLabel(TextLabelWidget w) => new Border
    {
        Background = Brushes.Transparent,
        Child = new TextBlock
        {
            Text = ResolveWidgetText(w.Text, w.TextKey), Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            FontSize = w.FontSize,
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Center => TextAlignment.Center,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            },
            VerticalAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            }
        }
    };

    /// <summary>自定义数字键盘的功能键：运行时是普通 Button，形状/字体与系统小键盘一致。</summary>
    internal FrameworkElement RenderFunctionKey(FunctionKeyWidget w, bool designMode)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = ResolveWidgetText(w.Label, w.LabelKey),
            FontSize = w.FontSize,
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            Background = w.BackgroundColor.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value))
                : null,
            BorderBrush = w.BorderBrush.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value))
                : null,
            BorderThickness = new Thickness(w.BorderThickness),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsEnabled = w.IsEnabled,
            Focusable = false,
            IsTabStop = false,
        };

        return SafeDesign(button, designMode);
    }

    /// <summary>自定义数字键盘的输入显示区；运行时由键盘宿主写入 TextBlock.Text。</summary>
    internal FrameworkElement RenderKeypadDisplay(KeypadDisplayWidget w, bool designMode)
    {
        var text = new TextBlock
        {
            Tag = "KeypadDisplayText",
            Text = w.Placeholder,
            FontSize = w.FontSize,
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            FontWeight = w.FontWeight switch
            {
                WidgetFontWeight.Bold => FontWeights.Bold,
                _ => FontWeights.Normal
            },
            FontStyle = w.FontStyle switch
            {
                WidgetFontStyle.Italic => FontStyles.Italic,
                _ => FontStyles.Normal
            },
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Center => TextAlignment.Center,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Right
            },
            VerticalAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            },
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (!string.IsNullOrEmpty(w.FontFamily))
            text.FontFamily = new FontFamily(w.FontFamily);

        return SafeDesign(new Border
        {
            Background = w.BackgroundColor.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value))
                : Brushes.Transparent,
            BorderBrush = w.BorderBrush.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value))
                : null,
            BorderThickness = new Thickness(w.BorderThickness),
            CornerRadius = new CornerRadius(w.BorderRadius),
            Padding = new Thickness(6, 0, 6, 0),
            Child = text,
        }, designMode);
    }

    /// <summary>
    /// 构建 Icon 模式的渲染元素（Image 与 StateImage 共用）。
    /// <para>
    /// 字形解析交给 <see cref="FontAwesomeFonts"/>（字体加载的唯一入口，禁止在此手写 pack URI：
    /// <c>FontFamily</c> 单参构造不会按 URI 解析，会静默回退系统字体，导致图标空白/豆腐块）；
    /// 所选样式画不出该字形时自动回退到首个可用样式，保证「选了就有得看」。
    /// </para>
    /// 返回 null 表示字形无法解析（空值或名称表里找不到），由调用方按「无有效图片源」处理。
    /// </summary>
    internal static FrameworkElement? RenderIconElement(ImageWidget w, double fontScale = 0.75)
    {
        var glyph = FontAwesomeFonts.Resolve(w.IconGlyph);
        if (glyph == null) return null;

        var color = w.IconColor ?? new ColorArgb(255, 51, 51, 51);
        var text = CreateGlyphTextBlock(glyph, w.IconFont, color, Math.Min(w.Width, w.Height) * fontScale);

        // Canvas 会忽略子元素的 HorizontalAlignment/VerticalAlignment，故用一个铺满控件框的 Grid 承载，
        // 让字形在控件内水平垂直居中（此前直接用裸 TextBlock，图标会贴左上角）。
        var host = new Grid();
        host.Children.Add(text);

        // 圆角裁剪由 Border 承担（ApplyCommon 会把背景与圆角写到 Border 上）
        return new Border
        {
            CornerRadius = new CornerRadius(Math.Max(w.BorderRadius, 0)),
            ClipToBounds = true,
            Child = host
        };
    }

    /// <summary>创建一个 Font Awesome 字形 TextBlock（字体走统一入口，样式不可用时自动回退）。</summary>
    private static TextBlock CreateGlyphTextBlock(string glyph, FaFontStyle style, ColorArgb color, double fontSize)
    {
        var effective = FontAwesomeFonts.HasGlyph(style, glyph)
            ? style
            : FontAwesomeFonts.FirstStyleWith(glyph) ?? style;

        return new TextBlock
        {
            Text = glyph,
            FontFamily = FontAwesomeFonts.Get(effective),
            Foreground = new SolidColorBrush(ToMediaColor(color)),
            FontSize = Math.Max(fontSize, 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
    }

    internal FrameworkElement RenderImage(ImageWidget w)
    {
        // ── Icon 模式：FA 字体图标 ──
        if (w.SourceType == ImageSourceType.Icon)
        {
            var icon = RenderIconElement(w);
            if (icon != null) return icon;
        }

        // ── File / Embedded 模式：BitmapImage 渲染 ──
        BitmapImage? bitmap = null;

        // 优先级：ImageData 不为空 → 优先用二进制（不管 SourceType），换电脑后路径失效仍可渲染
        if (w.ImageData != null && w.ImageData.Length > 0)
        {
            bitmap = ImageCache.FromBytes(w.ImageData);
        }
        else if (!string.IsNullOrEmpty(w.Source))
        {
            // 降级：ImageData 为空时尝试从文件路径加载
            var resolvedPath = System.IO.Path.IsPathRooted(w.Source)
                ? w.Source
                : System.IO.Path.GetFullPath(w.Source);
            bitmap = ImageCache.GetOrLoad(resolvedPath);
        }

        if (bitmap != null)
        {
            // 有圆角时：用 Border + ImageBrush 渲染，Border 天然支持 CornerRadius 裁剪内容
            if (Math.Abs(w.BorderRadius) > 0.001)
            {
                return new Border
                {
                    CornerRadius = new CornerRadius(w.BorderRadius),
                    Background = new ImageBrush(bitmap)
                    {
                        Stretch = StretchMap(w.Stretch),
                        AlignmentX = AlignmentX.Center,
                        AlignmentY = AlignmentY.Center
                    }
                };
            }

            return new System.Windows.Controls.Image
            {
                Source = bitmap,
                Stretch = StretchMap(w.Stretch)
            };
        }

        // 无有效的图片源 → FA 图片图标 + 提示文字的占位框
        return CreateImagePlaceholder(w.Width, w.Height,
            IconGlyph.Image, w.ImageData != null || !string.IsNullOrEmpty(w.Source) ? "加载失败" : "未设置图片");
    }

    /// <summary>将 WidgetImageStretch 映射到 WPF Stretch</summary>
    private static Stretch StretchMap(WidgetImageStretch s) => s switch
    {
        WidgetImageStretch.None => Stretch.None,
        WidgetImageStretch.Fill => Stretch.Fill,
        WidgetImageStretch.Uniform => Stretch.Uniform,
        WidgetImageStretch.UniformToFill => Stretch.UniformToFill,
        _ => Stretch.Uniform
    };

    /// <summary>创建 FA 图标 + 提示文字的占位框</summary>
    private static FrameworkElement CreateImagePlaceholder(double width, double height, string iconGlyph, string hintText)
    {
        // 字体走统一入口（此前手写 pack URI 的单参构造会静默回退系统字体 → 图标位置空白）
        var faIcon = CreateGlyphTextBlock(iconGlyph, FaFontStyle.Solid,
            new ColorArgb(255, 128, 128, 128), Math.Min(width, height) * 0.35);

        var hint = new TextBlock
        {
            Text = hintText,
            FontSize = 10,
            Foreground = Brushes.DarkGray,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(faIcon);
        stack.Children.Add(hint);

        return new Border
        {
            Background = Brushes.LightGray,
            Child = stack
        };
    }

    internal FrameworkElement RenderLamp(LampWidget w) => new Ellipse {
        Fill = new SolidColorBrush(ToMediaColor(w.OffColor)), Stroke = Brushes.DarkGray, StrokeThickness = 1 };

    internal FrameworkElement RenderDynText(DynamicTextWidget w, bool designMode)
    {
        // 设计态占位文本：无变量/未运行时显示 Format 格式化的示例值，避免空白不可见
        var placeholder = designMode ? FormatPlaceholder(w) : null;
        return new Border
        {
            Background = w.BackgroundColor.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value))
                : Brushes.Transparent,
            BorderBrush = w.BorderBrush.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value))
                : Brushes.Transparent,
            BorderThickness = new Thickness(w.BorderThickness),
            CornerRadius = new CornerRadius(w.BorderRadius),
            Child = new TextBlock
            {
                Text = placeholder,
                Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
                TextAlignment = w.TextAlignment switch
                {
                    WidgetTextAlignment.Left => TextAlignment.Left,
                    WidgetTextAlignment.Center => TextAlignment.Center,
                    WidgetTextAlignment.Right => TextAlignment.Right,
                    WidgetTextAlignment.Justify => TextAlignment.Justify,
                    _ => TextAlignment.Left
                },
                VerticalAlignment = w.VerticalAlignment switch
                {
                    WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                    WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                    WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                    WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                    _ => VerticalAlignment.Center
                }
            }
        };
    }

    /// <summary>根据 Format 生成设计态占位示例文本（如 F1 → "123.4"）</summary>
    private static string FormatPlaceholder(DynamicTextWidget w)
    {
        const double sample = 123.4;
        if (string.IsNullOrEmpty(w.Format)) return sample.ToString();
        try
        {
            return string.Format($"{{0:{w.Format}}}", sample);
        }
        catch
        {
            return sample.ToString();
        }
    }

    /// <summary>
    /// 按钮：自定义模板（Border 承载背景）+ 触发器实现悬停/按压/禁用三态色——
    /// WPF 默认 Button 模板的 Chrome 会无视 Background 自画悬停按压外观，必须换模板才能让
    /// PressColor/HoverColor/DisabledColor 生效。启用渐变时基础背景为背景色→渐变终止色的垂直渐变。
    /// </summary>
    internal FrameworkElement RenderBtn(ButtonWidget w, bool designMode)
    {
        // 旧工程可能把颜色配在 IHasBorder.BackgroundColor 上（ApplyCommonStyle 也会按它覆盖背景），
        // 故它优先；属性面板此后只暴露 BackColor 一套（BackgroundColor 已标记 Browsable(false)）
        var baseColor = w.BackgroundColor ?? w.BackColor;
        Brush baseBrush = w.UseGradient
            ? new LinearGradientBrush(ToMediaColor(baseColor), ToMediaColor(w.GradientEndColor), 90)
            : new SolidColorBrush(ToMediaColor(baseColor));

        var borderFactory = new FrameworkElementFactory(typeof(Border), "BtnBg");
        // FrameworkElementFactory.SetBinding 只收 BindingBase，模板绑定用 TemplatedParent 相对源表达
        borderFactory.SetBinding(Border.BackgroundProperty,
            new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderBrushProperty,
            new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderThicknessProperty,
            new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(w.BorderRadius));

        // 按钮文字居中：ContentPresenter 不显式对齐时按 Control 默认语义贴左上角（WPF 的
        // HorizontalContentAlignment/VerticalContentAlignment 默认 Left/Top），表现为文字缩在角上。
        // 模板里直接写死居中，设计态与运行态走同一模板，所见即所得；4/2 内边距避免文字压到边框和圆角。
        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 4, 2));
        borderFactory.AppendChild(contentFactory);

        var template = new ControlTemplate(typeof(System.Windows.Controls.Button)) { VisualTree = borderFactory };

        // 触发器顺序即优先级：悬停 → 按压 → 禁用，后者覆盖前者
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ToMediaColor(w.HoverColor)), "BtnBg"));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ToMediaColor(w.PressColor)), "BtnBg"));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ToMediaColor(w.DisabledColor)), "BtnBg"));
        template.Triggers.Add(disabled);

        return SafeDesign(new System.Windows.Controls.Button
        {
            Content = ResolveWidgetText(w.Text, w.TextKey),
            Background = baseBrush,
            BorderBrush = w.BorderBrush.HasValue ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value)) : null,
            BorderThickness = new Thickness(w.BorderThickness),
            Template = template,
            // 内容对齐显式居中：Content 换成 FrameworkElement（如运行端塞 TextBlock）时也保持居中
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false,
            IsTabStop = false,
        }, designMode);
    }

    /// <summary>
    /// 开关控件：轨道 + 胶囊圆钮 + 状态文字（对标威纶通滑动开关）。
    /// 设计态渲染关闭态；运行时由 ScreenRefresh 按绑定值调 <see cref="ApplyToggleState"/> 刷新——
    /// 设计/运行共用同一套状态函数，保证所见即所得。
    /// 点击接线复用 KnifeSwitch 的做法：视觉外面包一层无样式 Button，运行时按 actual is Button 挂 Click。
    /// </summary>
    internal FrameworkElement RenderToggle(ToggleSwitchWidget w, bool designMode)
    {
        var height = Math.Max(w.Height, 20);
        var inset = 2d;

        // 两列布局：圆钮占一列，状态文字占另一列；状态切换时对调所在列
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var track = new Border
        {
            CornerRadius = new CornerRadius(height / 2),
            Tag = "ToggleTrack",
        };
        Grid.SetColumnSpan(track, 2);
        grid.Children.Add(track);

        var text = new TextBlock
        {
            Tag = "ToggleText",
            FontSize = Math.Max(9, height * 0.32),
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var thumb = new Border
        {
            // 圆钮直径以高度为准，窄控件（宽度小于两倍高度）时钳到半宽以内，避免溢出所在列
            Width = Math.Min(height - inset * 2, Math.Max(w.Width / 2 - inset * 2, 10)),
            Height = height - inset * 2,
            CornerRadius = new CornerRadius((height - inset * 2) / 2),
            Background = new SolidColorBrush(ToMediaColor(w.ThumbColor)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0),
            Tag = "ToggleThumb",
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 4, ShadowDepth = 1, Opacity = 0.35, Direction = 315
            },
        };
        Grid.SetColumn(thumb, 0);
        grid.Children.Add(thumb);

        ApplyToggleState(grid, w, isOn: false, T);

        var button = new System.Windows.Controls.Button
        {
            Content = grid,
            Focusable = false,
            IsTabStop = false,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        // 压掉主题隐式 Button 样式，否则开关四周露出主题底色/聚焦框（与 RenderKnifeSwitch 同款模板）
        button.Style = new Style(typeof(System.Windows.Controls.Button))
        {
            Setters =
            {
                new Setter(Control.BackgroundProperty, Brushes.Transparent),
                new Setter(Control.BorderThicknessProperty, new Thickness(0)),
                new Setter(Control.PaddingProperty, new Thickness(0)),
                new Setter(
                    Control.TemplateProperty,
                    new ControlTemplate(typeof(System.Windows.Controls.Button))
                    {
                        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
                    })
            }
        };

        return SafeDesign(button, designMode);
    }

    /// <summary>
    /// 开关状态应用（设计/运行共用）：轨道色、圆钮所在侧、状态文字与配色。
    /// 文字色按当前轨道色的感知亮度自动取黑/白，保证 OnColor 配浅色时文字仍可读。
    /// </summary>
    /// <param name="translate">
    /// 可选文本翻译（@lang:key 解析）。渲染期传 <see cref="T"/>；运行端刷新路径拿不到
    /// 解析器实例，传 null 按原文显示（与旧版 OnText 行为一致）。
    /// </param>
    public static void ApplyToggleState(System.Windows.FrameworkElement root, ToggleSwitchWidget w, bool isOn,
        Func<string, string>? translate = null)
    {
        var trackColor = isOn ? w.OnColor : w.OffColor;

        if (FindTaggedChild<System.Windows.Controls.Border>(root, "ToggleTrack") is { } track)
            track.Background = new SolidColorBrush(ToMediaColor(trackColor));

        if (FindTaggedChild<System.Windows.FrameworkElement>(root, "ToggleThumb") is { } thumb)
            System.Windows.Controls.Grid.SetColumn(thumb, isOn ? 1 : 0);

        if (FindTaggedChild<System.Windows.Controls.TextBlock>(root, "ToggleText") is { } text)
        {
            Grid.SetColumn(text, isOn ? 0 : 1);
            text.Text = ResolveToggleText(isOn ? w.OnText : w.OffText,
                isOn ? w.OnTextKey : w.OffTextKey, translate);
            var luminance = 0.2126 * trackColor.R + 0.7152 * trackColor.G + 0.0722 * trackColor.B;
            text.Foreground = luminance > 140 ? Brushes.DimGray : Brushes.White;
        }
    }

    /// <summary>
    /// 开关状态文本：显式 Key 优先，Key 缺失回退字面量；没有解析器时只用字面量（旧刷新路径）。
    /// </summary>
    private static string ResolveToggleText(string? literal, string? key, Func<string, string>? translate)
    {
        if (string.IsNullOrWhiteSpace(key))
            return translate != null ? translate(literal ?? "") : literal ?? "";

        if (translate == null) return literal ?? key;

        var resolved = translate(key);
        return string.Equals(resolved, key, StringComparison.Ordinal) && !string.IsNullOrEmpty(literal)
            ? literal
            : resolved;
    }

    /// <summary>
    /// 音频播放：卡片式按钮（🔊 图标 + 文件名 + 循环徽标）。
    /// 设计态为静态卡片（SafeDesign 禁点击）；运行端点击播放、再点停止（接线见 Runtime 的
    /// RegisterWidgetEvents），播放/循环/音量状态由运行端管理，控件模型只存配置。
    /// 图标在播放中被运行端换成 ⏹（按 Tag "SoundIcon" 查找），提示可再次点击停止。
    /// </summary>
    internal FrameworkElement RenderSoundPlayer(SoundPlayerWidget w, bool designMode)
    {
        var label = string.IsNullOrEmpty(w.File)
            ? T("@lang:sound_player")
            : System.IO.Path.GetFileName(w.File);

        var icon = new TextBlock
        {
            Text = "🔊",
            FontSize = Math.Max(14, w.Height * 0.42),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            Tag = "SoundIcon",
        };
        Grid.SetColumn(icon, 0);

        var text = new TextBlock
        {
            Text = label,
            FontSize = Math.Max(11, w.Height * 0.3),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Tag = "SoundLabel",
        };
        Grid.SetColumn(text, 1);

        var card = new Grid();
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.Children.Add(icon);
        card.Children.Add(text);

        if (w.Loop)
        {
            var loopBadge = new TextBlock
            {
                Text = "循环",
                FontSize = Math.Max(9, w.Height * 0.22),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 21, 101, 192)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Tag = "SoundLoopBadge",
            };
            Grid.SetColumn(loopBadge, 2);
            card.Children.Add(loopBadge);
        }

        var cardBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 232, 241, 251)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 144, 202, 249)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = card,
        };

        var button = new System.Windows.Controls.Button
        {
            Content = cardBorder,
            Focusable = false,
            IsTabStop = false,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        // 压掉主题隐式 Button 样式（与 RenderKnifeSwitch/RenderToggle 同款模板），卡片外观即控件外观
        button.Style = new Style(typeof(System.Windows.Controls.Button))
        {
            Setters =
            {
                new Setter(Control.BackgroundProperty, Brushes.Transparent),
                new Setter(Control.BorderThicknessProperty, new Thickness(0)),
                new Setter(Control.PaddingProperty, new Thickness(0)),
                new Setter(
                    Control.TemplateProperty,
                    new ControlTemplate(typeof(System.Windows.Controls.Button))
                    {
                        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
                    })
            }
        };

        return SafeDesign(button, designMode);
    }

    internal FrameworkElement RenderTxtIn(TextInputWidget w, bool designMode) => SafeDesign(
        new TextBox {
        Text = w.DefaultText,
        MaxLength = Math.Max(0, w.MaxLength),  // 0=不限制；属性面板约定 Min=1
        TextAlignment = w.TextAlignment switch
        {
            WidgetTextAlignment.Left => TextAlignment.Left,
            WidgetTextAlignment.Center => TextAlignment.Center,
            WidgetTextAlignment.Right => TextAlignment.Right,
            WidgetTextAlignment.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left
        },
        VerticalContentAlignment = w.VerticalAlignment switch
        {
            WidgetVerticalAlignment.Top => VerticalAlignment.Top,
            WidgetVerticalAlignment.Center => VerticalAlignment.Center,
            WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
            WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
            _ => VerticalAlignment.Center
        } }, designMode);

    /// <summary>
    /// 渲染数值控件：AllowInput=true 渲染为可点击按钮（点击弹数字键盘），否则渲染为只读 Border+TextBlock。
    /// 设计态与运行时显示格式统一走 FormatNumericText，保证小数位/单位一致。
    /// </summary>
    internal FrameworkElement RenderNumeric(NumericWidget w, bool designMode) => SafeDesign(
        w.AllowInput
            ? new System.Windows.Controls.Button
            {
                Content = new TextBlock
                {
                    Text = designMode ? FormatNumericText(w, w.DefaultValue) : null,
                    Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
                    TextAlignment = w.TextAlignment switch
                    {
                        WidgetTextAlignment.Left => TextAlignment.Left,
                        WidgetTextAlignment.Center => TextAlignment.Center,
                        WidgetTextAlignment.Right => TextAlignment.Right,
                        WidgetTextAlignment.Justify => TextAlignment.Justify,
                        _ => TextAlignment.Center
                    },
                    VerticalAlignment = w.VerticalAlignment switch
                    {
                        WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                        WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                        WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                        WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                        _ => VerticalAlignment.Center
                    },
                    FontSize = 16
                }
            }
            : new Border
            {
                // 不再硬编码 Background，交由 ApplyCommonStyle 依据 IHasBorder.BackgroundColor 统一应用
                Child = new TextBlock
                {
                    Text = designMode ? FormatNumericText(w, w.DefaultValue) : null,
                    Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
                    TextAlignment = w.TextAlignment switch
                    {
                        WidgetTextAlignment.Left => TextAlignment.Left,
                        WidgetTextAlignment.Center => TextAlignment.Center,
                        WidgetTextAlignment.Right => TextAlignment.Right,
                        WidgetTextAlignment.Justify => TextAlignment.Justify,
                        _ => TextAlignment.Left
                    },
                    VerticalAlignment = w.VerticalAlignment switch
                    {
                        WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                        WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                        WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                        WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                        _ => VerticalAlignment.Center
                    },
                    FontSize = 16
                }
            }, designMode);

    /// <summary>统一数值格式化：先 ToString($"F{decimals}") 再拼单位，避免 ":F" 内插字面量。
    /// separator 为单位与数值间的连接串（温度计用空串保持 "30℃" 风格；数值控件用空格）。</summary>
    public static string FormatNumericText(double value, int decimals, string? unit, string separator = " ")
    {
        var val = value.ToString($"F{decimals}");
        return string.IsNullOrEmpty(unit) ? val : $"{val}{separator}{unit}";
    }

    /// <summary>
    /// 解析"绑定的 Tag 数据类型"对应的实际小数位：
    /// 整数族（Byte/Int16/UInt16/Int32/UInt32/Int64/UInt64）强制 0 位；
    /// 浮点族（Float/Double）及 Bool/String 等使用配置的小数位。
    /// 运行时温度计据此让 int 型 Tag 不显示小数、float/double 型按 DecimalPlaces 显示。
    /// </summary>
    public static int ResolveDecimals(DataType dataType, int configuredDecimals)
        => dataType is DataType.Byte or DataType.Int16 or DataType.UInt16
            or DataType.Int32 or DataType.UInt32 or DataType.Int64 or DataType.UInt64
            ? 0
            : configuredDecimals;

    private string FormatNumericText(NumericWidget w, double value)
        => FormatNumericText(value, w.Decimals, ResolveWidgetText(w.Unit, w.UnitKey), " ");

    /// <summary>
    /// 解析温度计液柱颜色：正常用 MercuryColor；当 val 越过高/低报警阈值时改用对应报警色。
    /// 渲染（RenderThermometer）与运行时刷新（UpdateThermometerValue）共用，保证设计/运行态一致。
    /// 返回 (mercury 主色, light 浅色) 用于构造竖向渐变。
    /// </summary>
    public static void ResolveThermometerMercury(ThermometerWidget w, double val, out Color mercury, out Color light)
    {
        mercury = ToMediaColor(w.MercuryColor);
        if (w.AlarmHigh.HasValue && val >= w.AlarmHigh.Value)
            mercury = ToMediaColor(w.AlarmHighColor);
        else if (w.AlarmLow.HasValue && val <= w.AlarmLow.Value)
            mercury = ToMediaColor(w.AlarmLowColor);

        light = Color.FromArgb(mercury.A,
            (byte)(mercury.R + (255 - mercury.R) * 0.5),
            (byte)(mercury.G + (255 - mercury.G) * 0.5),
            (byte)(mercury.B + (255 - mercury.B) * 0.5));
    }

    /// <summary>
    /// 柱状图——Bars 非空时走图表模式（坐标轴 + 网格 + 多柱 + 柱顶数值 + 可选辅助线）；
    /// 否则为单柱模式：轨道 + 填充条（横排从左向右、竖排从下往上）。
    /// </summary>
    internal FrameworkElement RenderBar(BarGraphWidget w)
        => w.Bars.Count > 0 ? RenderBarChart(w) : RenderSingleBar(w);

    private FrameworkElement RenderSingleBar(BarGraphWidget w)
    {
        var radius = Math.Max(0, w.BorderRadius);
        var trackBrush = new SolidColorBrush(ToMediaColor(w.TrackColor));
        var fillBrush = new SolidColorBrush(ToMediaColor(w.FillColor));
        var ratio = BarGraphWidget.FillRatio(w, w.Value);

        var grid = new Grid();
        grid.Children.Add(new Border
        {
            Background = trackBrush,
            CornerRadius = new CornerRadius(radius),
            Tag = "BarTrack"
        });

        var fill = new Border
        {
            Background = fillBrush,
            CornerRadius = new CornerRadius(radius),
            HorizontalAlignment = w.Vertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            VerticalAlignment = w.Vertical ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
            Tag = "BarFill"
        };
        if (w.Vertical) fill.Height = Math.Max(0, w.Height * ratio);
        else fill.Width = Math.Max(0, w.Width * ratio);
        grid.Children.Add(fill);

        return grid;
    }

    /// <summary>图表模式：左侧 Y 刻度 + 横向网格 + 等宽柱 + 柱顶数值 + 柱下标签 + 可选辅助线。</summary>
    private FrameworkElement RenderBarChart(BarGraphWidget w)
    {
        var canvas = new Canvas { Width = Math.Max(w.Width, 60), Height = Math.Max(w.Height, 60) };
        var textBrush = new SolidColorBrush(ToMediaColor(w.TextColor));
        var axisBrush = new SolidColorBrush(ToMediaColor(w.AxisColor));
        var gridBrush = new SolidColorBrush(ToMediaColor(w.GridColor));
        var fillBrush = new SolidColorBrush(ToMediaColor(w.FillColor));

        var values = w.Bars.Select(b => b.Value).ToArray();
        var g = BarChartGeometry.Compute(w, values);

        // Y 刻度 + 横向网格
        const int GridCount = 4;
        for (int i = 0; i <= GridCount; i++)
        {
            var v = g.Lo + (g.Hi - g.Lo) * i / GridCount;
            var y = g.Y(v);
            if (w.ShowGrid)
            {
                canvas.Children.Add(new Line
                {
                    X1 = g.Left,
                    Y1 = y,
                    X2 = g.Left + g.PlotW,
                    Y2 = y,
                    Stroke = gridBrush,
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 4, 4 },
                    Tag = $"BarGrid{i}"
                });
            }
            var tick = new TextBlock
            {
                Text = v.ToString($"F{w.Decimals}"),
                FontSize = g.FontSize,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Right,
                Width = g.Left - 4,
                Tag = $"BarTick{i}"
            };
            Canvas.SetLeft(tick, 0);
            Canvas.SetTop(tick, y - g.FontSize * 0.72);
            canvas.Children.Add(tick);
        }

        // 坐标轴
        canvas.Children.Add(new Line { X1 = g.Left, Y1 = g.Top, X2 = g.Left, Y2 = g.Top + g.PlotH, Stroke = axisBrush, StrokeThickness = 1.2 });
        canvas.Children.Add(new Line { X1 = g.Left, Y1 = g.Top + g.PlotH, X2 = g.Left + g.PlotW, Y2 = g.Top + g.PlotH, Stroke = axisBrush, StrokeThickness = 1.2 });

        // 柱子 + 柱顶数值 + 柱下标签
        var slot = g.PlotW / w.Bars.Count;
        var barW = Math.Max(3, slot * Math.Clamp(w.BarWidthRatio, 0.2, 1.0));
        for (int i = 0; i < w.Bars.Count; i++)
        {
            var item = w.Bars[i];
            var cx = g.X((i + 0.5) / w.Bars.Count);
            var barH = Math.Max(0, g.PlotH * Math.Clamp((item.Value - g.Lo) / (g.Hi - g.Lo), 0, 1));

            var bar = new Border
            {
                Width = barW,
                Height = barH,
                Background = item.Color.HasValue ? new SolidColorBrush(ToMediaColor(item.Color.Value)) : fillBrush,
                CornerRadius = new CornerRadius(2),
                Tag = $"Bar{i}"
            };
            Canvas.SetLeft(bar, cx - barW / 2);
            Canvas.SetTop(bar, g.Top + g.PlotH - barH);
            canvas.Children.Add(bar);

            if (w.ShowValue)
            {
                var value = new TextBlock
                {
                    Text = item.Value.ToString($"F{w.Decimals}"),
                    FontSize = g.FontSize,
                    Foreground = textBrush,
                    TextAlignment = TextAlignment.Center,
                    Width = slot,
                    Tag = $"BarValue{i}"
                };
                Canvas.SetLeft(value, cx - slot / 2);
                Canvas.SetTop(value, g.Top + g.PlotH - barH - g.FontSize * 1.45);
                canvas.Children.Add(value);
            }

            var label = new TextBlock
            {
                Text = item.Label,
                FontSize = g.FontSize,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Center,
                Width = slot,
                Tag = $"BarLabel{i}"
            };
            Canvas.SetLeft(label, cx - slot / 2);
            Canvas.SetTop(label, g.Top + g.PlotH + g.FontSize * 0.3);
            canvas.Children.Add(label);
        }

        // 辅助线（如 1000 阈值）
        if (w.MarkValue.HasValue)
        {
            var y = g.Y(w.MarkValue.Value);
            if (y >= g.Top - 1 && y <= g.Top + g.PlotH + 1)
            {
                canvas.Children.Add(new Line
                {
                    X1 = g.Left,
                    Y1 = y,
                    X2 = g.Left + g.PlotW,
                    Y2 = y,
                    Stroke = new SolidColorBrush(ToMediaColor(w.MarkColor)),
                    StrokeThickness = 1.4,
                    StrokeDashArray = new DoubleCollection { 6, 4 },
                    Tag = "BarMark"
                });
            }
        }

        return canvas;
    }

    /// <summary>
    /// 解析仪表当前值的报警显示色：常态返回 null（调用方沿用各自配置的 ValueColor / NeedleColor）；
    /// 越过 AlarmHigh / AlarmLow 时返回对应报警色。
    /// 渲染（RenderGauge）与运行时刷新（UpdateGaugeValue）共用，保证设计/运行态一致。
    /// 注意：Warning 区段不参与本裁决——它只影响刻度带弧线颜色，与"当前值是否报警"是两个独立机制。
    /// </summary>
    public static Color? ResolveGaugeValueColor(GaugeWidget w, double val)
    {
        if (w.AlarmHigh.HasValue && val >= w.AlarmHigh.Value)
            return ToMediaColor(w.AlarmHighColor);
        if (w.AlarmLow.HasValue && val <= w.AlarmLow.Value)
            return ToMediaColor(w.AlarmLowColor);
        return null;
    }

    /// <summary>
    /// 仪表盘——半圆/3-4圆刻度带 + 主次刻度与数字 + 指针 + 中央数值/单位/标题。
    /// 角度系统：12 点钟为 0°、顺时针为正，Half 从 -90° 扫 180°，ThreeQuarter 从 -135° 扫 270°。
    /// 几何与配色分别由 GaugeGeometry.Compute / ResolveGaugeValueColor 提供，与运行时刷新共用。
    /// </summary>
    internal FrameworkElement RenderGauge(GaugeWidget w)
    {
        var g = GaugeGeometry.Compute(w.Width, w.Height, w.ArcAngle);
        var cx = g.Cx;
        var cy = g.Cy;
        var range = Math.Max(w.Max - w.Min, double.Epsilon);

        var canvas = new Canvas
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ClipToBounds = true   // 防止刻度数字与标题溢出控件压住相邻控件（对齐温度计 P2-8）
        };

        var scaleBrush = new SolidColorBrush(ToMediaColor(w.ScaleColor));

        // 极角 → 弧线。large=true 处理扫过角 > 180° 的情形（3/4 圆的报警区段可能跨越大弧）
        void AddArc(double radius, double fromDeg, double toDeg, Brush stroke, double thickness)
        {
            if (Math.Abs(toDeg - fromDeg) < 0.01) return;
            var p1 = GaugeGeometry.Polar(cx, cy, radius, fromDeg);
            var p2 = GaugeGeometry.Polar(cx, cy, radius, toDeg);
            var fig = new PathFigure { StartPoint = p1 };
            fig.Segments.Add(new ArcSegment(p2, new Size(radius, radius), 0,
                Math.Abs(toDeg - fromDeg) > 180, SweepDirection.Clockwise, true));
            canvas.Children.Add(new Path
            {
                Stroke = stroke,
                StrokeThickness = thickness,
                Data = new PathGeometry { Figures = { fig } },
                IsHitTestVisible = false
            });
        }

        // 把一段数值区间画到刻度带上。区间自动 clamp 到 [Min,Max]、Start>End 自动交换、退化为空则跳过，
        // 用于防御用户填入越界或倒置的阈值。
        void AddRangeArc(double? from, double? to, Color color)
        {
            if (!from.HasValue || !to.HasValue) return;
            var a = Math.Clamp(Math.Min(from.Value, to.Value), w.Min, w.Max);
            var b = Math.Clamp(Math.Max(from.Value, to.Value), w.Min, w.Max);
            if (b - a <= double.Epsilon) return;
            var d1 = g.StartDeg + (a - w.Min) / range * g.SweepDeg;
            var d2 = g.StartDeg + (b - w.Min) / range * g.SweepDeg;
            AddArc(g.R, d1, d2, new SolidColorBrush(color), g.ArcThickness);
        }

        // ── 1. 背景刻度带（整条淡灰弧）──
        AddArc(g.R, g.StartDeg, g.StartDeg + g.SweepDeg, Brushes.LightGray, g.ArcThickness);

        // ── 2. 报警区段（后画覆盖先画：低报警段 → Warning 段 → 高报警段）──
        //    Alarm 阈值在刻度带上画出首尾危险区（工业仪表惯例，还原图示 160~240 红段）；
        //    Warning 段是额外可配的任意区间（如经济区间），与 Alarm 相互独立、可叠加。
        AddRangeArc(w.Min, w.AlarmLow, ToMediaColor(w.AlarmLowColor));
        AddRangeArc(w.WarningStart, w.WarningEnd, ToMediaColor(w.WarningColor));
        AddRangeArc(w.AlarmHigh, w.Max, ToMediaColor(w.AlarmHighColor));

        // ── 3. 值弧（可选）：从最小值到当前值的进度弧，画在刻度带内侧 ──
        if (w.ShowProgressArc)
        {
            var level = GaugeGeometry.LevelFor(w.Value, w.Min, w.Max);
            AddArc(g.R - g.ArcThickness - 2, g.StartDeg, g.StartDeg + level * g.SweepDeg,
                new SolidColorBrush(ToMediaColor(w.ProgressColor)), Math.Max(g.ArcThickness * 0.6, 2));
        }

        // ── 4. 主/次刻度与刻度数字（步长自动推算，与温度计同一套 ComputeMajorTick 口径）──
        var majorStep = ComputeMajorTick(w.Min, w.Max);
        var minorStep = majorStep / 5;
        var tickMin = Math.Ceiling(w.Min / minorStep) * minorStep;
        // 刻度小数位：主间隔 <1 时按量级推导，避免 F0 把 0.2/0.05 等刻度取整丢失
        var tickDecimals = majorStep >= 1 ? 0 : (int)Math.Ceiling(-Math.Log10(majorStep));
        var numeralFontSize = w.ScaleFontSize > 0 ? w.ScaleFontSize : g.NumeralFontSize;

        // 刻度值集合：常规按 minorStep 递进，但**量程首尾 Min/Max 强制补入**。
        // majorStep/minorStep 未必整除到 Max（实测 Max=240 → majorStep=50，主刻度只到 200；
        // Max=150 → majorStep=20，只到 140），用户设了最大值却在表盘上看不到量程上限。
        // 仪表惯例：量程首尾必须有刻度与数字标注。
        var ticks = new List<double>();
        for (double v = tickMin; v <= w.Max + minorStep * 0.001; v += minorStep)
        {
            if (v < w.Min - minorStep * 0.001) continue;
            ticks.Add(v);
        }
        if (ticks.Count == 0 || Math.Abs(ticks[0] - w.Min) > minorStep * 0.001)
            ticks.Insert(0, w.Min);
        if (Math.Abs(ticks[^1] - w.Max) > minorStep * 0.001)
            ticks.Add(w.Max);

        foreach (var v in ticks)
        {
            var deg = g.StartDeg + (v - w.Min) / range * g.SweepDeg;
            // 主刻度用 IEEERemainder 统一判定（0 恒为 majorStep 整数倍，无需零值特例分支）
            var isMajor = Math.Abs(Math.IEEERemainder(v, majorStep)) < minorStep * 0.01;
            // 量程首尾强制升为主刻度，保证 Min/Max 一定有数字标注
            if (Math.Abs(v - w.Min) < minorStep * 0.001 || Math.Abs(v - w.Max) < minorStep * 0.001)
                isMajor = true;
            var innerR = isMajor ? g.TickMajorInnerR : g.TickMinorInnerR;

            var p1 = GaugeGeometry.Polar(cx, cy, innerR, deg);
            var p2 = GaugeGeometry.Polar(cx, cy, g.TickOuterR, deg);
            canvas.Children.Add(new Line
            {
                X1 = p1.X, Y1 = p1.Y, X2 = p2.X, Y2 = p2.Y,
                Stroke = scaleBrush,
                StrokeThickness = isMajor ? Math.Max(g.R * 0.018, 1.2) : Math.Max(g.R * 0.009, 0.6),
                IsHitTestVisible = false
            });

            if (isMajor)
            {
                var np = GaugeGeometry.Polar(cx, cy, g.NumeralR, deg);
                var tb = new TextBlock
                {
                    Text = v.ToString($"F{tickDecimals}"),
                    Foreground = scaleBrush,
                    FontSize = numeralFontSize,
                    IsHitTestVisible = false
                };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tb, np.X - tb.DesiredSize.Width / 2);
                Canvas.SetTop(tb, np.Y - tb.DesiredSize.Height / 2);
                canvas.Children.Add(tb);
            }
        }

        // ── 5. 报警裁决：常态沿用各自配置色，越限时指针与中央数值同步变报警色 ──
        var alarm = ResolveGaugeValueColor(w, w.Value);
        var valueBrush = new SolidColorBrush(alarm ?? ToMediaColor(w.ValueColor));
        var needleBrush = new SolidColorBrush(alarm ?? ToMediaColor(w.NeedleColor));

        // ── 6. 指针（旋转中心精确落在圆心）──
        //    【实证结论，由 Gauge_Render_NeedleRootVisualPosition 测试验证】
        //    Polygon 的 Points 坐标是字面量：几何点 (px,py) 渲染在 Canvas (SetLeft+px, SetTop+py)。
        //    几何 (0,0) = SetLeft/Top 位置本身，与 bbox 无关（负坐标直接往左上方画）。
        //    因此：SetLeft(cx) + SetTop(cy) → 根部 (0,0) 落在圆心；
        //          RotateTransform(angle, 0, 0) → 旋转中心也是局部 (0,0) = 圆心。
        var len = g.NeedleLen;
        var tail = len * 0.18;                       // 尾部配重，视觉上更像真实仪表指针
        var halfW = Math.Max(g.R * 0.03, 1.5);
        var needle = new Polygon
        {
            Points = new PointCollection
            {
                new Point(-halfW, 0), new Point(0, -len),
                new Point(halfW, 0), new Point(0, tail)
            },
            Fill = needleBrush,
            Tag = "GaugeNeedle",
            IsHitTestVisible = false,
            RenderTransform = new RotateTransform(g.AngleFor(w.Value, w.Min, w.Max), 0, 0)
        };
        Canvas.SetLeft(needle, cx);
        Canvas.SetTop(needle, cy);
        Panel.SetZIndex(needle, 5);
        canvas.Children.Add(needle);

        // ── 7. 中心圆帽 ──
        var capR = Math.Max(g.R * 0.07, 3);
        var cap = new Ellipse
        {
            Width = capR * 2,
            Height = capR * 2,
            Fill = needleBrush,
            Stroke = scaleBrush,
            StrokeThickness = Math.Max(g.R * 0.012, 0.8),
            Tag = "GaugeCenterCap",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(cap, cx - capR);
        Canvas.SetTop(cap, cy - capR);
        Panel.SetZIndex(cap, 6);
        canvas.Children.Add(cap);

        // ── 8. 中央文字块：数值 → 单位 → 标题 ──
        //    StackPanel 高度撑满「圆心下方 → 控件底边」(半圆)或「圆内下部」(3/4圆)，
        //    内部 VerticalAlignment=Center 让无论 1 行/3 行内容都垂直居中，
        //    杜绝之前「只有 Value 时文字锚顶部、下面一大块空白」的问题。
        var textPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = g.TextWidth,
            Height = Math.Min(w.Height - g.TextTop, g.R * 0.7),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(textPanel, cx - g.TextWidth / 2);
        Canvas.SetTop(textPanel, g.TextTop);
        Panel.SetZIndex(textPanel, 10);

        if (w.ShowValue)
        {
            textPanel.Children.Add(new TextBlock
            {
                Tag = "GaugeValue",
                Text = FormatNumericText(w.Value, w.DecimalPlaces, null),
                FontSize = w.ValueFontSize > 0 ? w.ValueFontSize : g.ValueFontSize,
                FontWeight = FontWeights.Bold,
                Foreground = valueBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
        }

        var unit = ResolveWidgetText(w.Unit, w.UnitKey);
        if (!string.IsNullOrEmpty(unit))
        {
            textPanel.Children.Add(new TextBlock
            {
                Tag = "GaugeUnit",
                Text = unit,
                FontSize = g.UnitFontSize,
                Foreground = new SolidColorBrush(ToMediaColor(w.TitleColor)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
        }

        var title = ResolveWidgetText(w.CenterTitle, w.CenterTitleKey);
        if (!string.IsNullOrEmpty(title))
        {
            textPanel.Children.Add(new TextBlock
            {
                Tag = "GaugeTitle",
                Text = title,
                FontSize = w.TitleFontSize > 0 ? w.TitleFontSize : g.TitleFontSize,
                Foreground = new SolidColorBrush(ToMediaColor(w.TitleColor)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
        }

        if (textPanel.Children.Count > 0)
            canvas.Children.Add(textPanel);

        return canvas;
    }

    internal FrameworkElement RenderClock(ClockWidget w)
    {
        var tb = new TextBlock
        {
            Text = ClockWidget.GetDisplayText(w),
            Foreground = new SolidColorBrush(ToMediaColor(w.ForegroundColor)),
            FontSize = w.FontSize > 0 ? w.FontSize : 18,
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Center => TextAlignment.Center,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Center
            },
            VerticalAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            }
        };

        // 自定义字体（如 LCD 数码管字体）
        if (!string.IsNullOrEmpty(w.FontFamily))
            tb.FontFamily = new System.Windows.Media.FontFamily(w.FontFamily);

        return new Border { Background = Brushes.Transparent, Child = tb };
    }

    internal FrameworkElement RenderAnalogClock(AnalogClockWidget w)
    {
        var canvas = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = false };

        var cx = w.Width / 2;
        var cy = w.Height / 2;
        // 以较小边为基准的表盘半径，留出 2px 边距
        var radius = Math.Min(w.Width, w.Height) / 2 - 2;
        if (radius <= 0) radius = 1;

        // ─── 表盘底盘（圆）───
        var face = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Fill = new SolidColorBrush(ToMediaColor(w.FaceColor)),
            Stroke = new SolidColorBrush(ToMediaColor(w.TickColor)),
            StrokeThickness = Math.Max(1, radius * 0.04)
        };
        Canvas.SetLeft(face, cx - radius);
        Canvas.SetTop(face, cy - radius);
        canvas.Children.Add(face);

        // ─── 刻度（60 个，整点加粗加长）───
        for (var i = 0; i < 60; i++)
        {
            var angle = i * 6 * Math.PI / 180;
            var isHour = i % 5 == 0;
            var outer = radius - 1;
            var inner = isHour ? radius * 0.82 : radius * 0.90;
            var tickW = isHour ? Math.Max(2, radius * 0.025) : Math.Max(1, radius * 0.01);

            var x1 = cx + inner * Math.Sin(angle);
            var y1 = cy - inner * Math.Cos(angle);
            var x2 = cx + outer * Math.Sin(angle);
            var y2 = cy - outer * Math.Cos(angle);

            canvas.Children.Add(new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = new SolidColorBrush(ToMediaColor(w.TickColor)),
                StrokeThickness = tickW,
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        // ─── 数字 1~12 ───
        if (w.ShowNumerals)
        {
            var numeralR = radius * 0.70;
            var fontSize = Math.Max(8, radius * 0.16);
            for (var n = 1; n <= 12; n++)
            {
                var angle = n * 30 * Math.PI / 180;
                var nx = cx + numeralR * Math.Sin(angle);
                var ny = cy - numeralR * Math.Cos(angle);
                var tb = new TextBlock
                {
                    Text = n.ToString(),
                    Foreground = new SolidColorBrush(ToMediaColor(w.NumeralColor)),
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tb, nx - tb.DesiredSize.Width / 2);
                Canvas.SetTop(tb, ny - tb.DesiredSize.Height / 2);
                canvas.Children.Add(tb);
            }
        }

        // ─── 指针生成辅助：返回已定位到圆心且带 RotateTransform 的 Polygon ───
        FrameworkElement MakeHand(double lengthFactor, double widthFactor, ColorArgb color, string tag)
        {
            var len = radius * lengthFactor;
            var halfW = radius * widthFactor;
            var hand = new Polygon
            {
                Points = new PointCollection
                {
                    new Point(-halfW, 0),
                    new Point(0, -len),
                    new Point(halfW, 0),
                    new Point(0, len * 0.18)   // 尾部小配重，更有真实感
                },
                Fill = new SolidColorBrush(ToMediaColor(color)),
                Tag = tag,
                RenderTransformOrigin = new Point(0.5, 0),
            };
            hand.RenderTransform = new RotateTransform(0);
            Canvas.SetLeft(hand, cx);
            Canvas.SetTop(hand, cy);
            return hand;
        }

        // ─── 星期英文缩写（圆心上方）───
        if (w.ShowWeekday)
        {
            var wd = new TextBlock
            {
                Text = WeekdayAbbr(w.GetNow()),
                Foreground = new SolidColorBrush(ToMediaColor(w.WeekdayColor)),
                FontSize = Math.Max(8, radius * 0.14),
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = "WeekdayText"
            };
            wd.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(wd, cx - wd.DesiredSize.Width / 2);
            Canvas.SetTop(wd, cy - radius * 0.46 - wd.DesiredSize.Height / 2);
            canvas.Children.Add(wd);
        }

        // ─── 时间（星期下方）───
        if (w.ShowTime)
        {
            var tm = new TextBlock
            {
                Text = w.GetNow().ToString("HH:mm:ss"),
                Foreground = new SolidColorBrush(ToMediaColor(w.TimeColor)),
                FontSize = Math.Max(8, radius * 0.13),
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = "TimeText"
            };
            tm.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tm, cx - tm.DesiredSize.Width / 2);
            Canvas.SetTop(tm, cy - radius * 0.20 - tm.DesiredSize.Height / 2);
            canvas.Children.Add(tm);
        }

        // ─── 日期（圆心下方）───
        if (w.ShowDate)
        {
            var dt = new TextBlock
            {
                Text = w.GetNow().ToString("yyyy-MM-dd"),
                Foreground = new SolidColorBrush(ToMediaColor(w.DateColor)),
                FontSize = Math.Max(8, radius * 0.14),
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = "DateText"
            };
            dt.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(dt, cx - dt.DesiredSize.Width / 2);
            Canvas.SetTop(dt, cy + radius * 0.38 - dt.DesiredSize.Height / 2);
            canvas.Children.Add(dt);
        }

        var hourHand = MakeHand(0.50, 0.030, w.HourColor, "HourHand");
        var minuteHand = MakeHand(0.72, 0.020, w.MinuteColor, "MinHand");
        var secondHand = MakeHand(0.82, 0.010, w.SecondColor, "SecHand");
        canvas.Children.Add(hourHand);
        canvas.Children.Add(minuteHand);
        canvas.Children.Add(secondHand);

        // ─── 中心圆点 ───
        var dotR = Math.Max(2, radius * 0.04);
        var dot = new Ellipse
        {
            Width = dotR * 2,
            Height = dotR * 2,
            Fill = new SolidColorBrush(ToMediaColor(w.CenterColor))
        };
        Canvas.SetLeft(dot, cx - dotR);
        Canvas.SetTop(dot, cy - dotR);
        canvas.Children.Add(dot);

        // 设计模式下给一个静止的当前时刻角度与文本，便于预览
        ApplyAnalogClockAngles(canvas, w, w.GetNow());

        return canvas;
    }

    /// <summary>
    /// 依据给定时刻设置表盘时钟三根指针的 RotateTransform.Angle，并刷新星期/日期文本。
    /// 指针元素通过 Tag（HourHand/MinHand/SecHand）定位；文本通过 WeekdayText/DateText 定位。
    /// </summary>
    public static void ApplyAnalogClockAngles(FrameworkElement root, AnalogClockWidget w, DateTime now)
    {
        double SecAngle() => now.Second * 6 + now.Millisecond / 1000.0 * 6;
        double MinAngle() => now.Minute * 6 + now.Second / 60.0 * 6;
        double HourAngle() => (now.Hour % 12) * 30 + now.Minute / 60.0 * 30;

        SetAngle(root, "HourHand", HourAngle());
        SetAngle(root, "MinHand", MinAngle());
        SetAngle(root, "SecHand", SecAngle());

        if (w.ShowWeekday)
        {
            var wd = FindTaggedChild<TextBlock>(root, "WeekdayText");
            if (wd != null) wd.Text = WeekdayAbbr(now);
        }
        if (w.ShowDate)
        {
            var dt = FindTaggedChild<TextBlock>(root, "DateText");
            if (dt != null) dt.Text = now.ToString("yyyy-MM-dd");
        }
        if (w.ShowTime)
        {
            var tm = FindTaggedChild<TextBlock>(root, "TimeText");
            if (tm != null) tm.Text = now.ToString("HH:mm:ss");
        }
    }

    /// <summary>星期英文缩写（Mon..Sun），强制 InvariantCulture 不受系统区域影响。</summary>
    private static string WeekdayAbbr(DateTime now) =>
        now.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);

    private static void SetAngle(FrameworkElement root, string tag, double angle)
    {
        var fe = FindTaggedChild<FrameworkElement>(root, tag);
        if (fe?.RenderTransform is RotateTransform rt)
            rt.Angle = angle;
    }

    /// <summary>
    /// 在元素视觉子树（含自身）中按 Tag 字符串查找首个匹配元素。
    /// 基于视觉树遍历，天然穿透 Border/Viewbox 等任意单子元素容器——此前 Runtime 的私有实现
    /// 只递归 Panel.Children 与 Border.Child，导致 RenderLed 的 Border→Viewbox→StackPanel(Tag=LedPanel)
    /// 结构查找失败、LED 数码管运行时永不刷新（2026-09-02 根因）。统一为 public static 供 Runtime
    /// 复用并可在 Hmi.Tests 中直接回归测试。
    /// </summary>
    public static T? FindTaggedChild<T>(DependencyObject? parent, string tag) where T : DependencyObject
    {
        if (parent == null) return null;

        if (parent is FrameworkElement { Tag: not null } selfFe
            && selfFe.Tag.ToString() == tag
            && parent is T self)
            return self;

        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var found = FindTaggedChild<T>(VisualTreeHelper.GetChild(parent, i), tag);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>
    /// 画面跳转按钮。
    /// </summary>
    /// <remarks>
    /// <para>
    /// **必须返回 <see cref="System.Windows.Controls.Button"/>**：运行端按
    /// <c>actual is Button</c> 绑定点击事件（<c>Hmi.Runtime/Views/MainWindow.Write.cs</c>），
    /// 换成 Border/TextBlock 会让跳转功能直接失效。
    /// </para>
    /// <para>
    /// 但 WPF 的 Button 由主题模板绘制：历史实现只给了 <c>Background = Brushes.LightBlue</c>，
    /// 于是控件自己的背景色/边框/文字色/圆角**全部无效**（实测：设了深蓝底才发现字看不清、
    /// 设了圆角也没效果）。这里显式带上四件套，并用自定模板承载圆角——
    /// 模板按圆角缓存，避免每次刷新都解析一遍 XAML。
    /// </para>
    /// </remarks>
    internal FrameworkElement RenderJump(ScreenJumpWidget w, bool designMode)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = ResolveWidgetText(w.Label, w.LabelKey),
            Background = w.BackgroundColor.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value))
                : Brushes.LightBlue,
            BorderBrush = w.BorderBrush.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BorderBrush.Value))
                : null,
            BorderThickness = new Thickness(w.BorderThickness),
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            Template = JumpButtonTemplate(w.BorderRadius),
        };

        // 字号 0 = 不设置：老画面沿用 Button 默认字号，外观零变化
        if (w.FontSize > 0) button.FontSize = w.FontSize;

        return SafeDesign(button, designMode);
    }

    /// <summary>
    /// 弹出窗口元件的占位渲染。运行端由 <c>MainWindow.Popups</c> 接管点击并弹出真实窗口，
    /// 设计画布 / 离线出图只需要一个"能看到、能选中、能拖动"的按钮。
    /// </summary>
    /// <remarks>
    /// 设计期在文字后追加目标画面名，便于一眼看出这个元件弹的是哪张画面；
    /// 未指定或画面已被删除时给出显式提示，避免"点了没反应"却看不出配置缺失。
    /// </remarks>
    internal FrameworkElement RenderPopupButton(PopupWindowWidget w, bool designMode)
    {
        var label = string.IsNullOrWhiteSpace(w.Label) ? "弹窗" : w.Label;
        var content = ResolveWidgetText(label, w.LabelKey);

        if (designMode)
        {
            var hint = string.IsNullOrWhiteSpace(w.TargetScreenId)
                ? "(未指定画面)"
                : ScreenNameResolver?.Invoke(w.TargetScreenId) ?? w.TargetScreenId;
            content = $"{content} · {hint}";
        }

        var button = new System.Windows.Controls.Button
        {
            Content = content,
            Background = w.BackgroundColor.HasValue
                ? new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value))
                : Brushes.LightBlue,
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            Template = JumpButtonTemplate(4),
            ToolTip = designMode && string.IsNullOrWhiteSpace(w.TargetScreenId) ? "未指定目标画面" : null,
        };

        if (w.FontSize > 0) button.FontSize = w.FontSize;

        return SafeDesign(button, designMode);
    }

    /// <summary>圆角 → 模板缓存（圆角取值有限，不必每次渲染都解析 XAML）。</summary>
    private static readonly Dictionary<double, ControlTemplate> JumpTemplateCache = new();

    /// <summary>
    /// 遍历渲染树，把所有画面跳转按钮按当前画面刷新高亮。
    /// </summary>
    /// <remarks>
    /// 运行端（切画面后）、Studio 设计画布（按正在编辑的画面）、离线/MCP 出图（按被渲染的画面）三处共用，
    /// 保证三者的"当前页"标注完全一致——出图少这一层的话，agent 按图核对导航条会得出错误结论。
    /// </remarks>
    public static void RefreshJumpHighlights(FrameworkElement root, string? currentScreenId)
    {
        if (root.Tag is ScreenJumpWidget tagged && tagged.HighlightWhenActive)
            ApplyJumpHighlight(root, tagged, currentScreenId);

        if (root is Panel panel)
        {
            foreach (var child in panel.Children)
                if (child is FrameworkElement fe)
                    RefreshJumpHighlights(fe, currentScreenId);
            return;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (System.Windows.Media.VisualTreeHelper.GetChild(root, i) is FrameworkElement child)
                RefreshJumpHighlights(child, currentScreenId);
        }
    }

    /// <summary>
    /// 刷新画面跳转按钮的"当前页高亮"：仅在控件开启 <see cref="ScreenJumpWidget.HighlightWhenActive"/> 时，
    /// 按 <paramref name="currentScreenId"/> 改写底色与文字色（底部导航条标出当前页）。
    /// </summary>
    /// <remarks>
    /// 运行端（每次切换画面后）与 Studio 设计画布（按正在编辑的画面刷新底层导航条）共用同一实现，
    /// 保证"设计器里看到的高亮页 = 运行端里的高亮页"。
    /// </remarks>
    public static void ApplyJumpHighlight(FrameworkElement element, ScreenJumpWidget jump, string? currentScreenId)
    {
        if (!jump.HighlightWhenActive) return;
        if (element is not System.Windows.Controls.Button button) return;

        var isActive = !string.IsNullOrEmpty(jump.TargetScreenId)
                       && string.Equals(jump.TargetScreenId, currentScreenId, StringComparison.Ordinal);

        var background = isActive ? jump.ActiveColor : jump.InactiveColor ?? jump.BackgroundColor;
        var foreground = isActive ? jump.ActiveFontColor ?? jump.FontColor : jump.FontColor;

        button.Background = background.HasValue
            ? new SolidColorBrush(ToMediaColor(background.Value))
            : Brushes.LightBlue;
        button.Foreground = new SolidColorBrush(ToMediaColor(foreground));
    }

    /// <summary>按圆角生成按钮模板：一个 Border 承载背景/边框/圆角，内放文本。</summary>
    private static ControlTemplate JumpButtonTemplate(double radius)
    {
        lock (JumpTemplateCache)
        {
            if (JumpTemplateCache.TryGetValue(radius, out var cached)) return cached;

            const string xaml = """
                <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                                 TargetType='Button'>
                  <Border Background='{TemplateBinding Background}'
                          BorderBrush='{TemplateBinding BorderBrush}'
                          BorderThickness='{TemplateBinding BorderThickness}'
                          CornerRadius='__RADIUS__'>
                    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'
                                      Margin='4,2'/>
                  </Border>
                </ControlTemplate>
                """;

            var template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                xaml.Replace("__RADIUS__", radius.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));

            JumpTemplateCache[radius] = template;
            return template;
        }
    }

    /// <summary>
    /// 实时趋势：曲线构建与推点逻辑都在 <see cref="TrendChart"/>，运行端按 <c>Tag="TrendChart"</c> 取图表元素推点。
    /// </summary>
    internal FrameworkElement RenderRealtimeTrend(RealtimeTrendWidget w, bool designMode)
        => TrendChart.Create(w, designMode);

    internal FrameworkElement RenderGroup(GroupContainerWidget w, bool designMode)
    {
        // 子渲染器必须复用同一个注册表，否则插件注册的控件在组容器里渲染不出来
        var childRenderer = new ScreenRenderer(_registry, _resolveText);
        var canvas = new Canvas();
        foreach (var child in w.Children)
        {
            if (child == null) continue;
            canvas.Children.Add(childRenderer.Render(child, designMode));
        }

        if (!designMode)
            return new Border { ClipToBounds = true, Child = canvas };

        // 设计模式：虚线边框 + 浅色背景，让组容器始终可见
        return new Grid
        {
            ClipToBounds = true,
            Children =
            {
                // 浅色背景矩形（不遮挡子控件内容）
                new Rectangle
                {
                    Fill = new SolidColorBrush(Color.FromArgb(20, 0x21, 0x96, 0xF3)),
                    Width = w.Width,
                    Height = w.Height
                },
                canvas,
                // 虚线边框矩形（最上层显示，不阻挡鼠标事件）
                new Rectangle
                {
                    Stroke = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3)),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Width = w.Width,
                    Height = w.Height,
                    IsHitTestVisible = false
                }
            }
        };
    }

    // ─── 基础图元：折线/多边形/圆弧 ───

    /// <summary>折线——根据 Points 绘制连续线段，Canvas 包裹避免裁剪超出包围盒的顶点</summary>
    internal FrameworkElement RenderPolyline(PolylineWidget w)
    {
        var polyline = new Polyline
        {
            Stroke = new SolidColorBrush(ToMediaColor(w.Color)),
            StrokeThickness = w.Thickness,
            StrokeLineJoin = PenLineJoin.Round,
        };
        if (w.Points is { Count: > 0 })
            foreach (var pt in w.Points)
                polyline.Points.Add(new Point(pt.X, pt.Y));

        var container = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = false };
        container.Children.Add(polyline);
        return container;
    }

    /// <summary>多边形——根据 Points 绘制闭合多边形，Canvas 包裹避免裁剪超出包围盒的顶点</summary>
    internal FrameworkElement RenderPolygon(PolygonWidget w)
    {
        var polygon = new Polygon
        {
            Fill = new SolidColorBrush(ToMediaColor(w.FillColor)),
            Stroke = new SolidColorBrush(ToMediaColor(w.BorderColor)),
            StrokeThickness = w.Thickness,
            StrokeLineJoin = PenLineJoin.Round,
        };
        if (w.Points is { Count: > 0 })
            foreach (var pt in w.Points)
                polygon.Points.Add(new Point(pt.X, pt.Y));

        var container = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = false };
        container.Children.Add(polygon);
        return container;
    }

    /// <summary>圆弧——根据 StartAngle/SweepAngle 绘制开放弧线</summary>
    internal FrameworkElement RenderArcCurve(ArcWidget w)
    {
        var size = Math.Min(w.Width, w.Height);
        if (size <= 0) size = 50;
        var r = size / 2 * 0.85;
        var cx = w.Width / 2;
        var cy = w.Height / 2;

        var startRad = w.StartAngle * Math.PI / 180;
        var sweepRad = w.SweepAngle * Math.PI / 180;

        var x1 = cx + r * Math.Cos(startRad);
        var y1 = cy + r * Math.Sin(startRad);
        var x2 = cx + r * Math.Cos(startRad + sweepRad);
        var y2 = cy + r * Math.Sin(startRad + sweepRad);

        var isLarge = Math.Abs(w.SweepAngle) > 180;

        var fig = new PathFigure { StartPoint = new Point(x1, y1), IsClosed = false };
        fig.Segments.Add(new ArcSegment(new Point(x2, y2), new Size(r, r), 0,
            isLarge, SweepDirection.Clockwise, true));

        var geom = new PathGeometry();
        geom.Figures.Add(fig);

        var path = new System.Windows.Shapes.Path
        {
            Data = geom,
            Stroke = new SolidColorBrush(ToMediaColor(w.Color)),
            StrokeThickness = w.Thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        var container = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = false };
        container.Children.Add(path);
        return container;
    }

    // ─── M2-6 补齐 8 种控件渲染 ───

    /// <summary>数值显示灯——外框 + 阈值着色椭圆 + 居中显示当前数值</summary>
    internal FrameworkElement RenderNumStateLamp(NumStateLampWidget w)
    {
        var color = ToMediaColor(w.DefaultColor);
        var grid = new Grid();
        // 椭圆底色（运行时根据绑定值动态切换颜色，设计时显示默认色）
        grid.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(color),
            Stroke = Brushes.Transparent,
            StrokeThickness = 0
        });
        // 居中数值文本（设计时默认显示 0；无值时保持 0 而非空白）
        grid.Children.Add(new TextBlock
        {
            Text = "0",
            Foreground = Brushes.White,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false
        });
        // 外层矩形外框
        return new Border
        {
            BorderBrush = Brushes.DarkGray,
            BorderThickness = new Thickness(1),
            Child = grid
        };
    }

    /// <summary>滚动标签——TextBlock + 平移动画</summary>
    internal FrameworkElement RenderScrollLabel(ScrollLabelWidget w)
    {
        var tb = new TextBlock
        {
            Text = ResolveWidgetText(w.Text, w.TextKey),
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Center => TextAlignment.Center,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            },
            VerticalAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            },
            FontSize = 14
        };

        // 平移位移动画
        var translate = new TranslateTransform();
        tb.RenderTransform = translate;
        var anim = new DoubleAnimation
        {
            From = w.Width,
            To = -tb.ActualWidth > 0 ? -tb.ActualWidth : -200, // fallback
            Duration = TimeSpan.FromSeconds(10.0 / Math.Max(w.Speed, 1)),
            RepeatBehavior = RepeatBehavior.Forever
        };
        translate.BeginAnimation(TranslateTransform.XProperty, anim);

        return new Border
        {
            ClipToBounds = true,
            Background = Brushes.Transparent,
            Child = tb
        };
    }

    /// <summary>
    /// 报警条——外层 Border 承载外观，内层按显示形态产出可视树：
    /// <list type="bullet">
    /// <item>静态：Border 直挂 TextBlock（Tag=<c>AlarmBarText</c>），与旧版结构一致，零视觉回归；</item>
    /// <item>横向滚动 / 多条轮播：Grid[3px 优先级色条（Tag=<c>AlarmBarAccent</c>）|
    /// 裁剪区内的 TextBlock（Tag=<c>AlarmBarText</c>，带 TranslateTransform）|
    /// 计数（Tag=<c>AlarmBarCount</c>）]，内容与动画由运行端驱动——
    /// 渲染器不启动动画，设计模式只显示占位文本，保证"所见即所得"。</item>
    /// </list>
    /// </summary>
    internal FrameworkElement RenderAlarmBar(AlarmBarWidget w)
    {
        var tb = new TextBlock
        {
            Text = T("@lang:no_alarm"),
            Foreground = Brushes.LimeGreen,
            FontWeight = w.FontWeight switch { WidgetFontWeight.Bold => FontWeights.Bold, _ => FontWeights.Normal },
            FontStyle = w.FontStyle switch { WidgetFontStyle.Italic => FontStyles.Italic, _ => FontStyles.Normal },
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Center => TextAlignment.Center,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            },
            VerticalAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Center => VerticalAlignment.Center,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            },
            FontSize = 14,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (!string.IsNullOrEmpty(w.FontFamily))
            tb.FontFamily = new System.Windows.Media.FontFamily(w.FontFamily);

        // Tag 标记用于 Runtime 识别
        tb.Tag = "AlarmBarText";

        // 根元素不加 Tag：ApplyCommon 会把根元素的 Tag 覆盖为 Widget 对象（设计如此），
        // 运行端通过「控件 → 元素」映射拿到本元素，再按下面的子元素 Tag 定位色条/文本/计数。
        var root = new Border();

        // 边框显式应用：ApplyCommon 只对 Control 类型套 BorderBrush/BorderThickness，
        // Border 承载的控件（报警条/事件列表等）此前把自己声明的边框丢掉了。
        if (w.BorderBrush.HasValue)
            root.BorderBrush = new SolidColorBrush(ToMediaColor(w.BorderBrush.Value));
        if (Math.Abs(w.BorderThickness) > 0.001)
            root.BorderThickness = new Thickness(w.BorderThickness);

        // 静态：保持旧结构（Border → TextBlock），不做任何额外包装
        if (w.ScrollMode == AlarmBarScrollMode.Static)
        {
            root.Child = tb;
            return root;
        }

        // 滚动/轮播：色条 + 裁剪区 + 计数三栏
        var accent = new Border
        {
            Tag = "AlarmBarAccent",
            Width = 3,
            Background = Brushes.Cyan, // 占位色，运行端按优先级或自定义色刷新
            VerticalAlignment = VerticalAlignment.Stretch
        };

        var count = new TextBlock
        {
            Tag = "AlarmBarCount",
            Foreground = Brushes.LightGray,
            FontSize = 14,
            Margin = new Thickness(8, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            // 轮播的 i/N 已写在文本里，无需另设计数；滚动才需要右侧固定的剩余计数
            Visibility = w.ScrollMode == AlarmBarScrollMode.Scroll ? Visibility.Visible : Visibility.Collapsed
        };

        if (w.ScrollMode == AlarmBarScrollMode.Scroll)
        {
            // 滚动时完整消息参与位移，不截断
            tb.TextTrimming = TextTrimming.None;
            tb.HorizontalAlignment = HorizontalAlignment.Left;
        }
        tb.RenderTransform = new TranslateTransform();

        var clipHost = new Border { ClipToBounds = true, Child = tb };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(clipHost, 1);
        Grid.SetColumn(count, 2);
        grid.Children.Add(accent);
        grid.Children.Add(clipHost);
        grid.Children.Add(count);

        root.ClipToBounds = true;
        root.Child = grid;

        // 外观（背景/圆角）由 ApplyCommon 根据 AlarmBarWidget 的 IHasBorder 属性统一应用
        return root;
    }

    /// <summary>优先级 → 前景刷子映射（设计模式与运行时共用，保证配色一致）</summary>
    public static Brush PriorityBrush(int priority) => priority switch
    {
        >= 8 => Brushes.Red,
        >= 5 => Brushes.Orange,
        >= 3 => Brushes.Yellow,
        _ => Brushes.Cyan
    };

    // ─── 历史报警 ───

    // 列宽常量：表头与数据行共用同一套，避免两处各写一份后错位
    internal const double AlarmHistoryAccentWidth = 3;
    internal const double AlarmHistoryTimeWidth = 140;
    internal const double AlarmHistoryPriorityWidth = 60;
    internal const double AlarmHistoryStateWidth = 120;
    internal const double AlarmHistoryOperatorWidth = 90;

    private static readonly Brush AlarmHistoryHeaderBackground = FrozenBrush(0x26, 0x26, 0x26);
    private static readonly Brush AlarmHistoryZebraBackground = FrozenBrush(0x19, 0x19, 0x19);
    private static readonly Brush AlarmHistoryFilterBarBackground = FrozenBrush(0x1E, 0x1E, 0x1E);
    private static readonly Brush AlarmHistorySecondaryText = FrozenBrush(0x9E, 0x9E, 0x9E);
    private static readonly Brush AlarmHistoryPrimaryText = FrozenBrush(0xE6, 0xE6, 0xE6);
    private static readonly Brush AlarmHistoryActiveState = FrozenBrush(0xE5, 0x39, 0x35);
    private static readonly Brush AlarmHistoryClearedState = FrozenBrush(0x9E, 0x9E, 0x9E);
    private static readonly Brush AlarmHistoryAckedState = FrozenBrush(0x32, 0xCD, 0x32);

    /// <summary>
    /// 冻结点单色画刷——静态共享的 Freezable **必须**冻结。
    /// </summary>
    /// <remarks>
    /// 未冻结的画刷会记住创建它的线程：UI 线程首次渲染时创建，随后离线出图的 STA 渲染线程再复用时，
    /// WPF 抛「无法使用属于与父 Freezable 不同的线程的 DependencyObject」（实测：MCP 联机出图整张画面失败）。
    /// 冻结后的画刷线程无关，可安全共享。
    /// </remarks>
    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>历史行状态：确认优先（确认即代表已处理），其次看是否已清除</summary>
    public static AlarmHistoryStateKind ResolveHistoryState(AlarmRecord record)
        => record.Acked.HasValue ? AlarmHistoryStateKind.Acked
            : record.Cleared.HasValue ? AlarmHistoryStateKind.Cleared
            : AlarmHistoryStateKind.Active;

    /// <summary>状态 → 语义色（活动红 / 已清除灰 / 已确认绿）</summary>
    private static Brush HistoryStateBrush(AlarmHistoryStateKind kind) => kind switch
    {
        AlarmHistoryStateKind.Active => AlarmHistoryActiveState,
        AlarmHistoryStateKind.Acked => AlarmHistoryAckedState,
        _ => AlarmHistoryClearedState
    };

    /// <summary>历史报警的六列网格：3px 状态色条 | 时间 | 消息 | 优先级 | 状态 | 操作员</summary>
    private static Grid CreateAlarmHistoryColumns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryAccentWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryTimeWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryPriorityWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryStateWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryOperatorWidth) });
        return grid;
    }

    /// <summary>
    /// 构建单条历史报警行——设计模式与运行时共用，列宽与表头严格对齐（同一套列宽常量）。
    /// </summary>
    /// <param name="record">历史记录（时间以 UTC 落库）</param>
    /// <param name="timeText">已本地化的时间文本（调用方负责时区换算）</param>
    /// <param name="stateText">已本地化的状态文本（活动/已清除/已确认）</param>
    /// <param name="fontSize">字号</param>
    /// <param name="displayColor">报警自定义显示色（null=按优先级四档色）</param>
    public static FrameworkElement BuildAlarmHistoryRow(AlarmRecord record, string timeText, string stateText,
        double fontSize, ColorArgb? displayColor = null)
    {
        var kind = ResolveHistoryState(record);
        var accentBrush = displayColor.HasValue
            ? new SolidColorBrush(ToMediaColor(displayColor.Value))
            : PriorityBrush(record.Priority);
        var stateBrush = HistoryStateBrush(kind);
        // 已确认行整体降饱和，让未确认/活动项在列表里跳出来
        var bodyBrush = kind == AlarmHistoryStateKind.Acked ? AlarmHistorySecondaryText : AlarmHistoryPrimaryText;

        var grid = CreateAlarmHistoryColumns();
        grid.Height = double.NaN;
        grid.Margin = new Thickness(0, 0, 6, 0);
        grid.IsHitTestVisible = false; // 行只展示：命中交给 ListBoxItem（滚动/触摸更顺）

        var accent = new Border { Background = accentBrush, VerticalAlignment = VerticalAlignment.Stretch };
        Grid.SetColumn(accent, 0);
        grid.Children.Add(accent);

        grid.Children.Add(HistoryCell(timeText, 1, fontSize,
            kind == AlarmHistoryStateKind.Acked ? AlarmHistorySecondaryText : Brushes.LightGray, TextAlignment.Left));
        grid.Children.Add(HistoryCell(record.Message, 2, fontSize, bodyBrush, TextAlignment.Left));
        grid.Children.Add(HistoryCell(record.Priority.ToString(), 3, fontSize, accentBrush, TextAlignment.Right));
        grid.Children.Add(HistoryCell(stateText, 4, fontSize, stateBrush, TextAlignment.Left));
        grid.Children.Add(HistoryCell(record.Operator ?? "", 5, fontSize, AlarmHistorySecondaryText, TextAlignment.Left));

        return grid;
    }

    private static TextBlock HistoryCell(string text, int column, double fontSize, Brush foreground, TextAlignment align)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = foreground,
            TextAlignment = align,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (align == TextAlignment.Right) tb.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(tb, column);
        return tb;
    }

    /// <summary>
    /// 历史报警控件——过滤栏 + 表头 + 数据列表（+ 查询进度 / 导出提示）。
    /// 控件不访问数据库：运行时由装配层查询并填充 <c>AlarmHistoryList</c>；
    /// 设计模式填 3 行示例数据（含已清除、已确认各一），静态呈现。
    /// </summary>
    internal FrameworkElement RenderAlarmHistory(AlarmHistoryWidget w, bool designMode)
    {
        var grid = new Grid();
        if (w.ShowFilterBar)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // 表头
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 列表
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // 导出提示

        var row = 0;
        if (w.ShowFilterBar)
        {
            var filterBar = BuildAlarmHistoryFilterBar(w);
            Grid.SetRow(filterBar, row++);
            grid.Children.Add(filterBar);
        }

        var header = BuildAlarmHistoryHeader(w);
        Grid.SetRow(header, row++);
        grid.Children.Add(header);

        var listHost = new Grid();
        var listBox = new System.Windows.Controls.ListBox
        {
            Tag = "AlarmHistoryList",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            AlternationCount = 2,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var itemStyle = new Style(typeof(System.Windows.Controls.ListBoxItem));
        itemStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, Math.Max(w.RowHeight, 20)));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        // 斑马纹：靠 AlternationIndex 交替底色，行构建器无需知道行号
        var alternate = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 };
        alternate.Setters.Add(new Setter(Control.BackgroundProperty, AlarmHistoryZebraBackground));
        itemStyle.Triggers.Add(alternate);
        listBox.ItemContainerStyle = itemStyle;
        listHost.Children.Add(listBox);

        var empty = new TextBlock
        {
            Tag = "AlarmHistoryEmpty",
            Text = T("@lang:history_empty"),
            Foreground = AlarmHistorySecondaryText,
            FontSize = w.FontSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        listHost.Children.Add(empty);

        var busy = new System.Windows.Controls.ProgressBar
        {
            Tag = "AlarmHistoryBusy",
            IsIndeterminate = true,
            Height = 2,
            Width = 120,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed
        };
        listHost.Children.Add(busy);

        Grid.SetRow(listHost, row++);
        grid.Children.Add(listHost);

        var toast = new TextBlock
        {
            Tag = "AlarmHistoryToast",
            FontSize = w.FontSize,
            Padding = new Thickness(6, 2, 6, 2),
            Visibility = Visibility.Collapsed
        };
        Grid.SetRow(toast, row);
        grid.Children.Add(toast);

        // 设计模式：填示例行（含已清除与已确认各一），静态呈现，不查询、不显示进度
        if (designMode)
        {
            var demoNow = new DateTime(2026, 9, 24, 8, 15, 0, DateTimeKind.Local);
            listBox.Items.Add(BuildAlarmHistoryRow(
                new AlarmRecord { Priority = 9, Message = T("@lang:alarm_demo_1"), Raised = demoNow },
                demoNow.ToString("MM-dd HH:mm:ss"), T("@lang:history_state_active"), w.FontSize));
            listBox.Items.Add(BuildAlarmHistoryRow(
                new AlarmRecord { Priority = 5, Message = T("@lang:alarm_demo_2"), Raised = demoNow, Cleared = demoNow },
                demoNow.ToString("MM-dd HH:mm:ss"), T("@lang:history_state_cleared"), w.FontSize));
            listBox.Items.Add(BuildAlarmHistoryRow(
                new AlarmRecord { Priority = 3, Message = T("@lang:alarm_demo_3"), Raised = demoNow, Acked = demoNow, Operator = "admin" },
                demoNow.ToString("MM-dd HH:mm:ss"), T("@lang:history_state_acked"), w.FontSize));
        }

        var root = new Border { ClipToBounds = true };
        if (w.BackgroundColor.HasValue)
            root.Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value));
        // 边框/圆角显式应用：ApplyCommon 只对 Control 类型套 BorderBrush/BorderThickness
        if (w.BorderBrush.HasValue)
            root.BorderBrush = new SolidColorBrush(ToMediaColor(w.BorderBrush.Value));
        if (Math.Abs(w.BorderThickness) > 0.001)
            root.BorderThickness = new Thickness(w.BorderThickness);
        if (Math.Abs(w.BorderRadius) > 0.001)
            root.CornerRadius = new CornerRadius(w.BorderRadius);
        root.Child = grid;

        return SafeDesign(root, designMode);
    }

    private FrameworkElement BuildAlarmHistoryHeader(AlarmHistoryWidget w)
    {
        var header = new Border
        {
            Tag = "AlarmHistoryHeader",
            Height = 32,
            Background = AlarmHistoryHeaderBackground,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Visibility = w.ShowHeader ? Visibility.Visible : Visibility.Collapsed
        };

        var grid = CreateAlarmHistoryColumns();
        grid.Children.Add(HistoryHeaderCell(T("@lang:history_col_time"), 1, w));
        grid.Children.Add(HistoryHeaderCell(T("@lang:history_col_message"), 2, w));
        grid.Children.Add(HistoryHeaderCell(T("@lang:history_col_priority"), 3, w, TextAlignment.Right));
        grid.Children.Add(HistoryHeaderCell(T("@lang:history_col_state"), 4, w));
        grid.Children.Add(HistoryHeaderCell(T("@lang:history_col_operator"), 5, w));
        header.Child = grid;
        return header;
    }

    private TextBlock HistoryHeaderCell(string text, int column, AlarmHistoryWidget w, TextAlignment align = TextAlignment.Left)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = w.FontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = AlarmHistorySecondaryText,
            TextAlignment = align,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis   // 长列名（或未解析的键名）不越界挤掉相邻列
        };
        if (align == TextAlignment.Right) tb.HorizontalAlignment = HorizontalAlignment.Right;
        if (!string.IsNullOrEmpty(w.FontFamily)) tb.FontFamily = new System.Windows.Media.FontFamily(w.FontFamily);
        Grid.SetColumn(tb, column);
        return tb;
    }

    /// <summary>过滤栏：时间范围下拉（含自定义起止）+ 翻页 + 导出。运行端接线，设计模式只呈现控件。</summary>
    private FrameworkElement BuildAlarmHistoryFilterBar(AlarmHistoryWidget w)
    {
        var bar = new Border
        {
            Tag = "AlarmHistoryFilterBar",
            Height = 40,
            Padding = new Thickness(6, 4, 6, 4),
            Background = AlarmHistoryFilterBarBackground,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };

        var grid = new Grid();
        for (var i = 0; i < 4; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rangePicker = new System.Windows.Controls.ComboBox
        {
            Tag = "AlarmHistoryRange",
            Width = 104,
            Height = 30,
            FontSize = w.FontSize,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        foreach (var key in new[] { "history_range_today", "history_range_24h", "history_range_7d",
                                    "history_range_30d", "history_range_all", "history_range_custom" })
            rangePicker.Items.Add(T($"@lang:{key}"));
        rangePicker.SelectedIndex = (int)w.DefaultRange;
        Grid.SetColumn(rangePicker, 0);
        grid.Children.Add(rangePicker);

        // 自定义区间：默认折叠，运行端在选择"自定义"时展开
        var custom = new StackPanel
        {
            Tag = "AlarmHistoryCustomRange",
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        custom.Children.Add(new TextBlock
        {
            Text = T("@lang:history_start"),
            FontSize = w.FontSize,
            Foreground = AlarmHistorySecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        });
        custom.Children.Add(new System.Windows.Controls.DatePicker
        {
            Tag = "AlarmHistoryFrom",
            Width = 112,
            Height = 30,
            Margin = new Thickness(4, 0, 8, 0)
        });
        custom.Children.Add(new TextBlock
        {
            Text = T("@lang:history_end"),
            FontSize = w.FontSize,
            Foreground = AlarmHistorySecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        });
        custom.Children.Add(new System.Windows.Controls.DatePicker
        {
            Tag = "AlarmHistoryTo",
            Width = 112,
            Height = 30,
            Margin = new Thickness(4, 0, 0, 0)
        });
        Grid.SetColumn(custom, 1);
        grid.Children.Add(custom);

        var pager = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        pager.Children.Add(HistoryNavButton("◀", "AlarmHistoryPrev", T("@lang:history_prev")));
        pager.Children.Add(new TextBlock
        {
            Tag = "AlarmHistoryPageLabel",
            Text = "1/1",
            Width = 120,
            FontSize = w.FontSize,
            Foreground = AlarmHistorySecondaryText,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        pager.Children.Add(HistoryNavButton("▶", "AlarmHistoryNext", T("@lang:history_next")));
        Grid.SetColumn(pager, 3);
        grid.Children.Add(pager);

        if (w.ShowExportButton)
        {
            var export = new System.Windows.Controls.Button
            {
                Tag = "AlarmHistoryExport",
                Content = T("@lang:history_export"),
                FontSize = w.FontSize,
                Height = 30,
                MinWidth = 72,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(8, 0, 0, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3)),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(export, 4);
            grid.Children.Add(export);
        }

        bar.Child = grid;
        return bar;
    }

    private static System.Windows.Controls.Button HistoryNavButton(string glyph, string tag, string tooltip)
        => new()
        {
            Tag = tag,
            Content = glyph,
            ToolTip = tooltip,
            Width = 32,
            Height = 30,
            Margin = new Thickness(0, 0, 4, 0),
            Foreground = AlarmHistoryPrimaryText,
            Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)),
            BorderThickness = new Thickness(0)
        };

    /// <summary>报警列表单行的数据（与显示配置分离，运行端只需组装数据）</summary>
    public sealed record AlarmRowData(
        string TimeText, string Message, int Priority,
        string? Category, AlarmHistoryStateKind State, string StateText, string? Operator);

    /// <summary>
    /// 报警列表的列与交互配置（由 <c>AlarmDisplayWidget</c> 的属性计算，设计模式与运行端共用）。
    /// </summary>
    /// <remarks>
    /// 列宽语义、斑马纹、状态语义色与「历史报警」表完全同源——两张表并排时看起来是同一个控件族，
    /// 这也是把列定义收敛到一处的原因（此前报警列表只有写死的"时间80/消息/优先级50"）。
    /// </remarks>
    public sealed record AlarmListLayout(
        bool ShowTime, bool ShowPriority, bool ShowCategory, bool ShowState, bool ShowOperator,
        double TimeWidth, double PriorityWidth, double CategoryWidth, double StateWidth, double OperatorWidth,
        bool HighlightUnacked)
    {
        /// <summary>旧版布局：时间 80 / 消息 / 优先级 50（保留给老签名重载与既有调用方）</summary>
        public static AlarmListLayout Legacy { get; } = new(
            true, true, false, false, false, 80, 50, 90, 120, 90, false);

        /// <summary>按可见列构建网格；隐藏列宽 0 且不加子元素（避免子元素溢出到相邻列）。</summary>
        public Grid CreateColumns()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AlarmHistoryAccentWidth) });
            grid.ColumnDefinitions.Add(Column(ShowTime, TimeWidth));
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 消息
            grid.ColumnDefinitions.Add(Column(ShowPriority, PriorityWidth));
            grid.ColumnDefinitions.Add(Column(ShowCategory, CategoryWidth));
            grid.ColumnDefinitions.Add(Column(ShowState, StateWidth));
            grid.ColumnDefinitions.Add(Column(ShowOperator, OperatorWidth));
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 行内按钮
            return grid;

            static ColumnDefinition Column(bool visible, double width)
                => new() { Width = visible ? new GridLength(Math.Max(width, 20)) : new GridLength(0) };
        }
    }

    /// <summary>把控件属性折算成列/交互配置（设计模式与运行端共用一份口径）。</summary>
    public static AlarmListLayout ResolveAlarmLayout(AlarmDisplayWidget w) => new(
        w.ShowTimeColumn, w.ShowPriorityColumn, w.ShowCategoryColumn, w.ShowStateColumn, w.ShowOperatorColumn,
        w.TimeColumnWidth, w.PriorityColumnWidth, w.CategoryColumnWidth, w.StateColumnWidth, w.OperatorColumnWidth,
        w.BlinkUnacked);

    /// <summary>
    /// 构建单条报警行（列配置驱动；设计模式与运行时共用，保证"所见即所得"）。
    /// </summary>
    /// <param name="ackAction">不为 null 时在行末追加「确认」按钮</param>
    /// <param name="jumpAction">不为 null 时在行末追加「跳转」按钮</param>
    /// <param name="displayColor">报警项自定义显示颜色（null=按优先级四档着色；已确认行灰显优先）</param>
    /// <param name="ackText">行内确认按钮文案（调用方本地化）</param>
    /// <param name="jumpText">行内跳转按钮文案（调用方本地化）</param>
    public static FrameworkElement BuildAlarmRow(AlarmRowData data, AlarmListLayout layout, double fontSize,
        bool isAcked = false, Action? ackAction = null, Action? jumpAction = null, ColorArgb? displayColor = null,
        string ackText = "确认", string jumpText = "跳转")
    {
        // 状态驱动的配色：已确认降饱和（与历史报警同规则）
        var stateBrush = data.State switch
        {
            AlarmHistoryStateKind.Acked => AlarmHistoryAckedState,
            AlarmHistoryStateKind.Cleared => AlarmHistoryClearedState,
            _ => AlarmHistoryActiveState,
        };
        var accentBrush = displayColor.HasValue
            ? new SolidColorBrush(ToMediaColor(displayColor.Value))
            : PriorityBrush(data.Priority);
        var rowBrush = isAcked
            ? AlarmHistorySecondaryText
            : displayColor.HasValue ? new SolidColorBrush(ToMediaColor(displayColor.Value)) : PriorityBrush(data.Priority);
        var timeBrush = isAcked ? AlarmHistorySecondaryText : AlarmHistoryPrimaryText;

        var grid = layout.CreateColumns();
        grid.Margin = new Thickness(0, 0, 4, 0);
        grid.Tag = "AlarmRow";

        var accent = new Border { Background = accentBrush, VerticalAlignment = VerticalAlignment.Stretch };
        Grid.SetColumn(accent, 0);
        grid.Children.Add(accent);

        if (layout.ShowTime)
            grid.Children.Add(AlarmCell(data.TimeText, 1, fontSize, timeBrush, TextAlignment.Left));
        grid.Children.Add(AlarmCell(data.Message, 2, fontSize, rowBrush, TextAlignment.Left, tag: "AlarmRowMessage"));
        if (layout.ShowPriority)
            grid.Children.Add(AlarmCell(data.Priority.ToString(), 3, fontSize, rowBrush, TextAlignment.Right));
        if (layout.ShowCategory)
            grid.Children.Add(AlarmCell(data.Category ?? "", 4, fontSize, AlarmHistorySecondaryText, TextAlignment.Left));
        if (layout.ShowState)
            grid.Children.Add(AlarmCell(data.StateText, 5, fontSize, stateBrush, TextAlignment.Left));
        if (layout.ShowOperator)
            grid.Children.Add(AlarmCell(data.Operator ?? "", 6, fontSize, AlarmHistorySecondaryText, TextAlignment.Left));

        if (ackAction != null || jumpAction != null)
        {
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (jumpAction != null)
                actions.Children.Add(RowActionButton(jumpText, fontSize, jumpAction));
            if (ackAction != null)
                actions.Children.Add(RowActionButton(ackText, fontSize, ackAction));

            Grid.SetColumn(actions, 7);
            grid.Children.Add(actions);
        }

        return grid;
    }

    /// <summary>行内动作按钮：命中区 ≥28px（触屏可点，旧版 6px 内边距太难点中）。</summary>
    private static System.Windows.Controls.Button RowActionButton(string text, double fontSize, Action action)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = text,
            FontSize = Math.Max(fontSize - 2, 10),
            Height = 28,
            MinWidth = 52,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock AlarmCell(string text, int column, double fontSize, Brush foreground,
        TextAlignment align, string? tag = null)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = foreground,
            TextAlignment = align,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Tag = tag,
        };
        if (align == TextAlignment.Right) tb.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(tb, column);
        return tb;
    }

    /// <summary>
    /// 构建单条报警列式行（旧签名：时间 / 消息 / 优先级 + 可选确认按钮）。
    /// </summary>
    /// <remarks>保留给既有调用方与单测；内部走列配置驱动的新实现，保证两条路径的行结构一致。</remarks>
    public static FrameworkElement BuildAlarmRow(string time, string message, int priority, double fontSize,
        bool isAcked = false, Action? ackAction = null, ColorArgb? displayColor = null)
        => BuildAlarmRow(
            new AlarmRowData(time, message, priority, null,
                isAcked ? AlarmHistoryStateKind.Acked : AlarmHistoryStateKind.Active,
                isAcked ? "已确认" : "活动", null),
            AlarmListLayout.Legacy, fontSize, isAcked, ackAction, null, displayColor);

    /// <summary>
    /// 报警列表——表头（列标题 + 未确认计数 + 批量确认按钮）+ ListBox + 空态。
    /// </summary>
    /// <remarks>
    /// 运行端按 Tag 定位：<c>AlarmList</c>（列表）/ <c>AlarmEmpty</c>（空态）/ <c>AlarmCount</c>（计数）/
    /// <c>AlarmAckAll</c>（全部确认）/ <c>AlarmAckSelected</c>（确认选中）。
    /// </remarks>
    internal FrameworkElement RenderAlarmDisplay(AlarmDisplayWidget w, bool designMode)
    {
        var layout = ResolveAlarmLayout(w);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                        // 工具条
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                        // 表头
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // 列表

        // 工具条：未确认计数 + 批量确认按钮。
        // **独立一行**而不是浮在表头上：实测（运行端截图）浮层会与「状态」列标题重叠——
        // 计数文本长度随数据变化，浮层方案必然在某个宽度下撞车。
        var toolbarHost = new Border
        {
            Tag = "AlarmToolbar",
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 2, 6, 2),
            Visibility = w.ShowBulkAckButtons || w.ShowHeader ? Visibility.Visible : Visibility.Collapsed,
        };
        var toolbarRow = new DockPanel { LastChildFill = false };
        toolbarRow.Children.Add(new TextBlock
        {
            Tag = "AlarmCount",
            Text = designMode ? $"{T("@lang:alarm_unacked")} 2 / {T("@lang:alarm_total")} 3" : "",
            FontSize = w.FontSize,
            Foreground = AlarmHistorySecondaryText,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var toolbarButtons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(toolbarButtons, Dock.Right);
        if (w.ShowBulkAckButtons)
        {
            toolbarButtons.Children.Add(HeaderActionButton(T("@lang:alarm_ack_selected"), "AlarmAckSelected", w, primary: false));
            toolbarButtons.Children.Add(HeaderActionButton(T("@lang:alarm_ack_all"), "AlarmAckAll", w, primary: true));
        }
        toolbarRow.Children.Add(toolbarButtons);
        toolbarHost.Child = toolbarRow;
        Grid.SetRow(toolbarHost, 0);
        grid.Children.Add(toolbarHost);

        // 表头：仅列标题（与数据行列宽严格对齐，且与「历史报警」表同宽）
        var headerColumns = layout.CreateColumns();
        if (layout.ShowTime)
            headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_time"), 1, w));
        headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_message"), 2, w));
        if (layout.ShowPriority)
            headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_priority"), 3, w, TextAlignment.Right));
        if (layout.ShowCategory)
            headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_category"), 4, w));
        if (layout.ShowState)
            headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_state"), 5, w));
        if (layout.ShowOperator)
            headerColumns.Children.Add(AlarmHeaderCell(T("@lang:alarm_operator"), 6, w));

        var headerPanel = new Grid();
        headerPanel.Children.Add(headerColumns);

        var header = new Border
        {
            Tag = "AlarmHeader",
            Background = new SolidColorBrush(Color.FromArgb(200, 40, 40, 40)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(80, 80, 80)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 2, 0, 2),
            Visibility = w.ShowHeader ? Visibility.Visible : Visibility.Collapsed,
            Child = headerPanel,
        };
        Grid.SetRow(header, 1);
        grid.Children.Add(header);

        // 列表区：ListBox + 空态提示叠放
        var listHost = new Grid();
        var listBox = new System.Windows.Controls.ListBox
        {
            Background = Brushes.Transparent,   // 透明底继承外层 BackgroundColor
            BorderThickness = new Thickness(0),
            Tag = "AlarmList",
            AlternationCount = 2,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var itemStyle = new Style(typeof(System.Windows.Controls.ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        if (w.RowHeight > 0)
            itemStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, w.RowHeight));
        var alternate = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 };
        alternate.Setters.Add(new Setter(Control.BackgroundProperty, AlarmHistoryZebraBackground));
        itemStyle.Triggers.Add(alternate);
        listBox.ItemContainerStyle = itemStyle;
        listHost.Children.Add(listBox);

        listHost.Children.Add(new TextBlock
        {
            Tag = "AlarmEmpty",
            Text = T("@lang:alarm_empty"),
            FontSize = w.FontSize,
            Foreground = AlarmHistorySecondaryText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        });
        Grid.SetRow(listHost, 2);
        grid.Children.Add(listHost);

        // 设计模式：填充示例数据（与运行时 BuildAlarmRow 共用，保证列式结构一致）
        if (designMode)
        {
            var now = DateTime.Now;
            listBox.Items.Add(BuildAlarmRow(
                new AlarmRowData(AlarmTimeText.Format(now, w.TimeFormat), T("@lang:alarm_demo_1"), 5, "温度",
                    AlarmHistoryStateKind.Active, T("@lang:history_state_active"), null),
                layout, w.FontSize, displayColor: null));
            listBox.Items.Add(BuildAlarmRow(
                new AlarmRowData(AlarmTimeText.Format(now, w.TimeFormat), T("@lang:alarm_demo_2"), 3, "压力",
                    AlarmHistoryStateKind.Cleared, T("@lang:history_state_cleared"), null),
                layout, w.FontSize));
            listBox.Items.Add(BuildAlarmRow(
                new AlarmRowData(AlarmTimeText.Format(now, w.TimeFormat), T("@lang:alarm_demo_3"), 1, "通讯",
                    AlarmHistoryStateKind.Acked, T("@lang:history_state_acked"), "admin"),
                layout, w.FontSize, isAcked: true));
        }

        return SafeDesign(grid, designMode);
    }

    private TextBlock AlarmHeaderCell(string text, int column, AlarmDisplayWidget w, TextAlignment align = TextAlignment.Left)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = w.FontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = AlarmHistorySecondaryText,
            TextAlignment = align,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (align == TextAlignment.Right) tb.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(tb, column);
        return tb;
    }

    private static System.Windows.Controls.Button HeaderActionButton(string text, string tag, AlarmDisplayWidget w, bool primary)
    {
        var button = new System.Windows.Controls.Button
        {
            Tag = tag,
            Content = text,
            FontSize = Math.Max(w.FontSize - 1, 10),
            Height = 26,
            MinWidth = 76,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = primary ? new Thickness(0) : new Thickness(1),
            Foreground = primary ? Brushes.White : AlarmHistoryPrimaryText,
            Background = primary
                ? new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3))
                : new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        return button;
    }

    /// <summary>状态图片——根据值切换图片源；Icon 模式与 Image 控件保持一致（此时不看状态映射）</summary>
    internal FrameworkElement RenderStateImage(StateImageWidget w)
    {
        // 状态图片继承 Image，属性面板同样可切到「字体图标」模式：复用同一图标渲染路径
        if (w.SourceType == ImageSourceType.Icon)
        {
            var icon = RenderIconElement(w);
            if (icon != null) return icon;
        }

        var img = new System.Windows.Controls.Image { Stretch = StretchMap(w.Stretch) };
        if (w.States.Count > 0)
        {
            try
            {
                var path = w.States[0].Image;
                if (!string.IsNullOrEmpty(path))
                {
                    var resolvedPath = System.IO.Path.IsPathRooted(path)
                        ? path : System.IO.Path.GetFullPath(path);
                    img.Source = ImageCache.GetOrLoad(resolvedPath);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RenderStateImage] 加载图片失败: {ex.Message}");
            }
        }
        return img;
    }

    /// <summary>软键盘——数字/全键盘按钮网格</summary>
    internal FrameworkElement RenderScreenKeyboard(ScreenKeyboardWidget w, bool designMode)
    {
        var grid = new Grid { Background = Brushes.WhiteSmoke };
        var keys = w.IsNumeric
            ? new[] { "7", "8", "9", "⌫", "4", "5", "6", ".", "1", "2", "3", "0", "±", " ", "↵", " " }
            : new[] { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P",
                      "A", "S", "D", "F", "G", "H", "J", "K", "L", "⌫",
                      "⇧", "Z", "X", "C", "V", "B", "N", "M", ",", ".",
                      " ", " ", "↵", " ", " ", " ", " ", " ", " ", " " };

        int cols = w.IsNumeric ? 4 : 10;
        for (int i = 0; i < cols; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int rows = keys.Length / cols;
        for (int i = 0; i < rows; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < keys.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(keys[i])) continue;
            var keyVal = keys[i];
            var btn = new System.Windows.Controls.Button
            {
                Content = keyVal,
                FontSize = w.IsNumeric ? 14 : 10,
                Margin = new Thickness(1),
                Background = keyVal switch { "⌫" => Brushes.OrangeRed, "↵" => Brushes.LightGreen, "⇧" => Brushes.LightSkyBlue, _ => Brushes.White },
                // Tag 用于运行时识别按键，CommandParameter 存键值
                Tag = "KeyboardKey",
                CommandParameter = keyVal
            };
            if (designMode) btn.IsHitTestVisible = false;
            Grid.SetRow(btn, i / cols);
            Grid.SetColumn(btn, i % cols);
            grid.Children.Add(btn);
        }

        return new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = grid };
    }

    /// <summary>位状态设置——按钮触发位写入</summary>
    internal FrameworkElement RenderBitStateSet(BitStateSetWidget w, bool designMode)
    {
        return SafeDesign(new System.Windows.Controls.Button
        {
            Content = ResolveWidgetText(w.Label, w.LabelKey),
            Background = Brushes.LightGoldenrodYellow,
            FontSize = 12
        }, designMode);
    }

    /// <summary>
    /// 饼图——纯 WPF 自绘（装配见 <see cref="PieChart"/>）。
    /// </summary>
    /// <remarks>
    /// 原实现把扇区**等分**、完全不读变量值（数值大小毫无体现），且用 Viewbox 缩放固定尺寸的几何，
    /// 重画时尺寸与模型对不上；改为按实时值算占比的自绘实现（扇区/标注/图例都在
    /// <see cref="PiePlot"/> 的 <c>OnRender</c> 里，天然可被截图与预览捕获）。
    /// </remarks>
    internal FrameworkElement RenderPieChart(PieChartWidget w, bool designMode = false)
        => PieChart.Create(w, designMode);

    /// <summary>事件列表——ListBox 事件日志</summary>
    /// <summary>事件级别 → 前景刷子映射（设计模式与运行时共用）</summary>
    public static Brush EventLevelBrush(string level) => level switch
    {
        "Error" => Brushes.Red,
        "Warning" => Brushes.Orange,
        "Audit" => Brushes.Cyan,
        _ => Brushes.WhiteSmoke
    };

    /// <summary>
    /// 构建单条事件列式行（时间 + [级别] 消息），设计模式与运行时共用，保证"所见即所得"。
    /// </summary>
    public static FrameworkElement BuildEventRow(string time, string level, string message, double fontSize)
    {
        var dock = new DockPanel
        {
            Margin = new Thickness(4, 1, 4, 1),
            LastChildFill = false
        };

        var timeTb = new TextBlock
        {
            Text = time,
            Width = 70,
            FontSize = fontSize,
            Foreground = Brushes.LightGray,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(timeTb, Dock.Left);
        dock.Children.Add(timeTb);

        var levelTb = new TextBlock
        {
            Text = $"[{level}]",
            Width = 80,
            FontSize = fontSize,
            Foreground = EventLevelBrush(level),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(levelTb, Dock.Left);
        dock.Children.Add(levelTb);

        var msgTb = new TextBlock
        {
            Text = message,
            FontSize = fontSize,
            Foreground = Brushes.WhiteSmoke,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        DockPanel.SetDock(msgTb, Dock.Left);
        dock.Children.Add(msgTb);

        return dock;
    }

    internal FrameworkElement RenderEventDisplay(EventDisplayWidget w)
    {
        var listBox = new System.Windows.Controls.ListBox
        {
            Background = Brushes.Black,
            BorderThickness = new Thickness(0),
            Tag = "EventList"
        };

        // 设计模式：填充示例数据（与运行时 BuildEventRow 共用，保证列式结构一致）
        if (w is not null)
        {
            listBox.Items.Add(BuildEventRow("14:30:01", "Info", "系统启动", 11));
            listBox.Items.Add(BuildEventRow("14:30:05", "Warning", "通讯延时偏高", 11));
            listBox.Items.Add(BuildEventRow("14:30:12", "Error", "设备故障", 11));
        }

        return listBox;
    }

    /// <summary>
    /// 历史趋势——纯 WPF 自绘（装配见 <see cref="HistoryChart"/>）。
    /// </summary>
    /// <remarks>
    /// 原实现用 LiveCharts2 只搭了个空坐标轴（Series 全是 null），既画不出历史曲线，也在任何
    /// <c>RenderTargetBitmap</c> 截图/预览里不可见（见 <see cref="TrendPlot"/> 的说明）。
    /// </remarks>
    internal FrameworkElement RenderHistoricalTrend(HistoricalTrendWidget w, bool designMode = false)
        => HistoryChart.Create(w, designMode);

    // ─── 表格控件 ───

    /// <summary>表格——WPF Grid 动态行列，支持表头/斑马纹/网格线、自定义行列尺寸</summary>
    internal FrameworkElement RenderTable(TableWidget w)
    {
        var rows = Math.Max(1, w.Rows);
        var cols = Math.Max(1, w.Columns);
        var totalRows = w.ShowHeader ? rows + 1 : rows;

        var grid = new Grid();

        // 列定义：优先从 ColumnWidths 列表取值，>0=Pixel，0/未指定=Star
        for (int c = 0; c < cols; c++)
        {
            double colWidth = c < w.ColumnWidths.Count ? w.ColumnWidths[c] : w.DefaultColumnWidth;
            var colDef = colWidth > 0
                ? new ColumnDefinition { Width = new GridLength(colWidth, GridUnitType.Pixel) }
                : new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            grid.ColumnDefinitions.Add(colDef);
        }

        // 行定义：表头行优先用 HeaderHeight，数据行从 RowHeights 列表取值，>0=Pixel，0/未指定=Star
        for (int r = 0; r < totalRows; r++)
        {
            bool isHeader = w.ShowHeader && r == 0;
            double rowHeight;
            if (isHeader && w.HeaderHeight > 0)
            {
                rowHeight = w.HeaderHeight;
            }
            else
            {
                int dataRow = isHeader ? -1 : (w.ShowHeader ? r - 1 : r);
                rowHeight = dataRow >= 0 && dataRow < w.RowHeights.Count ? w.RowHeights[dataRow] : w.DefaultRowHeight;
            }

            var rowDef = rowHeight > 0
                ? new RowDefinition { Height = new GridLength(rowHeight, GridUnitType.Pixel) }
                : new RowDefinition { Height = new GridLength(1, GridUnitType.Star) };
            grid.RowDefinitions.Add(rowDef);
        }

        // 格线色和文字色
        var gridColor = ToMediaColor(w.GridLineColor);
        var fontColor = ToMediaColor(w.FontColor);
        var headerBg = w.HeaderBackground.HasValue
            ? new SolidColorBrush(ToMediaColor(w.HeaderBackground.Value))
            : new SolidColorBrush(Color.FromRgb(68, 114, 196));
        var headerFg = w.HeaderForeground.HasValue
            ? new SolidColorBrush(ToMediaColor(w.HeaderForeground.Value))
            : Brushes.White;
        var altBg = w.AlternatingColor.HasValue
            ? new SolidColorBrush(ToMediaColor(w.AlternatingColor.Value))
            : null;

        var padding = new Thickness(w.CellPadding, w.CellPadding / 2, w.CellPadding, w.CellPadding / 2);

        for (int r = 0; r < totalRows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                bool isHeader = w.ShowHeader && r == 0;
                int dataRow = isHeader ? -1 : (w.ShowHeader ? r - 1 : r);
                int cellIndex = isHeader ? c : (dataRow * cols + c);

                string cellText = "";
                if (isHeader)
                {
                    // 表头文本：优先 HeaderTexts[c]，为空则回退 A, B, C...
                    cellText = c < w.HeaderTexts.Count && !string.IsNullOrEmpty(w.HeaderTexts[c])
                        ? w.HeaderTexts[c]
                        : $"{(char)('A' + c)}";
                }
                else
                {
                    if (cellIndex >= 0 && cellIndex < w.CellTexts.Count)
                        cellText = w.CellTexts[cellIndex];
                }

                var cellBorder = new Border
                {
                    BorderBrush = w.GridLineThickness > 0 ? new SolidColorBrush(gridColor) : null,
                    BorderThickness = new Thickness(
                        c == 0 ? 0 : w.GridLineThickness / 2,                    // 左：最左列由外层 Border 处理
                        r == 0 ? 0 : w.GridLineThickness / 2,                    // 上：首行由外层 Border 处理
                        c == cols - 1 ? 0 : w.GridLineThickness / 2,             // 右：最右列由外层 Border 处理
                        r == totalRows - 1 ? 0 : w.GridLineThickness / 2),       // 下：最下行由外层 Border 处理
                    Background = isHeader ? headerBg
                        : (altBg != null && dataRow % 2 == 0 ? altBg : Brushes.Transparent),
                    Child = new TextBlock
                    {
                        Text = cellText,
                        Foreground = isHeader ? headerFg : new SolidColorBrush(fontColor),
                        FontSize = w.FontSize,
                        FontWeight = isHeader ? FontWeights.Bold : FontWeights.Normal,
                        TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Padding = padding
                    }
                };

                Grid.SetRow(cellBorder, r);
                Grid.SetColumn(cellBorder, c);
                grid.Children.Add(cellBorder);
            }
        }

        // 外层边框（IHasBorder 属性控制外框线）
        var outerBorder = new Border { Child = grid };
        if (w.BackgroundColor.HasValue)
            outerBorder.Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value));
        if (w.BorderBrush.HasValue && w.BorderThickness > 0.001)
        {
            outerBorder.BorderBrush = new SolidColorBrush(ToMediaColor(w.BorderBrush.Value));
            outerBorder.BorderThickness = new Thickness(w.BorderThickness);
        }
        return outerBorder;
    }

    // ─── 样式美化类渲染 ───

    /// <summary>进度条——Bar 形态用 ProgressBar，Ring 形态用 Path 圆环。运行时绑定值动态更新填充比例。</summary>
    internal FrameworkElement RenderProgress(ProgressWidget w, bool designMode)
    {
        if (w.Shape == ProgressShape.Ring)
            return RenderProgressRing(w);

        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var percent = Math.Clamp((w.Value - w.Min) / range * 100, 0, 100);

        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = percent,
            Foreground = new SolidColorBrush(ToMediaColor(w.FillColor)),
            Background = new SolidColorBrush(ToMediaColor(w.TrackColor)),
            Orientation = w.Vertical ? Orientation.Vertical : Orientation.Horizontal,
            BorderThickness = new Thickness(0),
            Tag = "ProgressBar"
        };

        if (!w.ShowText)
            return SafeDesign(bar, designMode);

        var text = new TextBlock
        {
            Text = $"{percent.ToString($"F{w.Decimals}")}%",
            Foreground = new SolidColorBrush(ToMediaColor(w.ForegroundColor)),
            FontSize = w.FontSize > 0 ? w.FontSize : 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Tag = "ProgressText"
        };

        var grid = new Grid { Children = { bar, text } };
        return SafeDesign(grid, designMode);
    }

    /// <summary>进度环——Path ArcSegment 绘制圆环填充</summary>
    internal FrameworkElement RenderProgressRing(ProgressWidget w)
    {
        var size = Math.Min(w.Width, w.Height);
        if (size <= 0) size = 50;
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var percent = Math.Clamp((w.Value - w.Min) / range, 0, 1);
        var r = size / 2 * 0.8;
        var cx = w.Width / 2;
        var cy = w.Height / 2;

        var grid = new Grid();
        // 轨道圆环
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(ToMediaColor(w.TrackColor)),
            StrokeThickness = size * 0.1,
            Width = r * 2,
            Height = r * 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        // 填充弧（从顶部顺时针）
        var startAngle = -90.0;
        var sweep = 360.0 * percent;
        if (sweep > 0.001)
        {
            var fig = new PathFigure { StartPoint = PointOnCircle(cx, cy, r, startAngle) };
            fig.Segments.Add(new ArcSegment(PointOnCircle(cx, cy, r, startAngle + sweep),
                new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, false));
            var geom = new PathGeometry();
            geom.Figures.Add(fig);
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geom,
                Stroke = new SolidColorBrush(ToMediaColor(w.FillColor)),
                StrokeThickness = size * 0.1,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Tag = "ProgressRingArc"
            });
        }

        if (w.ShowText)
        {
            grid.Children.Add(new TextBlock
            {
                Text = $"{(percent * 100).ToString($"F{w.Decimals}")}%",
                Foreground = new SolidColorBrush(ToMediaColor(w.ForegroundColor)),
                FontSize = w.FontSize > 0 ? w.FontSize : 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Tag = "ProgressText"
            });
        }

        return grid;
    }

    private static Point PointOnCircle(double cx, double cy, double r, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180;
        return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }

    /// <summary>步骤条——序号圆点 + 连接线，当前步骤高亮。</summary>
    internal FrameworkElement RenderStep(StepWidget w)
    {
        var count = Math.Max(1, w.StepCount);
        var labels = w.Labels.Split('|', StringSplitOptions.RemoveEmptyEntries);

        var grid = new Grid();
        for (int i = 0; i < count; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < count; i++)
        {
            bool active = (i + 1) <= w.CurrentStep;
            var color = active ? ToMediaColor(w.ActiveColor) : ToMediaColor(w.InactiveColor);
            var col = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            // 圆点
            col.Children.Add(new Ellipse
            {
                Width = 24,
                Height = 24,
                Fill = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            // 序号
            col.Children.Add(new TextBlock
            {
                Text = (i + 1).ToString(),
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -24, 0, 0)
            });
            // 标签
            var label = i < labels.Length ? labels[i] : (i + 1).ToString();
            col.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(ToMediaColor(w.ForegroundColor)),
                FontSize = w.FontSize > 0 ? w.FontSize : 12,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }

        // 连接线（圆点之间）
        for (int i = 0; i < count - 1; i++)
        {
            bool active = (i + 1) < w.CurrentStep;
            var line = new Border
            {
                Height = 3,
                Background = new SolidColorBrush(active ? ToMediaColor(w.ActiveColor) : ToMediaColor(w.InactiveColor)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24, -12, 24, 0)
            };
            Grid.SetColumn(line, i);
            Grid.SetColumnSpan(line, 2);
            grid.Children.Add(line);
        }

        return new Border { Child = grid };
    }

    /// <summary>圆角面板——可选标题栏 + 圆角 + 渐变背景 + 阴影的容器。</summary>
    internal FrameworkElement RenderPanel(PanelWidget w, bool designMode)
    {
        var grid = new Grid();
        var titleHeight = w.TitleHeight > 0 ? w.TitleHeight : 28;

        // 阴影（绘制在面板底部，略微偏移）
        if (w.ShowShadow)
        {
            grid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(w.BorderRadius),
                Background = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
                Margin = new Thickness(3, 3, -3, -3),
                IsHitTestVisible = false
            });
        }

        // 面板主体
        var body = new Border { CornerRadius = new CornerRadius(w.BorderRadius) };
        if (w.UseGradient)
        {
            var start = w.BackgroundColor ?? ColorArgb.White;
            body.Background = new LinearGradientBrush(ToMediaColor(start), ToMediaColor(w.GradientEndColor), 90);
        }
        else if (w.BackgroundColor.HasValue)
        {
            body.Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor.Value));
        }
        grid.Children.Add(body);

        // 标题栏 + 内容
        var hasTitle = !string.IsNullOrEmpty(w.Title) || !string.IsNullOrWhiteSpace(w.TitleKey);
        var contentGrid = new Grid();
        if (hasTitle)
        {
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(titleHeight) });
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var titleBg = w.TitleBackground ?? w.BackgroundColor;
            var titleBorder = new Border
            {
                Background = titleBg.HasValue ? new SolidColorBrush(ToMediaColor(titleBg.Value)) : Brushes.Transparent,
                CornerRadius = new CornerRadius(w.BorderRadius, w.BorderRadius, 0, 0),
                Child = new TextBlock
                {
                    Text = ResolveWidgetText(w.Title, w.TitleKey),
                    Foreground = new SolidColorBrush(ToMediaColor(w.ForegroundColor)),
                    FontSize = w.FontSize > 0 ? w.FontSize : 14,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 10, 0),
                    TextAlignment = w.TextAlignment switch
                    {
                        WidgetTextAlignment.Left => TextAlignment.Left,
                        WidgetTextAlignment.Center => TextAlignment.Center,
                        WidgetTextAlignment.Right => TextAlignment.Right,
                        _ => TextAlignment.Left
                    }
                }
            };
            Grid.SetRow(titleBorder, 0);
            contentGrid.Children.Add(titleBorder);
        }
        body.Child = contentGrid;

        return SafeDesign(grid, designMode);
    }

    // ─── 数据显示扩展渲染 ───

    /// <summary>LED 数码管——七段显示，段亮/灭颜色可配置。</summary>
    internal FrameworkElement RenderLed(LedWidget w)
    {
        var digits = Math.Max(1, w.Digits);
        var text = FormatLedText(w.Value, digits, w.Decimals);
        var onBrush = new SolidColorBrush(ToMediaColor(w.OnColor));
        var offBrush = new SolidColorBrush(ToMediaColor(w.OffColor));

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor)),
            Tag = "LedPanel"
        };

        PopulateLedPanel(panel, text, w.SegmentRatio, onBrush, offBrush);

        return new Border
        {
            Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Child = new Viewbox { Child = panel }
        };
    }

    /// <summary>
    /// 按格式化后的文本更新 LED 七段数码管。运行时由 TagCache 驱动调用。
    /// 逐位复用：位数不变时只重画内容确实变化的位，全都没变则直接返回——
    /// 原先每个刷新周期都清空全部子元素重建，白耗 CPU 与 GC。
    /// </summary>
    public static void PopulateLedPanel(StackPanel panel, string text, double segmentRatio, Brush onBrush, Brush offBrush)
    {
        if (text.Length == panel.Children.Count)
        {
            bool anyChanged = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (!string.Equals(GetLedCellChar(panel.Children[i]), text[i].ToString(), StringComparison.Ordinal))
                {
                    anyChanged = true;
                    break;
                }
            }
            if (!anyChanged) return;

            for (int i = 0; i < text.Length; i++)
            {
                if (string.Equals(GetLedCellChar(panel.Children[i]), text[i].ToString(), StringComparison.Ordinal))
                    continue; // 该位没变，保留原视觉元素
                panel.Children[i] = CreateLedCell(text[i], segmentRatio, onBrush, offBrush);
            }
            return;
        }

        panel.Children.Clear();
        foreach (var ch in text)
            panel.Children.Add(CreateLedCell(ch, segmentRatio, onBrush, offBrush));
    }

    /// <summary>读取某个 LED 位上记录的字符（未标记则返回 null）</summary>
    private static string? GetLedCellChar(UIElement element) => (element as FrameworkElement)?.Tag as string;

    /// <summary>创建一个 LED 位（数字或小数点占位），并记录其字符供逐位复用判断</summary>
    private static FrameworkElement CreateLedCell(char ch, double segmentRatio, Brush onBrush, Brush offBrush)
    {
        var cell = ch == '.'
            ? DrawLedSegment(false, false, onBrush, offBrush) // 小数点占位
            : DrawLedDigit(ch, segmentRatio, onBrush, offBrush);
        cell.Tag = ch.ToString();
        return cell;
    }

    public static string FormatLedText(double value, int digits, int decimals)
    {
        var fmt = decimals > 0 ? $"F{decimals}" : "F0";
        var s = value.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
        // 补齐前导空格到总位数（含小数点和小数位）
        var intDigits = digits;
        var parts = s.Split('.');
        var totalLen = intDigits + (decimals > 0 ? 1 + decimals : 0);
        if (s.Length < totalLen)
            s = s.PadLeft(totalLen, ' ');
        return s;
    }

    /// <summary>绘制单个七段数字（简化为点阵近似：用 Path 绘制 7 段）。</summary>
    private static FrameworkElement DrawLedDigit(char ch, double ratio, Brush on, Brush off)
    {
        // 段位图：a,b,c,d,e,f,g（标准七段布局）
        bool[] segs = ch switch
        {
            '0' => new[] { true, true, true, true, true, true, false },
            '1' => new[] { false, true, true, false, false, false, false },
            '2' => new[] { true, true, false, true, true, false, true },
            '3' => new[] { true, true, true, true, false, false, true },
            '4' => new[] { false, true, true, false, false, true, true },
            '5' => new[] { true, false, true, true, false, true, true },
            '6' => new[] { true, false, true, true, true, true, true },
            '7' => new[] { true, true, true, false, false, false, false },
            '8' => new[] { true, true, true, true, true, true, true },
            '9' => new[] { true, true, true, true, false, true, true },
            '-' => new[] { false, false, false, false, false, false, true },
            ' ' => new[] { false, false, false, false, false, false, false },
            _ => new[] { false, false, false, false, false, false, false },
        };

        const double W = 24, H = 40, T = 6; // 段厚度
        var canvas = new Canvas { Width = W, Height = H, Margin = new Thickness(2) };

        // 各段坐标（外接矩形内的标准七段布局）
        // a: 顶 (x, y)  (6,2)-(18,2)
        // b: 右上 (20,6)-(20,18)
        // c: 右下 (20,22)-(20,34)
        // d: 底 (6,38)-(18,38)
        // e: 左下 (4,22)-(4,34)
        // f: 左上 (4,6)-(4,18)
        // g: 中 (6,20)-(18,20)
        DrawSegment(canvas, 6, 2, 18, 2, T, segs[0], on, off);       // a
        DrawSegment(canvas, 20, 6, 20, 18, T, segs[1], on, off);      // b
        DrawSegment(canvas, 20, 22, 20, 34, T, segs[2], on, off);     // c
        DrawSegment(canvas, 6, 38, 18, 38, T, segs[3], on, off);      // d
        DrawSegment(canvas, 4, 22, 4, 34, T, segs[4], on, off);       // e
        DrawSegment(canvas, 4, 6, 4, 18, T, segs[5], on, off);        // f
        DrawSegment(canvas, 6, 20, 18, 20, T, segs[6], on, off);      // g

        return canvas;
    }

    /// <summary>绘制一段（连接两点，粗线带圆角端点）。</summary>
    private static void DrawSegment(Canvas canvas, double x1, double y1, double x2, double y2,
        double thickness, bool lit, Brush on, Brush off)
    {
        var line = new Line
        {
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
            Stroke = lit ? on : off,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(line);
    }

    /// <summary>小数点占位元素。</summary>
    private static FrameworkElement DrawLedSegment(bool a, bool b, Brush on, Brush off)
        => new Border { Width = 6, Height = 40 };

    /// <summary>波形图——设计态绘制预览波形，运行时由 TagCache 驱动刷新。</summary>
    internal FrameworkElement RenderWave(WaveWidget w)
    {
        var canvas = new Canvas
        {
            Background = Brushes.White,
            Tag = "WaveCanvas"
        };

        // 网格
        if (w.ShowGrid)
        {
            var gridBrush = new SolidColorBrush(ToMediaColor(w.GridColor));
            for (int i = 1; i < 4; i++)
            {
                var y = w.Height * i / 4.0;
                canvas.Children.Add(new Line
                {
                    X1 = 0, Y1 = y, X2 = w.Width, Y2 = y,
                    Stroke = gridBrush, StrokeThickness = 0.5
                });
            }
        }

        // 设计态预览波形
        var line = new Polyline
        {
            Stroke = new SolidColorBrush(ToMediaColor(w.LineColor)),
            StrokeThickness = w.Thickness,
            Tag = "WaveLine"
        };
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        for (int i = 0; i < w.SampleCount; i++)
        {
            double t = (double)i / Math.Max(w.SampleCount - 1, 1);
            double val = w.PreviewShape switch
            {
                "Triangle" => TriangleWave(t),
                "Flat" => 0.5,
                _ => Math.Sin(t * Math.PI * 4) * 0.5 + 0.5
            };
            var y = w.Height - val * w.Height;
            line.Points.Add(new Point(t * w.Width, y));
        }
        canvas.Children.Add(line);

        return new Border { Child = canvas, Background = Brushes.White };
    }

    private static double TriangleWave(double t) => t < 0.5 ? t * 2 : (1 - t) * 2;

    // ─── 工业设备类渲染 ───

    /// <summary>鼓风机——蜗壳（三层同心圈）+ 切向出口（可换向）+ 机座 + 叶轮旋转动画。</summary>
    internal FrameworkElement RenderBlower(BlowerWidget w, bool designMode)
    {
        var width = Math.Max(w.Width, 40);
        var height = Math.Max(w.Height, 40);
        // 有文字时给底部留位（否则机座与文字同色叠加，文字等于看不见）
        var m = Math.Min(width, height) * (w.ShowText && !string.IsNullOrEmpty(w.Text) ? 0.86 : 1.0);
        var cx = width / 2;
        var cy = m / 2;

        var bodyBrush = new SolidColorBrush(ToMediaColor(w.BodyColor));
        var metalBrush = new SolidColorBrush(ToMediaColor(w.BladeColor));
        var innerBrush = new SolidColorBrush(Color.FromArgb(255, 245, 245, 245));

        var canvas = new Canvas { Width = width, Height = height };
        var ductW = m * 0.29;                            // 出口管宽
        var ductLen = m * 0.49;

        // 出口管 + 法兰（切向出口：位于中心偏一侧，与参考库一致）
        var (duct, flange) = w.OutletDirection switch
        {
            OutletDirection.Down => (
                new Rect(cx + m * 0.06, cy, ductW, ductLen),
                new Rect(cx + m * 0.06 - m * 0.02, cy + ductLen - m * 0.04, ductW + m * 0.05, m * 0.03)),
            OutletDirection.Left => (
                new Rect(cx - ductLen, cy - m * 0.35, ductLen, ductW),
                new Rect(cx - ductLen - m * 0.02, cy - m * 0.35 - m * 0.02, m * 0.03, ductW + m * 0.05)),
            OutletDirection.Right => (
                new Rect(cx, cy - m * 0.35, ductLen, ductW),
                new Rect(cx + ductLen - m * 0.01, cy - m * 0.35 - m * 0.02, m * 0.03, ductW + m * 0.05)),
            _ => (
                new Rect(cx + m * 0.06, cy - ductLen, ductW, ductLen),
                new Rect(cx + m * 0.06 - m * 0.02, cy - ductLen - m * 0.01, ductW + m * 0.05, m * 0.03)),
        };
        canvas.Children.Add(new Rectangle { Width = duct.Width, Height = duct.Height, Fill = metalBrush, RadiusX = m * 0.01, RadiusY = m * 0.01 });
        Canvas.SetLeft(canvas.Children[^1], duct.X);
        Canvas.SetTop(canvas.Children[^1], duct.Y);
        canvas.Children.Add(new Rectangle { Width = flange.Width, Height = flange.Height, Fill = metalBrush });
        Canvas.SetLeft(canvas.Children[^1], flange.X);
        Canvas.SetTop(canvas.Children[^1], flange.Y);

        // 机座（出口朝下时省略，与参考库一致：下方被出口管占用）
        if (w.OutletDirection != OutletDirection.Down)
        {
            var stand = new Rectangle { Width = m * 0.5, Height = m * 0.49, Fill = metalBrush, RadiusX = m * 0.02, RadiusY = m * 0.02 };
            Canvas.SetLeft(stand, cx - m * 0.25);
            Canvas.SetTop(stand, cy);
            canvas.Children.Add(stand);

            var baseBar = new Rectangle { Width = m * 0.6, Height = m * 0.03, Fill = metalBrush };
            Canvas.SetLeft(baseBar, cx - m * 0.3);
            Canvas.SetTop(baseBar, cy + m * 0.46);
            canvas.Children.Add(baseBar);
        }

        // 蜗壳：外圈（机体色）→ 中间圈（金属色描边）→ 内圈（浅色）
        foreach (var (d, fill, stroke) in new[]
        {
            (m * 0.70, bodyBrush, (Brush)metalBrush),
            (m * 0.56, innerBrush, metalBrush),
            (m * 0.42, bodyBrush, metalBrush),
        })
        {
            var ring = new Ellipse { Width = d, Height = d, Fill = fill, Stroke = stroke, StrokeThickness = Math.Max(1, m * 0.012) };
            Canvas.SetLeft(ring, cx - d / 2);
            Canvas.SetTop(ring, cy - d / 2);
            canvas.Children.Add(ring);
        }

        // 叶轮（绕轮毂均布，运行时整体旋转）
        var panelD = m * 0.38;
        var bladeW = panelD * 0.26;
        var bladeH = panelD * 0.46;
        var bladePanel = new Canvas
        {
            Width = panelD,
            Height = panelD,
            RenderTransform = new RotateTransform(0, panelD / 2, panelD / 2),
            Tag = "BlowerBlades"
        };
        var bladeBrush = metalBrush;
        var count = Math.Max(2, w.BladeCount);
        for (int i = 0; i < count; i++)
        {
            var blade = new Ellipse
            {
                Width = bladeW,
                Height = bladeH,
                Fill = bladeBrush,
                RenderTransform = new RotateTransform(360.0 * i / count, bladeW / 2, bladeH)
            };
            Canvas.SetLeft(blade, panelD / 2 - bladeW / 2);
            Canvas.SetTop(blade, panelD / 2 - bladeH);
            bladePanel.Children.Add(blade);
        }
        Canvas.SetLeft(bladePanel, cx - panelD / 2);
        Canvas.SetTop(bladePanel, cy - panelD / 2);
        canvas.Children.Add(bladePanel);

        // 轮毂
        var hub = new Ellipse { Width = m * 0.16, Height = m * 0.16, Fill = innerBrush, Stroke = metalBrush, StrokeThickness = Math.Max(1, m * 0.01) };
        Canvas.SetLeft(hub, cx - m * 0.08);
        Canvas.SetTop(hub, cy - m * 0.08);
        canvas.Children.Add(hub);

        var root = new Grid();
        root.Children.Add(canvas);

        if (w.ShowText && !string.IsNullOrEmpty(w.Text))
        {
            root.Children.Add(new TextBlock
            {
                Text = w.Text,
                Foreground = metalBrush,
                FontSize = Math.Max(10, m * 0.1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Tag = "BlowerText"
            });
        }

        return SafeDesign(root, designMode);
    }

    /// <summary>
    /// 传送带——皮带环（内外双轮廓 + 半透明带面）+ 端部轮（空心圈 + 粗斜十字）+ 沿环路滚动的带筋。
    /// 观感对齐 HslControls 传送带：带是"有厚度的环"，静止只见双轮廓，运行时带筋沿整条环路滚动。
    /// </summary>
    internal FrameworkElement RenderConveyor(ConveyorWidget w, bool designMode)
    {
        var width = Math.Max(w.Width, 40);
        var height = Math.Max(w.Height, 24);

        var beltColor = ToMediaColor(w.BeltColor);
        var beltBrush = new SolidColorBrush(beltColor);
        var bandBrush = new SolidColorBrush(Color.FromArgb(120, beltColor.R, beltColor.G, beltColor.B));
        var markBrush = new SolidColorBrush(ToMediaColor(w.RollerColor));

        const double BandRatio = 0.22;                        // 带厚 = 0.22 × 轮半径（薄带，接近参考库观感）
        var margin = Math.Max(2, height * 0.06);
        var wheelR = Math.Max(4, (height / 2 - margin) / (1 + BandRatio));
        var bandT = wheelR * BandRatio;
        var rimR = wheelR + bandT;                            // 带外缘半径
        var outline = Math.Max(1.2, wheelR * 0.085);

        // 两端轮心：水平同高；上/下坡对角布置后整体按坡向旋转
        // 端距按"带外缘"留边（rimR），否则带环会溢出控件边界被裁
        Point a, b;
        switch (w.Style)
        {
            case ConveyorStyle.Upslope:
                a = new Point(margin + rimR, height - margin - rimR);
                b = new Point(width - margin - rimR, margin + rimR);
                break;
            case ConveyorStyle.Downslope:
                a = new Point(margin + rimR, margin + rimR);
                b = new Point(width - margin - rimR, height - margin - rimR);
                break;
            default:
                a = new Point(margin + rimR, height / 2);
                b = new Point(width - margin - rimR, height / 2);
                break;
        }

        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        var angle = Math.Atan2(dy, dx) * 180 / Math.PI;

        // 局部坐标：长度 = 轮心距 + 两个带外缘半径，高度 = 带外缘直径
        var groupW = len + rimR * 2;
        var groupH = rimR * 2;
        var cy = groupH / 2;
        var cxL = rimR;                       // 左轮心（内/外轮廓与轮共用，保证带厚在端部也均匀）
        var cxR = groupW - rimR;              // 右轮心
        var group = new Canvas
        {
            Width = groupW,
            Height = groupH,
            RenderTransform = new RotateTransform(angle, groupW / 2, groupH / 2)
        };

        // 带面：外轮廓 + 内轮廓（偶奇填充 = 有厚度的环）；两条轮廓共用轮心，端部才是同心圆弧
        var band = new PathGeometry { FillRule = FillRule.EvenOdd };
        band.Figures.Add(CapsuleFigure(cxL, cxR, cy, rimR));
        band.Figures.Add(CapsuleFigure(cxL, cxR, cy, wheelR));
        group.Children.Add(new Path
        {
            Data = band,
            Fill = bandBrush,
            Stroke = beltBrush,
            StrokeThickness = outline,
            Tag = "ConveyorBelt"
        });

        // 带筋（流动）：沿带面中线的粗虚线，筋与筋之间露出带面；运行时滚动 StrokeDashOffset
        group.Children.Add(new Path
        {
            Data = new PathGeometry(new[] { CapsuleFigure(cxL, cxR, cy, wheelR + bandT / 2) }),
            Stroke = markBrush,
            StrokeThickness = bandT * 0.95,
            StrokeDashArray = new DoubleCollection { 1.0, 1.9 },   // 段短、间隔约为段长的两倍
            StrokeStartLineCap = PenLineCap.Flat,
            StrokeEndLineCap = PenLineCap.Flat,
            Tag = "ConveyorBeltDash"
        });

        // 端部轮：可见轮圈 + 小斜十字（轮圈落在带环内沿上，与皮带同心）
        AddPulley(group, cxL, cy, wheelR, markBrush, "ConveyorPulleyL");
        AddPulley(group, cxR, cy, wheelR, markBrush, "ConveyorPulleyR");

        var canvas = new Canvas { Width = width, Height = height };
        Canvas.SetLeft(group, (a.X + b.X) / 2 - groupW / 2);
        Canvas.SetTop(group, (a.Y + b.Y) / 2 - groupH / 2);
        canvas.Children.Add(group);

        var root = new Grid();
        root.Children.Add(canvas);

        // 中央文字（画在带面中间；用强调色保证在半透明带面上可读）
        if (w.ShowText && !string.IsNullOrEmpty(w.Text))
        {
            root.Children.Add(new TextBlock
            {
                Text = w.Text,
                Foreground = markBrush,
                FontSize = Math.Max(10, wheelR * 0.5),
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Tag = "ConveyorText"
            });
        }

        return SafeDesign(root, designMode);
    }

    /// <summary>
    /// 胶囊环的一条闭合路径：上下两条切线（跨两端轮心）+ 端部两个半圆（半径 = radius，圆心固定在两端轮心）。
    /// 内外轮廓共用轮心，端部才是同心圆弧——带厚沿整条环均匀。
    /// </summary>
    private static PathFigure CapsuleFigure(double leftCx, double rightCx, double cy, double radius)
    {
        var figure = new PathFigure { StartPoint = new Point(leftCx, cy - radius), IsClosed = true, IsFilled = false };
        figure.Segments.Add(new LineSegment(new Point(rightCx, cy - radius), true));
        figure.Segments.Add(new ArcSegment(new Point(rightCx, cy + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(new Point(leftCx, cy + radius), true));
        figure.Segments.Add(new ArcSegment(new Point(leftCx, cy - radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
        return figure;
    }

    /// <summary>
    /// 切换开关——带质感外沿的表盘 + 铺满直径的闸刀（含状态色手柄）+ 表盘外侧的两态文字。
    /// 参照旋钮选择开关：指针/闸刀指向当前位，位置标签固定在盘外（断开在左、合上在右），两态相差 2×TiltAngle。
    /// 渲染为 Button 以承载点击切换（运行时给 Button 挂 Click 写回绑定变量）。
    /// </summary>
    internal FrameworkElement RenderKnifeSwitch(KnifeSwitchWidget w, bool designMode)
    {
        var width = Math.Max(w.Width, 40);
        var height = Math.Max(w.Height, 40);
        var min = Math.Min(width, height);

        var plateColor = ToMediaColor(w.PlateColor);
        var knobColor = ToMediaColor(w.LeverColor);
        var stateColor = ToMediaColor(w.IsOn ? w.OnColor : w.OffColor);

        var d = min * 0.62;
        var r = d / 2;
        var cx = width / 2;
        var cy = height / 2;

        var canvas = new Canvas { Width = width, Height = height };

        // ① 表盘外沿：金属倒角——上亮下暗的竖向渐变 + 深色外描边 + 顶缘一道高光弧
        var bezel = new Ellipse
        {
            Width = d,
            Height = d,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Shade(plateColor, 75), 0),
                    new GradientStop(Shade(plateColor, 15), 0.42),
                    new GradientStop(Shade(plateColor, -70), 1)
                }
            },
            Stroke = new SolidColorBrush(Shade(plateColor, -110)),
            StrokeThickness = Math.Max(1.5, r * 0.05)
        };
        Canvas.SetLeft(bezel, cx - r);
        Canvas.SetTop(bezel, cy - r);
        canvas.Children.Add(bezel);
        canvas.Children.Add(HighlightArc(cx, cy, r * 0.93, 205, 335, Color.FromArgb(170, 255, 255, 255), Math.Max(1.5, r * 0.07)));

        // ② 内凹暗缝：盘面与表盘之间的阴影圈
        var gapD = d * 0.86;
        var gap = new Ellipse
        {
            Width = gapD,
            Height = gapD,
            Stroke = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
            StrokeThickness = Math.Max(1.5, r * 0.07)
        };
        Canvas.SetLeft(gap, cx - gapD / 2);
        Canvas.SetTop(gap, cy - gapD / 2);
        canvas.Children.Add(gap);

        // ③ 旋钮盘面：玻璃感——径向渐变（高光点偏左上）+ 上缘反光弧
        var faceD = d * 0.78;
        var face = new Ellipse
        {
            Width = faceD,
            Height = faceD,
            Fill = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.36, 0.3),
                RadiusX = 0.78,
                RadiusY = 0.78,
                GradientStops =
                {
                    new GradientStop(Shade(knobColor, 80), 0),
                    new GradientStop(Shade(knobColor, 20), 0.45),
                    new GradientStop(Shade(knobColor, -12), 1)
                }
            },
            Stroke = new SolidColorBrush(Shade(knobColor, -30)),
            StrokeThickness = 1
        };
        Canvas.SetLeft(face, cx - faceD / 2);
        Canvas.SetTop(face, cy - faceD / 2);
        canvas.Children.Add(face);
        canvas.Children.Add(HighlightArc(cx, cy, faceD / 2 * 0.88, 210, 330, Color.FromArgb(90, 255, 255, 255), Math.Max(1.2, r * 0.06)));

        // ④ 闸刀：铺满盘面直径的尖头刀身（上亮下暗给厚度）+ 状态色手柄，运行时整体按当前位旋转
        // （旋转中心用 RotateTransform 的 CenterX/CenterY，不要再叠加 RenderTransformOrigin）
        var bladeLen = faceD * 1.0;
        var bladeW = Math.Max(7, r * 0.36);
        var blade = new Canvas
        {
            Width = bladeLen,
            Height = bladeW,
            RenderTransform = new RotateTransform(w.LeverAngle(w.IsOn), bladeLen / 2, bladeW / 2),
            Tag = "KnifePointer"
        };
        var bladeBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Shade(knobColor, 190), 0),
                new GradientStop(Shade(knobColor, 120), 0.5),
                new GradientStop(Shade(knobColor, 70), 1)
            }
        };
        var body = new Border
        {
            Width = bladeLen - bladeW * 0.75,
            Height = bladeW,
            Background = bladeBrush,
            CornerRadius = new CornerRadius(bladeW / 2)
        };
        Canvas.SetLeft(body, 0);
        Canvas.SetTop(body, 0);
        blade.Children.Add(body);

        // 尖端：指向当前位的箭头
        blade.Children.Add(new Polygon
        {
            Points = new PointCollection
            {
                new Point(bladeLen - bladeW * 1.15, 0),
                new Point(bladeLen, bladeW / 2),
                new Point(bladeLen - bladeW * 1.15, bladeW),
                new Point(bladeLen - bladeW * 0.45, bladeW / 2)
            },
            Fill = bladeBrush
        });

        var gripW = bladeLen * 0.18;
        var gripH = bladeW * 0.6;
        var grip = new Border
        {
            Width = gripW,
            Height = gripH,
            Background = new SolidColorBrush(stateColor),
            CornerRadius = new CornerRadius(gripH / 2),
            Tag = "KnifeGrip"
        };
        Canvas.SetLeft(grip, bladeLen * 0.62);
        Canvas.SetTop(grip, (bladeW - gripH) / 2);
        blade.Children.Add(grip);

        Canvas.SetLeft(blade, cx - bladeLen / 2);
        Canvas.SetTop(blade, cy - bladeW / 2);
        canvas.Children.Add(blade);

        // ⑤ 中心螺钉：压在闸刀之上（同时遮住刀身中缝）
        var screwD = r * 0.26;
        var screw = new Ellipse
        {
            Width = screwD,
            Height = screwD,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Shade(plateColor, 95), 0),
                    new GradientStop(Shade(plateColor, -55), 1)
                }
            },
            Stroke = new SolidColorBrush(Shade(plateColor, -100)),
            StrokeThickness = 1
        };
        Canvas.SetLeft(screw, cx - screwD / 2);
        Canvas.SetTop(screw, cy - screwD / 2);
        canvas.Children.Add(screw);

        // 两侧状态文字放在表盘**外面**（断开在左、合上在右），水平显示，激活亮/非激活暗
        if (w.ShowText)
        {
            AddDialLabel(canvas, "KnifeTextOff", w.OffText, !w.IsOn, w.LeverAngle(false), w.OffColor, stateColor, cx, cy, r, min);
            AddDialLabel(canvas, "KnifeTextOn", w.OnText, w.IsOn, w.LeverAngle(true), w.OnColor, stateColor, cx, cy, r, min);
        }

        var root = new Grid();
        root.Children.Add(canvas);

        // 用 Button 承载点击（运行时给 Button 挂 Click），但必须压掉主题的隐式 Button 样式——
        // 否则圆盘周围会露出主题底色/圆角边框/聚焦蓝框。本地 Style + 只含 ContentPresenter 的模板 = 纯内容。
        var button = new System.Windows.Controls.Button
        {
            Content = root,
            Focusable = false,
            IsTabStop = false,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        button.Style = new Style(typeof(System.Windows.Controls.Button))
        {
            Setters =
            {
                new Setter(Control.BackgroundProperty, Brushes.Transparent),
                new Setter(Control.BorderThicknessProperty, new Thickness(0)),
                new Setter(Control.PaddingProperty, new Thickness(0)),
                new Setter(
                    Control.TemplateProperty,
                    new ControlTemplate(typeof(System.Windows.Controls.Button))
                    {
                        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
                    })
            }
        };

        return SafeDesign(button, designMode);
    }

    /// <summary>颜色明暗微调（正数变亮、负数变暗），用于表盘外沿/盘面的层次。</summary>
    private static Color Shade(Color c, int delta) => Color.FromArgb(
        c.A,
        (byte)Math.Clamp(c.R + delta, 0, 255),
        (byte)Math.Clamp(c.G + delta, 0, 255),
        (byte)Math.Clamp(c.B + delta, 0, 255));

    /// <summary>表盘上的一道高光弧（startDeg→endDeg，顺时针；WPF 里 0°=右、90°=下，正上方是 270°）。</summary>
    private static Path HighlightArc(double cx, double cy, double radius, double startDeg, double endDeg, Color color, double thickness)
    {
        Point P(double deg) => new(
            cx + radius * Math.Cos(deg * Math.PI / 180),
            cy + radius * Math.Sin(deg * Math.PI / 180));

        var figure = new PathFigure { StartPoint = P(startDeg), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(
            P(endDeg), new Size(radius, radius), 0, Math.Abs(endDeg - startDeg) > 180, SweepDirection.Clockwise, true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new Path
        {
            Data = geometry,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
    }

    /// <summary>表盘外的状态文字：位于闸刀指向的一侧，水平显示；激活态用状态色并加粗，非激活态灰。</summary>
    private static void AddDialLabel(
        Canvas canvas, string tag, string text, bool active, double angleDeg,
        ColorArgb ownColor, Color otherStateColor, double cx, double cy, double r, double min)
    {
        if (string.IsNullOrEmpty(text)) return;

        var labelW = min * 0.28;
        var rad = angleDeg * Math.PI / 180;
        var label = new TextBlock
        {
            Text = text,
            Foreground = active
                ? new SolidColorBrush(ToMediaColor(ownColor))
                : new SolidColorBrush(Color.FromArgb(255, 158, 158, 158)),
            FontSize = Math.Max(9, min * 0.12),
            FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
            Width = labelW,
            Tag = tag
        };
        Canvas.SetLeft(label, cx + Math.Cos(rad) * (r + min * 0.16) - labelW / 2);
        Canvas.SetTop(label, cy + Math.Sin(rad) * (r + min * 0.16) - min * 0.11);
        canvas.Children.Add(label);
    }

    /// <summary>端部轮：可见轮圈 + 小斜十字（旋转中心在轮心，运行时按线速度驱动）。</summary>
    private static void AddPulley(Canvas parent, double cx, double cy, double r, Brush accent, string tag)
    {
        var pulley = new Canvas
        {
            Width = r * 2,
            Height = r * 2,
            // 旋转中心走 RotateTransform 的 CenterX/CenterY；不要再设 RenderTransformOrigin（双重定心会甩偏）
            RenderTransform = new RotateTransform(0, r, r),
            Tag = tag
        };

        pulley.Children.Add(new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            Stroke = accent,
            StrokeThickness = Math.Max(1.2, r * 0.1)
        });

        // 斜十字：收在轮圈内（臂长取半径的 0.42 倍），转动时肉眼可辨又不喧宾夺主
        var d = r * 0.42;
        var cross = Math.Max(1.3, r * 0.12);
        pulley.Children.Add(new Line { X1 = r - d, Y1 = r - d, X2 = r + d, Y2 = r + d, Stroke = accent, StrokeThickness = cross });
        pulley.Children.Add(new Line { X1 = r - d, Y1 = r + d, X2 = r + d, Y2 = r - d, Stroke = accent, StrokeThickness = cross });

        Canvas.SetLeft(pulley, cx - r);
        Canvas.SetTop(pulley, cy - r);
        parent.Children.Add(pulley);
    }

    /// <summary>瓶子/液罐——液位填充显示（数值绑定）。</summary>
    internal FrameworkElement RenderBottle(BottleWidget w)
    {
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((w.Value - w.Min) / range, 0, 1);
        var grid = new Grid();

        // 容器（圆角矩形）
        grid.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(ToMediaColor(w.BodyColor)),
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent
        });

        // 液位填充（从底部向上）
        var liquid = new Border
        {
            Background = new SolidColorBrush(ToMediaColor(w.LiquidColor)),
            CornerRadius = new CornerRadius(0, 0, 7, 7),
            VerticalAlignment = VerticalAlignment.Bottom,
            Height = w.Height * level,
            Margin = new Thickness(3),
            Tag = "BottleLiquid"
        };
        grid.Children.Add(liquid);

        // 数值文本：垫一层半透明底，空罐（白底白字）时也读得出来
        if (w.ShowText)
        {
            grid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = w.Value.ToString("F0"),
                    Foreground = Brushes.White,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Tag = "BottleText"
                }
            });
        }

        return grid;
    }

    /// <summary>温度计——经典玻璃管 + 圆球泡 + 右侧刻度 + 渐变液柱 + 高光（数值绑定）。</summary>
    internal FrameworkElement RenderThermometer(ThermometerWidget w)
    {
        const double MIN_W = 40, MIN_H = 80;
        var width = Math.Max(w.Width, MIN_W);
        var height = Math.Max(w.Height, MIN_H);

        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((w.Value - w.Min) / range, 0, 1);

        // 单 Canvas 全幅布局：管泡与刻度共用 x 坐标系
        var canvas = new Canvas
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ClipToBounds = true   // 防止右侧刻度/标签溢出控件压住相邻控件（P2-8）
        };

        // 几何参数（与运行时刷新共用 ThermometerGeometry，保证设计/运行一致）
        var g = ThermometerGeometry.Compute(width, height, w.Min, w.Max);
        var tubeW = g.TubeW;
        var tubeOuterW = g.TubeOuterW;
        var bulbR = g.BulbR;
        var bulbD = g.BulbD;
        var topPad = g.TopPad;
        var botPad = g.BotPad;
        var tubeAvailH = g.TubeAvailH;
        var tubeTop = g.TubeTop;
        var tubeBottom = g.TubeBottom;
        var tubeCenterX = g.TubeCenterX;
        var tubeLeft = g.TubeLeft;
        var tubeRight = g.TubeRight;

        var scaleColor = ToMediaColor(w.ScaleColor);
        var scaleBrush = new SolidColorBrush(scaleColor);
        var glassFill = new SolidColorBrush(Color.FromArgb(230, 250, 252, 255)); // 浅蓝白玻璃色

        // ── 玻璃管外管（圆角矩形，白色填充 + 边框）──
        var glassBorder = new Border
        {
            Width = tubeOuterW,
            Height = tubeAvailH + bulbR,
            Background = glassFill,
            BorderBrush = scaleBrush,
            BorderThickness = new Thickness(Math.Max(width * 0.01, 1.2)),
            CornerRadius = new CornerRadius(tubeOuterW / 2)
        };
        Canvas.SetLeft(glassBorder, tubeLeft);
        Canvas.SetTop(glassBorder, tubeTop);
        canvas.Children.Add(glassBorder);

        // ── 球泡（白色填充 + 边框，与管底连通）──
        var bulb = new Ellipse
        {
            Width = bulbD,
            Height = bulbD,
            Fill = glassFill,
            Stroke = scaleBrush,
            StrokeThickness = Math.Max(width * 0.01, 1.2)
        };
        Canvas.SetLeft(bulb, tubeCenterX - bulbD / 2);
        Canvas.SetTop(bulb, tubeBottom - bulbR * 0.4);
        canvas.Children.Add(bulb);

        // ── 渐变液柱（自下而上，从球泡底部向上填充）──
        ResolveThermometerMercury(w, w.Value, out var mercury, out var lightMerc);
        var grad = new LinearGradientBrush(lightMerc, mercury, 90.0);
        var liquidH = Math.Max(0, tubeAvailH * level);

        // 液柱（圆角矩形，紧贴管底）
        var liquid = new Border
        {
            Width = tubeW,
            Height = liquidH,
            Background = grad,
            CornerRadius = new CornerRadius(tubeW / 2),
            Tag = "ThermometerColumn"
        };
        Canvas.SetLeft(liquid, tubeCenterX - tubeW / 2);
        Canvas.SetTop(liquid, tubeBottom - liquidH);
        canvas.Children.Add(liquid);

        // 球泡内液（始终充满）
        var bulbLiquid = new Ellipse
        {
            Width = bulbD - tubeOuterW * 0.15,
            Height = bulbD - tubeOuterW * 0.15,
            Fill = grad,
            Tag = "ThermometerBulbLiquid"
        };
        Canvas.SetLeft(bulbLiquid, tubeCenterX - (bulbD - tubeOuterW * 0.15) / 2);
        Canvas.SetTop(bulbLiquid, tubeBottom - bulbR * 0.4 + tubeOuterW * 0.075);
        canvas.Children.Add(bulbLiquid);

        // ── 玻璃管高光条（右侧半透明白，立体感）──
        var highlight = new Border
        {
            Width = tubeOuterW * 0.2,
            Height = tubeAvailH * 0.88,
            Background = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)),
            CornerRadius = new CornerRadius(tubeOuterW * 0.1)
        };
        Canvas.SetLeft(highlight, tubeRight - tubeOuterW * 0.28);
        Canvas.SetTop(highlight, tubeTop + tubeAvailH * 0.06);
        canvas.Children.Add(highlight);

        // ── 右侧刻度（紧贴管子右侧，直接显示 Min/Max 原始值）──
        var majorStep = ComputeMajorTick(w.Min, w.Max);
        var minorStep = majorStep / 5;
        var tickMin = Math.Floor(w.Min / minorStep) * minorStep;
        var fontSz = Math.Max(height * 0.024, 8);
        // 刻度小数位：主间隔 <1 时按量级推导，避免 F0 把 0.2/0.05 等刻度取整丢失
        var tickDecimals = majorStep >= 1 ? 0 : (int)Math.Ceiling(-Math.Log10(majorStep));

        // 刻度值集合：常规按 minorStep 递进，但**量程首尾 Min/Max 强制补入**。
        // majorStep/minorStep 未必整除到 Max（如 Max=240 → majorStep=50，主刻度只到 200；
        // Max=150 → majorStep=20，只到 140），用户设了最大值却看不到量程上限。
        // 与 RenderGauge 采用同一套处理，保持两种控件刻度口径一致。
        var ticks = new List<double>();
        for (double v = tickMin; v <= w.Max + minorStep * 0.001; v += minorStep)
        {
            // 跳过低于 Min 的越界刻度（tickMin 可能因取整略小于 Min），避免画到管顶之外（P2-8）
            if (v < w.Min - minorStep * 0.001) continue;
            ticks.Add(v);
        }
        if (ticks.Count == 0 || Math.Abs(ticks[0] - w.Min) > minorStep * 0.001)
            ticks.Insert(0, w.Min);
        if (Math.Abs(ticks[^1] - w.Max) > minorStep * 0.001)
            ticks.Add(w.Max);

        foreach (var v in ticks)
        {
            var ratio = (v - w.Min) / range;
            var y = tubeTop + tubeAvailH * (1 - ratio);
            // 主刻度用 IEEERemainder 统一判定（0 恒为 majorStep 整数倍，无需零值特例分支，P2-9）
            var isMajor = Math.Abs(Math.IEEERemainder(v, majorStep)) < minorStep * 0.01;
            // 量程首尾强制升为主刻度，保证 Min/Max 一定有数字标注
            if (Math.Abs(v - w.Min) < minorStep * 0.001 || Math.Abs(v - w.Max) < minorStep * 0.001)
                isMajor = true;
            var len = isMajor ? tubeOuterW * 0.6 : tubeOuterW * 0.32;

            // 刻度线：从管右内沿向右画
            canvas.Children.Add(new Line
            {
                X1 = tubeRight, Y1 = y, X2 = tubeRight + len, Y2 = y,
                Stroke = scaleBrush,
                StrokeThickness = isMajor ? Math.Max(width * 0.008, 1) : Math.Max(width * 0.005, 0.6)
            });

            if (isMajor)
            {
                var lbl = new TextBlock
                {
                    Text = v.ToString($"F{tickDecimals}"),
                    Foreground = scaleBrush,
                    FontSize = fontSz
                };
                Canvas.SetLeft(lbl, tubeRight + len + 2);
                Canvas.SetTop(lbl, y - fontSz / 2);
                canvas.Children.Add(lbl);
            }
        }

        // ── 报警阈值警示线（H/L）：越界变色由液柱承担，此处仅画静态阈值参考线（设计/运行共用，位置固定）──
        DrawThermoAlarm(w.AlarmHigh, ToMediaColor(w.AlarmHighColor), "H");
        DrawThermoAlarm(w.AlarmLow, ToMediaColor(w.AlarmLowColor), "L");
        void DrawThermoAlarm(double? alarmVal, Color color, string tag)
        {
            if (!alarmVal.HasValue) return;
            var r = (alarmVal.Value - w.Min) / range;
            if (r < 0 || r > 1) return;
            var y = tubeTop + tubeAvailH * (1 - r);
            canvas.Children.Add(new Line
            {
                X1 = tubeLeft, Y1 = y, X2 = tubeRight, Y2 = y,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = Math.Max(width * 0.01, 1.5),
                StrokeDashArray = new DoubleCollection { 4, 3 }
            });
            var al = new TextBlock
            {
                Text = tag,
                Foreground = new SolidColorBrush(color),
                FontSize = fontSz * 0.95,
                FontWeight = FontWeights.Bold,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(al, tubeRight + 2);
            Canvas.SetTop(al, y - fontSz * 0.5);
            canvas.Children.Add(al);
        }

        // ── 数值文本（顶部居中）──
        if (w.ShowText)
        {
            var text = new TextBlock
            {
                Text = FormatNumericText(w.Value, w.DecimalPlaces, w.Unit, string.Empty),
                Foreground = new SolidColorBrush(mercury),
                FontSize = Math.Max(height * 0.05, 10),
                FontWeight = FontWeights.Bold,
                IsHitTestVisible = false,
                Width = width,
                TextAlignment = TextAlignment.Center,
                Tag = "ThermometerText"
            };
            Canvas.SetLeft(text, 0);   // 配合 Width=width + TextAlignment=Center 实现真正水平居中
            Canvas.SetTop(text, 2);
            canvas.Children.Add(text);
        }

        return canvas;
    }

    /// <summary>计算合理的刻度主间隔（取 1/2/5/10/20/25/50/100 系列中最接近 range/8 的值）。</summary>
    private static double ComputeMajorTick(double minVal, double maxVal)
    {
        var range = maxVal - minVal;
        if (range <= double.Epsilon) return 10;
        var raw = range / 8;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var norm = raw / magnitude;
        double tick;
        if (norm < 1.5) tick = 1;
        else if (norm < 3) tick = 2;
        else if (norm < 7) tick = 5;
        else tick = 10;
        return tick * magnitude;
    }
}
