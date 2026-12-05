using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Plugins.Sample.Widgets;

/// <summary>
/// 气缸操作控件的渲染工厂与运行时刷新委托。
/// <para>
/// 除 <see cref="OutputCounterRenderer"/> 演示的 Render + ValueUpdater 闭环外，本类额外演示：
/// <list type="number">
/// <item>点击写值 —— 两个输出按钮按 <see cref="CylinderWidget.GetWriteActions"/> 声明的
/// ElementTag 打 Tag，Runtime 的 IWriteActionSource 通用接线据此定位挂事件（成对置位/复位
/// 即同一按钮挂两条动作），插件侧零接线代码；</item>
/// <item>多绑定刷新 —— <see cref="Update"/> 直接按两个到位信号的变量名查值快照，
/// 活塞平移 + 指示灯变色 + 动作中/信号异常提示；都不到位=动作中保持当前位置。</item>
/// </list>
/// </para>
/// 视觉：金属渐变缸体 + 内腔滑槽 + 端部气口，活塞杆圆柱高光，到位灯径向渐变 + 同色光晕，
/// 蓝色渐变操作按钮（悬停/按下/禁用三态），动作中/异常提示按轮询节拍闪烁。
/// </summary>
public static class CylinderRenderer
{
    // ─── 视觉元素 Tag（运行时按 Tag 定位刷新；与控件数据模型 Tag=Widget 不冲突）───

    /// <summary>「去原位」输出按钮</summary>
    public const string GoHomeButtonTag = "CylGoHomeBtn";

    /// <summary>「去工位」输出按钮</summary>
    public const string GoWorkButtonTag = "CylGoWorkBtn";

    /// <summary>活塞+活塞杆（整体平移）</summary>
    public const string SliderTag = "CylSlider";

    /// <summary>缸内行程区（宽度 - 活塞宽 = 最大平移量）</summary>
    public const string TravelTag = "CylTravel";

    /// <summary>原位到位指示灯</summary>
    public const string HomeLampTag = "CylHomeLamp";

    /// <summary>工位到位指示灯</summary>
    public const string WorkLampTag = "CylWorkLamp";

    /// <summary>动作中/信号异常提示文字</summary>
    public const string MoveTextTag = "CylMoveText";

    /// <summary>活塞宽度（与行程计算的几何口径一致）；internal 以便测试按同一常量断言行程</summary>
    internal const double PistonWidth = 24;

    // ─── 固定配色（异常红/按钮禁用态与五金件描边，不走控件属性，保持示例精简）───

    private static readonly ColorArgb FaultColor = new(255, 214, 69, 57);
    private static readonly Color BodyEdge = Color.FromRgb(0x8F, 0xA0, 0xB2);
    private static readonly Color PortColor = Color.FromRgb(0x5A, 0x6B, 0x7C);
    private static readonly Color PistonEdge = Color.FromRgb(0x2E, 0x3E, 0x50);
    private static readonly Color ButtonBorder = Color.FromRgb(0x2F, 0x52, 0x8F);
    private static readonly Color ButtonDisabledBg = Color.FromRgb(0xDD, 0xE3, 0xEA);
    private static readonly Color ButtonDisabledBorder = Color.FromRgb(0xC3, 0xCB, 0xD5);
    private static readonly Color ButtonDisabledFg = Color.FromRgb(0x98, 0xA2, 0xAE);

