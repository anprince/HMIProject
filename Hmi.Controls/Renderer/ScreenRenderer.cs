using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Hmi.Core;

namespace Hmi.Controls;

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

    /// <summary>解析 @lang:key 格式的文本</summary>
    internal string T(string? text) => _resolveText(text ?? "");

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

    private static void ApplyCommon(Widget w, FrameworkElement fe)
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

        // 悬浮提示文本
        if (!string.IsNullOrEmpty(w.TooltipText))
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

    /// <summary>分层渲染三层画面（底层 + 中层 + 可选遮罩 + 上层）</summary>
    /// <remarks>
    /// 每层拆分为两个元素：背景 Rectangle（IsHitTestVisible=false，纯视觉）和控件 Canvas（Background=null，穿透空区域）。
    /// 这样 WPF 自然按层级命中测试：上层控件 → 中层控件 → 底层控件，空区域穿透到下层。
    /// </remarks>
    public FrameworkElement RenderLayered(Screen? bottom, Screen main, Screen? top, bool designMode = false)
    {
        var rootGrid = new Grid
        {
            Width = main.Width,
            Height = main.Height
        };

        // 1) 底层（最下，控件可交互）
        if (bottom != null)
            rootGrid.Children.Add(RenderLayer(bottom, designMode));

        // 2) 中层（主画面）
        rootGrid.Children.Add(RenderLayer(main, designMode));

        // 3) 可选遮罩（在上层画面下方）
        if (top != null && top.ShowOverlay)
        {
            var overlay = new Rectangle
            {
                Fill = new SolidColorBrush(ToMediaColor(top.OverlayColor ?? new ColorArgb(128, 0, 0, 0))),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(overlay);
        }

        // 4) 上层（最上）
        if (top != null)
            rootGrid.Children.Add(RenderLayer(top, designMode));

        return rootGrid;
    }

    /// <summary>渲染单层画面：背景 Rectangle + 控件 Canvas，空区域自然穿透到下层</summary>
    private Grid RenderLayer(Screen screen, bool designMode)
    {
        var grid = new Grid();

        // 背景色作为纯视觉矩形（不参与命中测试，避免阻挡下层控件）
        if (screen.BackgroundColor.HasValue)
        {
            grid.Children.Add(new Rectangle
            {
                Fill = new SolidColorBrush(ToMediaColor(screen.BackgroundColor.Value)),
                IsHitTestVisible = false
            });
        }

        // 控件画布：Background=null → 空区域穿透
        var canvas = new Canvas { Width = screen.Width, Height = screen.Height };
        foreach (var widget in screen.Widgets)
        {
            // 反序列化未知 $type 时 WidgetJsonConverter 会返回 null，跳过而非让渲染崩溃
            if (widget == null) continue;
            canvas.Children.Add(Render(widget, designMode));
        }

        grid.Children.Add(canvas);
        return grid;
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
            Text = T(w.Text), Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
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

    internal FrameworkElement RenderImage(ImageWidget w)
    {
        // ── Icon 模式：TextBlock + FA 字体渲染 ──
        if (w.SourceType == ImageSourceType.Icon && !string.IsNullOrEmpty(w.IconGlyph))
        {
            var fontPath = w.IconFont switch
            {
                FaFontStyle.Regular => "pack://application:,,,/Hmi.Controls;component/assets/fonts/Font Awesome 7 Free-Regular-400.otf#Font Awesome 7 Free Regular",
                FaFontStyle.Brands  => "pack://application:,,,/Hmi.Controls;component/assets/fonts/Font Awesome 7 Brands-Regular-400.otf#Font Awesome 7 Brands Regular",
                _ => "pack://application:,,,/Hmi.Controls;component/assets/fonts/Font Awesome 7 Free-Solid-900.otf#Font Awesome 7 Free Solid"
            };
            var color = w.IconColor ?? new ColorArgb(255, 51, 51, 51);
            var tb = new TextBlock
            {
                Text = w.IconGlyph,
                FontFamily = new System.Windows.Media.FontFamily(fontPath),
                Foreground = new SolidColorBrush(ToMediaColor(color)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = Math.Min(w.Width, w.Height) * 0.75
            };

            // BorderRadius 圆角裁剪
            if (Math.Abs(w.BorderRadius) > 0.001)
                return new Border { CornerRadius = new CornerRadius(w.BorderRadius), Child = tb, ClipToBounds = true };
            return tb;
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
        var faIcon = new TextBlock
        {
            Text = iconGlyph,
            FontFamily = new System.Windows.Media.FontFamily(
                "pack://application:,,,/Hmi.Controls;component/assets/fonts/Font Awesome 7 Free-Solid-900.otf#Font Awesome 7 Free Solid"),
            FontSize = Math.Min(width, height) * 0.35,
            Foreground = Brushes.Gray,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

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

    internal FrameworkElement RenderBtn(ButtonWidget w, bool designMode) => SafeDesign(
        new System.Windows.Controls.Button {
        Content = T(w.Text), Background = new SolidColorBrush(ToMediaColor(w.BackColor)), Height = w.Height }, designMode);

    internal FrameworkElement RenderToggle(ToggleSwitchWidget w, bool designMode) => SafeDesign(
        new System.Windows.Controls.Button {
        Content = T(w.OffText), Height = w.Height }, designMode);

    internal FrameworkElement RenderTxtIn(TextInputWidget w, bool designMode) => SafeDesign(
        new TextBox {
        Text = w.DefaultText,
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

    private static string FormatNumericText(NumericWidget w, double value)
        => FormatNumericText(value, w.Decimals, w.Unit, " ");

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

    internal FrameworkElement RenderBar(BarGraphWidget w) => new ProgressBar {
        Minimum = w.Min, Maximum = w.Max, Foreground = new SolidColorBrush(ToMediaColor(w.FillColor)),
        Height = w.Height };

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

        if (!string.IsNullOrEmpty(w.Unit))
        {
            textPanel.Children.Add(new TextBlock
            {
                Tag = "GaugeUnit",
                Text = w.Unit,
                FontSize = g.UnitFontSize,
                Foreground = new SolidColorBrush(ToMediaColor(w.TitleColor)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
        }

        var title = T(w.CenterTitle);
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

    internal FrameworkElement RenderJump(ScreenJumpWidget w, bool designMode) => SafeDesign(
        new System.Windows.Controls.Button {
        Content = T(w.Label), Background = Brushes.LightBlue }, designMode);

    internal FrameworkElement RenderRealtimeTrend(RealtimeTrendWidget w)
    {
        var chart = new LiveChartsCore.SkiaSharpView.WPF.CartesianChart
        {
            Series = new LiveChartsCore.ISeries[w.TagNames.Count],
            XAxes = new[] { new LiveChartsCore.SkiaSharpView.Axis { MinLimit = null, MaxLimit = null } },
            YAxes = new[] { new LiveChartsCore.SkiaSharpView.Axis { MinLimit = w.YMin, MaxLimit = w.YMax } }
        };
        return new Border { Child = chart, Background = Brushes.White };
    }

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
            Text = T(w.Text),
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

    /// <summary>报警滚动条——Border + TextBlock，显示最高优先级报警消息</summary>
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

        // 外观（背景/边框/圆角）由 ApplyCommon 根据 AlarmBarWidget 的 IHasBorder 属性统一应用
        return new Border { Child = tb };
    }

    /// <summary>优先级 → 前景刷子映射（设计模式与运行时共用，保证配色一致）</summary>
    public static Brush PriorityBrush(int priority) => priority switch
    {
        >= 8 => Brushes.Red,
        >= 5 => Brushes.Orange,
        >= 3 => Brushes.Yellow,
        _ => Brushes.Cyan
    };

    /// <summary>
    /// 构建单条报警列式行（时间80 / 消息填充 / 优先级50，可选行内确认按钮）。
    /// 设计模式与运行时共用，保证"所见即所得"。
    /// </summary>
    /// <param name="ackAction">不为 null 时在行末追加"确认"按钮，点击触发 ackAction（运行时用）</param>
    /// <param name="isAcked">报警是否已确认（灰显）</param>
    /// <param name="displayColor">报警项自定义显示颜色（null=按优先级着色；isAcked 时仍灰显优先）</param>
    public static FrameworkElement BuildAlarmRow(string time, string message, int priority, double fontSize,
        bool isAcked = false, Action? ackAction = null, ColorArgb? displayColor = null)
    {
        var rowBrush = isAcked ? Brushes.Gray
            : displayColor.HasValue ? new SolidColorBrush(ToMediaColor(displayColor.Value))
            : PriorityBrush(priority);
        var dock = new DockPanel
        {
            Margin = new Thickness(4, 1, 4, 1),
            LastChildFill = false
        };

        var timeTb = new TextBlock
        {
            Text = time,
            Width = 80,
            FontSize = fontSize,
            Foreground = isAcked ? Brushes.Gray : Brushes.LightGray,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(timeTb, Dock.Left);
        dock.Children.Add(timeTb);

        var msgTb = new TextBlock
        {
            Text = message,
            FontSize = fontSize,
            Foreground = rowBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        DockPanel.SetDock(msgTb, Dock.Left);
        dock.Children.Add(msgTb);

        var prioTb = new TextBlock
        {
            Text = priority.ToString(),
            Width = 50,
            FontSize = fontSize,
            Foreground = rowBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(prioTb, Dock.Right);
        dock.Children.Add(prioTb);

        if (ackAction != null)
        {
            var ackBtn = new System.Windows.Controls.Button
            {
                Content = "确认",
                FontSize = fontSize - 2,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            ackBtn.Click += (_, _) => ackAction();
            DockPanel.SetDock(ackBtn, Dock.Right);
            dock.Children.Add(ackBtn);
        }

        return dock;
    }

    /// <summary>报警列表——列头 + ListBox，显示活跃报警</summary>
    internal FrameworkElement RenderAlarmDisplay(AlarmDisplayWidget w, bool designMode)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // header
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // list

        // 列头（ShowHeader=false 时隐藏）
        // 半透明深灰底，既与列表区区分，又不盖住外层 Grid 的 BackgroundColor
        var header = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 40, 40, 40)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(80, 80, 80)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(4, 2, 4, 2),
            Visibility = w.ShowHeader ? Visibility.Visible : Visibility.Collapsed
        };
        var headerPanel = new DockPanel();
        headerPanel.Children.Add(new TextBlock { Text = T("@lang:alarm_time"), Foreground = Brushes.LightGray, Width = 80, FontSize = w.FontSize });
        headerPanel.Children.Add(new TextBlock { Text = T("@lang:alarm_message"), Foreground = Brushes.LightGray, FontSize = w.FontSize });
        headerPanel.Children.Add(new TextBlock { Text = T("@lang:alarm_priority"), Foreground = Brushes.LightGray, Width = 50, FontSize = w.FontSize,
            HorizontalAlignment = HorizontalAlignment.Right });
        header.Child = headerPanel;
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        // 报警列表：透明底继承外层 Grid 的 BackgroundColor（原硬编码 Brushes.Black 会盖住背景）
        var listBox = new System.Windows.Controls.ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Tag = "AlarmList"
        };
        Grid.SetRow(listBox, 1);
        grid.Children.Add(listBox);

        // 设计模式：填充示例数据（与运行时 BuildAlarmRow 共用，保证列式结构一致）
        if (designMode)
        {
            listBox.Items.Add(BuildAlarmRow("14:30:00", T("@lang:alarm_demo_1"), 5, w.FontSize));
            listBox.Items.Add(BuildAlarmRow("14:31:00", T("@lang:alarm_demo_2"), 3, w.FontSize));
            listBox.Items.Add(BuildAlarmRow("14:32:00", T("@lang:alarm_demo_3"), 1, w.FontSize));
        }

        return SafeDesign(grid, designMode);
    }

    /// <summary>状态图片——根据值切换图片源</summary>
    internal FrameworkElement RenderStateImage(StateImageWidget w)
    {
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
            Content = T(w.Label),
            Background = Brushes.LightGoldenrodYellow,
            FontSize = 12
        }, designMode);
    }

    /// <summary>饼图——Path 多段弧形扇区</summary>
    internal FrameworkElement RenderPieChart(PieChartWidget w)
    {
        if (w.Slices.Count == 0)
            return new Border { Background = Brushes.WhiteSmoke, Child = new TextBlock { Text = T("@lang:pie_chart"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };

        var colors = new[] {
            new ColorArgb(255, 33, 150, 243), new ColorArgb(255, 255, 152, 0), new ColorArgb(255, 76, 175, 80),
            new ColorArgb(255, 244, 67, 54), new ColorArgb(255, 156, 39, 176), new ColorArgb(255, 0, 188, 212),
            new ColorArgb(255, 255, 235, 59), new ColorArgb(255, 121, 85, 72) };
        var cx = w.Width / 2;
        var cy = w.Height / 2;
        var r = Math.Min(cx, cy) - 4;

        var panel = new Grid();
        double angle = 0;
        for (int i = 0; i < w.Slices.Count; i++)
        {
            double sweep = 360.0 / w.Slices.Count; // 均分
            var path = CreateArcSegment(cx, cy, r, angle, sweep);
            path.Fill = new SolidColorBrush(ToMediaColor(colors[i % colors.Length]));
            path.Stroke = Brushes.White;
            path.StrokeThickness = 1;
            panel.Children.Add(path);
            angle += sweep;
        }

        return new Viewbox { Child = panel };
    }

    private static Path CreateArcSegment(double cx, double cy, double r, double startAngle, double sweep)
    {
        var startRad = startAngle * Math.PI / 180;
        var sweepRad = sweep * Math.PI / 180;

        var x1 = cx + r * Math.Cos(startRad);
        var y1 = cy + r * Math.Sin(startRad);
        var x2 = cx + r * Math.Cos(startRad + sweepRad);
        var y2 = cy + r * Math.Sin(startRad + sweepRad);

        var isLarge = sweep > 180;

        var fig = new PathFigure { StartPoint = new Point(x1, y1), IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(cx, cy), true));
        fig.Segments.Add(new ArcSegment(new Point(x2, y2), new Size(r, r), 0, isLarge, SweepDirection.Clockwise, true));

        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        return new Path { Data = geom };
    }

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

    /// <summary>历史趋势——LiveCharts2 时间轴 + 游标读数</summary>
    internal FrameworkElement RenderHistoricalTrend(HistoricalTrendWidget w)
    {
        var chart = new LiveChartsCore.SkiaSharpView.WPF.CartesianChart
        {
            Series = new LiveChartsCore.ISeries[w.TagNames.Count],
            XAxes = new[]
            {
                new LiveChartsCore.SkiaSharpView.Axis
                {
                    Labeler = val => new DateTime((long)val).ToString("MM-dd HH:mm"),
                    MinLimit = w.From.Ticks,
                    MaxLimit = w.To.Ticks,
                    Name = "时间"
                }
            },
            YAxes = new[]
            {
                new LiveChartsCore.SkiaSharpView.Axis
                {
                    Name = "值",
                    MinLimit = w.AutoScale ? null : 0,
                    MaxLimit = w.AutoScale ? null : 100
                }
            },
            TooltipPosition = LiveChartsCore.Measure.TooltipPosition.Top
        };

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(1),
            Child = chart
        };
    }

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
        var hasTitle = !string.IsNullOrEmpty(w.Title);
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
                    Text = T(w.Title),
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

    /// <summary>按格式化后的文本重绘 LED 七段数码管（清空面板并重建）。运行时由 TagCache 驱动调用。</summary>
    public static void PopulateLedPanel(StackPanel panel, string text, double segmentRatio, Brush onBrush, Brush offBrush)
    {
        panel.Children.Clear();
        foreach (var ch in text)
        {
            if (ch == '.')
            {
                panel.Children.Add(DrawLedSegment(false, false, onBrush, offBrush)); // 小数点占位
                continue;
            }
            panel.Children.Add(DrawLedDigit(ch, segmentRatio, onBrush, offBrush));
        }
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

    /// <summary>管道——横/竖管道 + 流动动画（运行时绑定变量控制）。</summary>
    internal FrameworkElement RenderPipe(PipeWidget w, bool designMode)
    {
        var thickness = w.PipeThickness > 0 ? w.PipeThickness : Math.Min(w.Width, w.Height) * 0.4;
        var grid = new Grid();

        var pipe = new Border
        {
            Background = new SolidColorBrush(ToMediaColor(w.PipeColor)),
            CornerRadius = new CornerRadius(thickness / 2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = w.Direction == PipeDirection.Horizontal
                ? new Thickness(0, (w.Height - thickness) / 2, 0, (w.Height - thickness) / 2)
                : new Thickness((w.Width - thickness) / 2, 0, (w.Width - thickness) / 2, 0)
        };
        grid.Children.Add(pipe);

        // 流动指示（设计态静态显示箭头/圆点，运行时由 TagCache 驱动动画）
        if (w.Flowing)
        {
            var flow = new Border
            {
                Background = new SolidColorBrush(ToMediaColor(w.FlowColor)),
                CornerRadius = new CornerRadius(thickness / 2),
                Margin = pipe.Margin,
                Opacity = 0.7,
                Tag = "PipeFlow"
            };
            grid.Children.Add(flow);
        }

        return SafeDesign(grid, designMode);
    }

    /// <summary>阀门——开/关状态（圆阀体 + 可旋转手柄）。</summary>
    internal FrameworkElement RenderValve(ValveWidget w, bool designMode)
    {
        var size = Math.Min(w.Width, w.Height);
        var grid = new Grid();

        // 阀体（菱形/圆）
        var body = new Ellipse
        {
            Fill = new SolidColorBrush(ToMediaColor(w.BodyColor)),
            Stroke = new SolidColorBrush(ToMediaColor(w.HandleColor)),
            StrokeThickness = 3,
            Width = size * 0.6,
            Height = size * 0.6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(body);

        // 状态指示环
        var stateColor = w.IsOpen ? ToMediaColor(w.OpenColor) : ToMediaColor(w.ClosedColor);
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(stateColor),
            StrokeThickness = 4,
            Width = size * 0.75,
            Height = size * 0.75,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "ValveStateRing"
        });

        // 手柄（水平横杆，关闭时竖置表示）
        var handle = new Border
        {
            Background = new SolidColorBrush(ToMediaColor(w.HandleColor)),
            Width = size * 0.5,
            Height = size * 0.12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(size * 0.06),
            RenderTransform = new RotateTransform(w.IsOpen ? 0 : 90),
            Tag = "ValveHandle"
        };
        grid.Children.Add(handle);

        return SafeDesign(grid, designMode);
    }

    /// <summary>鼓风机——圆形机体 + 扇叶旋转动画（运行时绑定变量启停）。</summary>
    internal FrameworkElement RenderBlower(BlowerWidget w, bool designMode)
    {
        var size = Math.Min(w.Width, w.Height);
        var grid = new Grid();

        // 机体外环
        grid.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(ToMediaColor(w.BodyColor)),
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        // 扇叶
        var bladePanel = new Canvas
        {
            Width = size * 0.7,
            Height = size * 0.7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "BlowerBlades"
        };
        var bladeBrush = new SolidColorBrush(ToMediaColor(w.BladeColor));
        var count = Math.Max(2, w.BladeCount);
        for (int i = 0; i < count; i++)
        {
            var angle = 360.0 * i / count;
            var blade = new Ellipse
            {
                Fill = bladeBrush,
                Width = size * 0.18,
                Height = size * 0.3,
                RenderTransform = new RotateTransform(angle, size * 0.18, size * 0.15)
            };
            Canvas.SetLeft(blade, size * 0.26);
            Canvas.SetTop(blade, size * 0.2);
            bladePanel.Children.Add(blade);
        }
        grid.Children.Add(bladePanel);

        // 中心轴
        grid.Children.Add(new Ellipse
        {
            Fill = bladeBrush,
            Width = size * 0.15,
            Height = size * 0.15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        return SafeDesign(grid, designMode);
    }

    /// <summary>传送带——皮带 + 滚轮，运行时绑定变量控制运动。</summary>
    internal FrameworkElement RenderConveyor(ConveyorWidget w, bool designMode)
    {
        var grid = new Grid();
        var beltColor = new SolidColorBrush(ToMediaColor(w.BeltColor));
        var rollerColor = new SolidColorBrush(ToMediaColor(w.RollerColor));

        // 皮带（上下两条平行线框）
        grid.Children.Add(new Border
        {
            BorderBrush = beltColor,
            BorderThickness = new Thickness(0, 6, 0, 6),
            Height = w.Height * 0.6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(w.Width * 0.08, 0, w.Width * 0.08, 0),
            Tag = "ConveyorBelt"
        });

        // 滚轮
        var count = Math.Max(2, w.RollerCount);
        var rollerPanel = new Canvas { Tag = "ConveyorRollers" };
        for (int i = 0; i < count; i++)
        {
            var x = w.Width * 0.1 + (w.Width * 0.8) * i / (count - 1);
            var roller = new Ellipse
            {
                Fill = rollerColor,
                Width = w.Height * 0.25,
                Height = w.Height * 0.25,
            };
            Canvas.SetLeft(roller, x - w.Height * 0.125);
            Canvas.SetTop(roller, w.Height * 0.375);
            rollerPanel.Children.Add(roller);
        }
        grid.Children.Add(rollerPanel);

        return SafeDesign(grid, designMode);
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

        // 数值文本
        if (w.ShowText)
        {
            grid.Children.Add(new TextBlock
            {
                Text = w.Value.ToString("F0"),
                Foreground = Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Tag = "BottleText"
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