    // ══════════════════════════════════════════════════════════════
    // 渲染
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 渲染工厂：签名与 <c>WidgetSchema.RenderFactory</c> 一致。
    /// 结构：上排=气缸图形（两端到位灯 + 金属缸体/内腔/气口 + 活塞杆组 + 动作提示），下排=两个输出按钮。
    /// </summary>
    public static FrameworkElement Render(ScreenRenderer renderer, Widget widget, bool designMode)
    {
        var w = (CylinderWidget)widget;

        // ── 气缸图形区 ──
        var graphicHost = new Grid { Margin = new Thickness(8, 6, 8, 4) };

        // 缸体包裹层：金属缸体 + 两端气口（气口以负 Margin 压出缸体上缘）
        var bodyWrap = new Grid
        {
            Height = 34,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 20, 12, 14)
        };
        var body = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = BodyGradient(),
            BorderBrush = ToBrush(BodyEdge),
            BorderThickness = new Thickness(1)
        };

        // 内腔行程区：暗色滑槽，活塞在其中滑动（ActualWidth - 活塞宽 = 行程）
        var chamber = new Border
        {
            Tag = TravelTag,
            Margin = new Thickness(5),
            CornerRadius = new CornerRadius(2),
            Background = ChamberGradient(),
            BorderBrush = ToBrush(Darken(BodyEdge, 0.15)),
            BorderThickness = new Thickness(1)
        };
        var slider = new Grid { Tag = SliderTag, RenderTransform = new TranslateTransform() };
        // 活塞杆：圆柱高光横向渐变；到工位时探出缸体右端（Border 默认不裁剪子元素）
        slider.Children.Add(new Rectangle
        {
            Width = 20,
            Height = 7,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(PistonWidth - 2, 0, 0, 0),
            RadiusX = 2,
            RadiusY = 2,
            Fill = RodGradient()
        });
        // 活塞：竖向渐变 + 描边
        slider.Children.Add(new Rectangle
        {
            Width = PistonWidth,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            RadiusX = 2,
            RadiusY = 2,
            Stroke = ToBrush(PistonEdge),
            StrokeThickness = 1,
            Fill = PistonGradient()
        });
        chamber.Child = slider;
        body.Child = chamber;
        bodyWrap.Children.Add(body);

        bodyWrap.Children.Add(new Rectangle
        {
            Width = 7,
            Height = 5,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14, -3, 0, 0),
            RadiusX = 1,
            RadiusY = 1,
            Fill = ToBrush(PortColor)
        });
        bodyWrap.Children.Add(new Rectangle
        {
            Width = 7,
            Height = 5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -3, 14, 0),
            RadiusX = 1,
            RadiusY = 1,
            Fill = ToBrush(PortColor)
        });
        graphicHost.Children.Add(bodyWrap);

        graphicHost.Children.Add(MakeLampPanel(w, HomeLampTag, "原位", HorizontalAlignment.Left));
        graphicHost.Children.Add(MakeLampPanel(w, WorkLampTag, "工位", HorizontalAlignment.Right));

        graphicHost.Children.Add(new TextBlock
        {
            Tag = MoveTextTag,
            Text = "",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 2)
        });

        // ── 输出按钮区 ──
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 6)
        };
        buttons.Children.Add(MakeOutputButton(w, GoHomeButtonTag, "去原位", !string.IsNullOrEmpty(w.GoHomeTag)));
        buttons.Children.Add(MakeOutputButton(w, GoWorkButtonTag, "去工位", !string.IsNullOrEmpty(w.GoWorkTag)));

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.Children.Add(graphicHost);
        Grid.SetRow(buttons, 1);
        mainGrid.Children.Add(buttons);

        // 根 Border：背景/圆角由 ScreenRenderer.ApplyCommon 统一应用（IHasBorder），
        // Border 元素的边框色/宽不在其处理范围内，仿 OutputCounterRenderer 显式设置。
        var root = new Border
        {
            Child = mainGrid,
            BorderBrush = w.BorderBrush.HasValue && w.BorderThickness > 0 ? ToBrush(w.BorderBrush.Value) : null,
            BorderThickness = new Thickness(w.BorderBrush.HasValue ? w.BorderThickness : 0)
        };

        if (designMode)
        {
            // 设计态预览：布局完成后按预览属性摆灯与活塞（需要 ActualWidth 才能算行程）
            root.Loaded += (_, _) => ApplyState(root, w, w.DesignHomeOn, w.DesignWorkOn);
        }

        return ScreenRenderer.SafeDesign(root, designMode);
    }

    /// <summary>到位指示：小圆灯（径向渐变，亮灯带同色光晕）+ 标签，置于图形区上缘两角。</summary>
    private static StackPanel MakeLampPanel(CylinderWidget w, string lampTag, string label, HorizontalAlignment align)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(align == HorizontalAlignment.Left ? 4 : 0, 2, align == HorizontalAlignment.Right ? 4 : 0, 0)
        };
        panel.Children.Add(new Ellipse
        {
            Tag = lampTag,
            Width = 11,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = LampFill(w.OffColor),
            Stroke = ToBrush(Shade(w.OffColor, -45)),
            StrokeThickness = 1
        });
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            Foreground = ToBrush(w.TextColor)
        });
        return panel;
    }

    /// <summary>
    /// 输出按钮：本地 Style 显式模板（蓝色渐变、悬停/按下/禁用三态，压掉主题隐式 Button 样式，
    /// 设计/运行两态观感一致）；未绑定输出变量的按钮禁用灰显并给出提示。
    /// </summary>
    private static System.Windows.Controls.Button MakeOutputButton(CylinderWidget w, string tag, string text, bool bound)
    {
        var button = new System.Windows.Controls.Button
        {
            Tag = tag,
            Content = text,
            Focusable = false,
            IsTabStop = false,
            IsEnabled = bound,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = bound ? null : "未绑定输出变量"
        };
        // 前景色必须走 Style Setter 而非本地值：本地值优先级高于模板触发器，
        // 会压掉禁用态的灰字（背景色经 TargetName 设在模板子元素上，无此问题）
        button.Style = new Style(typeof(System.Windows.Controls.Button))
        {
            Setters =
            {
                new Setter(System.Windows.Controls.Control.ForegroundProperty, Brushes.White),
                new Setter(System.Windows.Controls.Control.FontWeightProperty, FontWeights.SemiBold),
                new Setter(System.Windows.Controls.Control.FontSizeProperty, 12.0)
            }
        };

        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var bg = new FrameworkElementFactory(typeof(Border), "bg");
        bg.SetValue(Border.BackgroundProperty, ButtonGradient(0x5B, 0x8B, 0xD9, 0x3F, 0x6B, 0xB5));
        bg.SetValue(Border.BorderBrushProperty, ToBrush(ButtonBorder));
        bg.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bg.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        bg.SetValue(Border.PaddingProperty, new Thickness(14, 6, 14, 6));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bg.AppendChild(content);
        template.VisualTree = bg;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, ButtonGradient(0x6B, 0x99, 0xE4, 0x4A, 0x79, 0xC4), "bg"));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, ButtonGradient(0x3A, 0x61, 0xA5, 0x2F, 0x50, 0x8F), "bg"));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Border.BackgroundProperty, ToBrush(ButtonDisabledBg), "bg"));
        disabled.Setters.Add(new Setter(Border.BorderBrushProperty, ToBrush(ButtonDisabledBorder), "bg"));
        disabled.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, ToBrush(ButtonDisabledFg)));
        template.Triggers.Add(disabled);

        button.Template = template;
        return button;
    }

    // ══════════════════════════════════════════════════════════════
    // 运行时刷新
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 运行时刷新委托：签名与 <c>WidgetSchema.ValueUpdater</c> 一致。
    /// 直接按两个到位信号的变量名查本轮值快照（bindingKey 为 null——本控件没有主绑定）。
    /// </summary>
    public static void Update(FrameworkElement fe, Widget widget, string? bindingKey,
        IReadOnlyDictionary<string, TagValue> values)
    {
        if (widget is not CylinderWidget w) return;
        ApplyState(fe, w, TryReadBool(values, w.HomeSensorTag), TryReadBool(values, w.WorkSensorTag));
    }

    /// <summary>
    /// 把到位状态应用到已渲染元素（与 <see cref="Update"/> 分离，便于脱离 Runtime 单测与设计态预览复用）。
    /// 状态机：原位亮=活塞缩回 | 工位亮=活塞伸出 | 都不亮=动作中（保持当前位置）| 双亮=信号异常红显。
    /// 按轮询节拍运行，所有视觉更新都做同值防抖，避免 200ms 一次的无效重绘。
    /// </summary>
    public static void ApplyState(FrameworkElement fe, CylinderWidget w, bool homeOn, bool workOn)
    {
        var fault = homeOn && workOn;

        ApplyLamp(fe, HomeLampTag, fault, homeOn, w);
        ApplyLamp(fe, WorkLampTag, fault, workOn, w);

        if (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, SliderTag) is { } slider)
        {
            // 行程 = 行程区宽度 - 活塞宽；布局未完成时 ActualWidth=0，退化为原位
            var travelWidth = Math.Max(0,
                (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, TravelTag)?.ActualWidth ?? 0) - PistonWidth);
            if (slider.RenderTransform is not TranslateTransform translate)
                slider.RenderTransform = translate = new TranslateTransform();
            var target = homeOn ? 0 : workOn ? travelWidth : translate.X;
            if (Math.Abs(translate.X - target) > 0.5)
                translate.X = target;
            // 都不到位 = 动作中：保持当前位置不动
        }

        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, MoveTextTag) is { } moveText)
        {
            var homeBound = !string.IsNullOrEmpty(w.HomeSensorTag);
            var workBound = !string.IsNullOrEmpty(w.WorkSensorTag);
            var moving = (homeBound || workBound) && !(homeOn || workOn);

            var text = fault ? "两位置信号同时为 ON!" : moving ? "动作中…" : "";
            if (moveText.Text != text)
                moveText.Text = text;
            var fg = ToBrush(fault ? FaultColor : w.MovingColor);
            if (!Equals(moveText.Foreground, fg))
                moveText.Foreground = fg;
            // 动作中/异常按轮询节拍闪烁（2.5Hz），到位后回满亮度
            moveText.Opacity = (fault || moving) && moveText.Opacity > 0.6 ? 0.35 : 1.0;
        }
    }

    /// <summary>到位灯刷新：径向渐变填充（中圈=纯色）+ 亮灯同色光晕；以中圈色判断是否需要重绘。</summary>
    private static void ApplyLamp(FrameworkElement fe, string tag, bool fault, bool on, CylinderWidget w)
    {
        if (ScreenRenderer.FindTaggedChild<Ellipse>(fe, tag) is not { } lamp) return;

        var color = fault ? FaultColor : on ? w.OnColor : w.OffColor;
        var lit = on || fault;

        if (!SameFill(lamp, color))
            lamp.Fill = LampFill(color);

        if (lit)
        {
            var media = ToMedia(color);
            if (lamp.Effect is not DropShadowEffect glow || glow.Color != media)
                lamp.Effect = new DropShadowEffect
                {
                    Color = media,
                    BlurRadius = 9,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
        }
        else if (lamp.Effect != null)
        {
            lamp.Effect = null;
        }
    }

    private static bool SameFill(Ellipse lamp, ColorArgb color)
        => lamp.Fill is RadialGradientBrush brush
           && brush.GradientStops.Count > 1
           && brush.GradientStops[1].Color == ToMedia(color);

    private static bool TryReadBool(IReadOnlyDictionary<string, TagValue> values, string? tag)
        => !string.IsNullOrEmpty(tag)
           && values.TryGetValue(tag, out var tv)
           && tv.Raw is not null
           && RawValue.ToBool(tv.Raw);

    // ══════════════════════════════════════════════════════════════
    // 画刷与类型转换（Hmi.Core 的颜色结构 → WPF）
    // ══════════════════════════════════════════════════════════════

    /// <summary>缸体：竖向金属渐变（亮-中-暗-回光），端部以描边收边。</summary>
    private static Brush BodyGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xF4, 0xF8, 0xFC), 0),
            new GradientStop(Color.FromRgb(0xD8, 0xE2, 0xEC), 0.4),
            new GradientStop(Color.FromRgb(0xB4, 0xC3, 0xD3), 0.8),
            new GradientStop(Color.FromRgb(0xC9, 0xD5, 0xE1), 1)
        }
    };

    /// <summary>内腔滑槽：暗于缸体的内凹槽。</summary>
    private static Brush ChamberGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x93, 0xA3, 0xB4), 0),
            new GradientStop(Color.FromRgb(0xB6, 0xC3, 0xD1), 1)
        }
    };

    /// <summary>活塞杆：横向三段渐变模拟圆柱高光。</summary>
    private static Brush RodGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xE8, 0xEE, 0xF4), 0),
            new GradientStop(Color.FromRgb(0x93, 0xA3, 0xB3), 0.5),
            new GradientStop(Color.FromRgb(0xDC, 0xE4, 0xEC), 1)
        }
    };

    /// <summary>活塞：竖向渐变塑造体积。</summary>
    private static Brush PistonGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x6C, 0x7E, 0x92), 0),
            new GradientStop(Color.FromRgb(0x42, 0x55, 0x6B), 0.55),
            new GradientStop(Color.FromRgb(0x55, 0x67, 0x7C), 1)
        }
    };

    /// <summary>到位灯：径向渐变（中心提亮、边缘压暗），中圈保留纯色供同值判断。</summary>
    private static Brush LampFill(ColorArgb color)
    {
        var media = ToMedia(color);
        return new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.4),
            Center = new Point(0.5, 0.5),
            GradientStops =
            {
                new GradientStop(Lighten(media, 0.55), 0),
                new GradientStop(media, 0.65),
                new GradientStop(Darken(media, 0.2), 1)
            }
        };
    }

    private static Brush ButtonGradient(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2) => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(r1, g1, b1), 0),
            new GradientStop(Color.FromRgb(r2, g2, b2), 1)
        }
    };

    private static SolidColorBrush ToBrush(ColorArgb c) => new(ToMedia(c));

    private static SolidColorBrush ToBrush(Color c) => new(c);

    private static Color ToMedia(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static Color Lighten(Color c, double f) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * f),
        (byte)(c.G + (255 - c.G) * f),
        (byte)(c.B + (255 - c.B) * f));

    private static Color Darken(Color c, double f) => Color.FromRgb(
        (byte)(c.R * (1 - f)),
        (byte)(c.G * (1 - f)),
        (byte)(c.B * (1 - f)));

    /// <summary>颜色明暗微调（负数变暗），用于灯圈等描边层次。</summary>
    private static ColorArgb Shade(ColorArgb c, int delta) => new(
        c.A,
        (byte)Math.Clamp(c.R + delta, 0, 255),
        (byte)Math.Clamp(c.G + delta, 0, 255),
        (byte)Math.Clamp(c.B + delta, 0, 255));
}
