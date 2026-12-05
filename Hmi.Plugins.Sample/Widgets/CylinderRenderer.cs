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
/// 视觉（深色工业风）：深蓝面板 + 淡网格底 + 顶部微光，圆角卡片描边内嵌一条高光线；
/// 缸体为竖向金属渐变（顶面高光、内唇倒角、中线暗槽导轨、两端端盖与四角螺栓），
/// 活塞带两道密封环与磁环点，活塞杆做圆柱高光；到位指示做成"芯片"（到位时描边亮起并透出同色底光）；
/// 底部按钮为深色按键（方向箭头 + 悬停描边发光 + 按下压深 + 未绑定灰显），两键之间留 14px 间距。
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

    /// <summary>原位到位指示芯片（指示灯 + 文字的外框，到位时描边发光）</summary>
    public const string HomeChipTag = "CylHomeChip";

    /// <summary>工位到位指示芯片</summary>
    public const string WorkChipTag = "CylWorkChip";

    /// <summary>动作中/信号异常提示文字</summary>
    public const string MoveTextTag = "CylMoveText";

    /// <summary>活塞杆（长度按行程区宽度自动适配，随活塞一起平移）</summary>
    public const string RodTag = "CylRod";

    /// <summary>活塞宽度（与行程计算的几何口径一致）；internal 以便测试按同一常量断言行程</summary>
    internal const double PistonWidth = 24;

    // ─── 固定配色（异常红、五金件描边、面板网格与按钮三态，不走控件属性，保持示例精简）───

    private static readonly ColorArgb FaultColor = new(255, 214, 69, 57);

    /// <summary>原位方向的强调色（青绿），用于方向箭头与线圈通电光晕</summary>
    private static readonly Color HomeAccent = Color.FromRgb(0x2F, 0xD6, 0xA6);

    /// <summary>工位方向的强调色（蓝），用于方向箭头与线圈通电光晕</summary>
    private static readonly Color WorkAccent = Color.FromRgb(0x2B, 0x8C, 0xFF);

    private static readonly Color BodyEdge = Color.FromRgb(0x5A, 0x73, 0x87);
    private static readonly Color ChamberEdge = Color.FromRgb(0x06, 0x0C, 0x12);
    private static readonly Color PistonEdge = Color.FromRgb(0x1E, 0x2A, 0x36);
    private static readonly Color PistonRing = Color.FromRgb(0x12, 0x1B, 0x24);
    private static readonly Color CapEdge = Color.FromRgb(0x4E, 0x66, 0x7B);
    private static readonly Color BoltFill = Color.FromRgb(0x74, 0x8B, 0x9E);
    private static readonly Color BoltEdge = Color.FromRgb(0x0B, 0x14, 0x1D);

    private static readonly Color ChipBase = Color.FromRgb(0x16, 0x21, 0x2C);
    private static readonly Color ChipEdge = Color.FromRgb(0x35, 0x48, 0x5A);

    private static readonly Color ButtonBorder = Color.FromRgb(0x3A, 0x50, 0x65);
    private static readonly Color ButtonDisabledBorder = Color.FromRgb(0x2B, 0x3A, 0x49);
    private static readonly Color ButtonDisabledFg = Color.FromRgb(0x6B, 0x7E, 0x90);

    // ══════════════════════════════════════════════════════════════
    // 渲染
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 渲染工厂：签名与 <c>WidgetSchema.RenderFactory</c> 一致。
    /// 结构：背景装饰层（微光 + 网格）→ 上排到位芯片 → 中排缸体（端盖/导轨/活塞组/螺栓）
    /// → 动作提示 → 分隔线下的两个输出按钮。
    /// </summary>
    public static FrameworkElement Render(ScreenRenderer renderer, Widget widget, bool designMode)
    {
        var w = (CylinderWidget)widget;

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── 背景装饰：两层圆角 Border 承载（背景填充随圆角裁切，不会从圆角处溢出）──
        var backdrop = new Grid { IsHitTestVisible = false };
        Grid.SetRowSpan(backdrop, 2);
        backdrop.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Math.Max(0, w.BorderRadius)),
            Background = PanelGlow()
        });
        backdrop.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Math.Max(0, w.BorderRadius)),
            Background = PanelGrid()
        });
        // 贴边的一条内高光，避免深色卡片与画面背景糊成一片
        backdrop.Children.Add(new Rectangle
        {
            Height = 1,
            Fill = ToBrush(Colors.White, 0x1A),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10, 1, 10, 0)
        });
        mainGrid.Children.Add(backdrop);

        // ── 气缸图形区 ──
        var graphicHost = new Grid { Margin = new Thickness(8, 6, 8, 2) };
        graphicHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        graphicHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        graphicHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var chips = new Grid();
        chips.Children.Add(MakeLampChip(w, HomeLampTag, HomeChipTag, "原位", ledFirst: true, HorizontalAlignment.Left));
        chips.Children.Add(MakeLampChip(w, WorkLampTag, WorkChipTag, "工位", ledFirst: false, HorizontalAlignment.Right));
        graphicHost.Children.Add(chips);

        var barrel = MakeBarrel(w);
        Grid.SetRow(barrel, 1);
        graphicHost.Children.Add(barrel);

        var moveText = new TextBlock
        {
            Tag = MoveTextTag,
            Text = "",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 1)
        };
        Grid.SetRow(moveText, 2);
        graphicHost.Children.Add(moveText);

        mainGrid.Children.Add(graphicHost);

        // ── 输出按钮区：分隔线 + 两个按键（中间留 14px）──
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        buttons.Children.Add(MakeOutputButton(w, GoHomeButtonTag, "去原位", ArrowLeft, HomeAccent,
            !string.IsNullOrEmpty(w.GoHomeTag), new Thickness(0, 0, 7, 0)));
        buttons.Children.Add(MakeOutputButton(w, GoWorkButtonTag, "去工位", ArrowRight, WorkAccent,
            !string.IsNullOrEmpty(w.GoWorkTag), new Thickness(7, 0, 0, 0)));

        var buttonBar = new Border
        {
            BorderBrush = ToBrush(Colors.White, 0x16),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 7, 0, 7),
            Child = buttons
        };
        Grid.SetRow(buttonBar, 1);
        mainGrid.Children.Add(buttonBar);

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

    /// <summary>
    /// 缸体：竖向金属渐变缸筒 + 顶面高光 + 内唇倒角 + 中线暗槽（活塞杆在其中滑动）+ 两端端盖 + 四角螺栓。
    /// 缸筒高度跟随控件高度自适应，宽度随控件拉伸；活塞/端盖/螺栓用对齐与 Margin 定位，无需改行程口径。
    /// </summary>
    private static Grid MakeBarrel(CylinderWidget w)
    {
        var barrel = new Grid { Margin = new Thickness(10, 6, 10, 2), MinHeight = 22 };

        // 缸筒
        barrel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = BodyGradient(w.BodyColor),
            BorderBrush = ToBrush(BodyEdge),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.4
            }
        });
        // 顶面高光
        barrel.Children.Add(new Rectangle
        {
            Height = 1,
            Fill = ToBrush(Colors.White, 0x33),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(7, 3, 7, 0),
            IsHitTestVisible = false
        });
        // 内唇高光：贴内缘一圈淡白细线，给缸筒做出金属倒角
        barrel.Children.Add(new Border
        {
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            BorderBrush = ToBrush(Colors.White, 0x1C),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        });
        // 内腔导轨：缸筒中线上的一条暗槽，活塞杆在其中滑动（不铺满整段，保留缸体金属面）
        barrel.Children.Add(new Border
        {
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 7, 0),
            CornerRadius = new CornerRadius(5),
            Background = RailGradient(),
            BorderBrush = ToBrush(ChamberEdge),
            BorderThickness = new Thickness(0.8),
            IsHitTestVisible = false
        });

        // 行程区（只提供几何口径：ActualWidth - 活塞宽 = 行程，不画底）
        // ClipToBounds：活塞杆随活塞推出时从端盖处收住，不会溢出到控件外压住旁边控件
        var chamber = new Border
        {
            Tag = TravelTag,
            Margin = new Thickness(6, 0, 6, 0),
            Background = null,
            ClipToBounds = true
        };

        var slider = new Grid { Tag = SliderTag, RenderTransform = new TranslateTransform() };

        // 活塞杆：圆柱高光横向渐变，长度在刷新时按行程区宽度适配（缩回时横贯缸体、伸出时收进端盖）
        slider.Children.Add(new Rectangle
        {
            Tag = RodTag,
            Width = 22,
            Height = 9,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(PistonWidth - 2, 0, 0, 0),
            RadiusX = 4,
            RadiusY = 4,
            Fill = RodGradient(),
            Stroke = ToBrush(ChamberEdge),
            StrokeThickness = 0.6
        });

        // 活塞：金属渐变 + 上下两道密封环 + 中心磁环点（磁环触发两端磁性开关）
        var piston = new Grid
        {
            Width = PistonWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 3, 0, 3)
        };
        piston.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = PistonGradient(w.PistonColor),
            BorderBrush = ToBrush(PistonEdge),
            BorderThickness = new Thickness(1)
        });
        piston.Children.Add(new Rectangle
        {
            Height = 3,
            Fill = ToBrush(PistonRing, 0xE0),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 3, 2, 0)
        });
        piston.Children.Add(new Rectangle
        {
            Height = 3,
            Fill = ToBrush(PistonRing, 0xE0),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(2, 0, 2, 3)
        });
        piston.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = ToBrush(new ColorArgb(255, 255, 202, 74)),
            Stroke = ToBrush(new ColorArgb(255, 140, 96, 20)),
            StrokeThickness = 0.6
        });
        slider.Children.Add(piston);

        chamber.Child = slider;
        barrel.Children.Add(chamber);

        // 两端端盖（盖在运动组之上，活塞杆从右端盖的杆孔穿出；内缩 1px 不破坏缸筒圆角）
        barrel.Children.Add(new Border
        {
            Width = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(3),
            Background = CapGradient(),
            BorderBrush = ToBrush(CapEdge),
            BorderThickness = new Thickness(0.8),
            Margin = new Thickness(1)
        });
        var rightCap = new Border
        {
            Width = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(3),
            Background = CapGradient(),
            BorderBrush = ToBrush(CapEdge),
            BorderThickness = new Thickness(0.8),
            Margin = new Thickness(1)
        };
        rightCap.Child = new Rectangle
        {
            Width = 4,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RadiusX = 2,
            RadiusY = 2,
            Fill = ToBrush(ChamberEdge)
        };
        barrel.Children.Add(rightCap);

        // 缸筒四角螺栓
        barrel.Children.Add(MakeBolt(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(18, 5, 0, 0)));
        barrel.Children.Add(MakeBolt(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 5, 18, 0)));
        barrel.Children.Add(MakeBolt(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(18, 0, 0, 5)));
        barrel.Children.Add(MakeBolt(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 18, 5)));

        return barrel;
    }

    private static Ellipse MakeBolt(HorizontalAlignment h, VerticalAlignment v, Thickness margin) => new()
    {
        Width = 4,
        Height = 4,
        HorizontalAlignment = h,
        VerticalAlignment = v,
        Margin = margin,
        Fill = ToBrush(BoltFill),
        Stroke = ToBrush(BoltEdge),
        StrokeThickness = 0.8,
        IsHitTestVisible = false
    };

    /// <summary>
    /// 到位指示芯片：圆角深色底 + 小圆灯（径向渐变）+ 标签；到位时整块描边亮起并透出同色底光。
    /// 左芯片灯在文字左侧、右芯片灯在文字右侧，两角对称。
    /// </summary>
    private static Border MakeLampChip(CylinderWidget w, string lampTag, string chipTag, string label,
        bool ledFirst, HorizontalAlignment align)
    {
        var led = new Ellipse
        {
            Tag = lampTag,
            Width = 10,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = LampFill(w.OffColor),
            Stroke = ToBrush(Shade(w.OffColor, -45)),
            StrokeThickness = 1
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ToBrush(w.TextColor)
        };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        if (ledFirst)
        {
            line.Children.Add(led);
            text.Margin = new Thickness(6, 0, 0, 0);
            line.Children.Add(text);
        }
        else
        {
            line.Children.Add(text);
            led.Margin = new Thickness(6, 0, 0, 0);
            line.Children.Add(led);
        }

        return new Border
        {
            Tag = chipTag,
            Child = line,
            Background = ToBrush(ChipBase),
            BorderBrush = ToBrush(ChipEdge),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3, 8, 3),
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = align == HorizontalAlignment.Left ? new Thickness(2, 0, 0, 0) : new Thickness(0, 0, 2, 0),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 8,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.35
            }
        };
    }

    /// <summary>
    /// 输出按钮：本地 Style 显式模板（深色渐变 + 方向强调色箭头 + 悬停描边发光 + 按下压深 + 禁用灰显，
    /// 压掉主题隐式 Button 样式，设计/运行两态观感一致）；未绑定输出变量的按钮禁用并给出提示。
    /// </summary>
    private static System.Windows.Controls.Button MakeOutputButton(CylinderWidget w, string tag, string text,
        string arrowData, Color accent, bool bound, Thickness margin)
    {
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(arrowData),
            Fill = ToBrush(accent),
            Width = 7,
            Height = 9,
            Stretch = Stretch.Fill,
            VerticalAlignment = VerticalAlignment.Center
        };
        var label = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        content.Children.Add(arrow);
        content.Children.Add(label);

        var button = new System.Windows.Controls.Button
        {
            Tag = tag,
            Content = content,
            MinWidth = 96,
            Margin = margin,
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
                new Setter(System.Windows.Controls.Control.ForegroundProperty,
                    ToBrush(new ColorArgb(255, 234, 243, 251))),
                new Setter(System.Windows.Controls.Control.FontWeightProperty, FontWeights.SemiBold),
                new Setter(System.Windows.Controls.Control.FontSizeProperty, 12.0)
            }
        };

        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var bg = new FrameworkElementFactory(typeof(Border), "bg");
        bg.SetValue(Border.BackgroundProperty, ButtonGradient(0x26, 0x37, 0x4A, 0x1B, 0x28, 0x36));
        bg.SetValue(Border.BorderBrushProperty, ToBrush(ButtonBorder));
        bg.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bg.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bg.SetValue(Border.PaddingProperty, new Thickness(16, 6, 16, 6));
        var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
        contentPresenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentPresenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bg.AppendChild(contentPresenter);
        template.VisualTree = bg;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, ButtonGradient(0x2E, 0x41, 0x56, 0x22, 0x30, 0x40), "bg"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, ToBrush(accent, 0xC0), "bg"));
        hover.Setters.Add(new Setter(UIElement.EffectProperty, Glow(accent, 10, 0.35), "bg"));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, ButtonGradient(0x18, 0x24, 0x30, 0x12, 0x1C, 0x26), "bg"));
        pressed.Setters.Add(new Setter(Border.BorderBrushProperty, ToBrush(accent), "bg"));
        pressed.Setters.Add(new Setter(UIElement.EffectProperty, Glow(accent, 6, 0.25), "bg"));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Border.BackgroundProperty, ButtonGradient(0x1C, 0x24, 0x2E, 0x16, 0x1D, 0x25), "bg"));
        disabled.Setters.Add(new Setter(Border.BorderBrushProperty, ToBrush(ButtonDisabledBorder), "bg"));
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55, "bg"));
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
    /// 顺带按两个输出变量点亮对应按钮的线圈光晕（阀门线圈真正得电才亮，不是"点了就亮"）。
    /// </summary>
    public static void Update(FrameworkElement fe, Widget widget, string? bindingKey,
        IReadOnlyDictionary<string, TagValue> values)
    {
        if (widget is not CylinderWidget w) return;
        ApplyState(fe, w, TryReadBool(values, w.HomeSensorTag), TryReadBool(values, w.WorkSensorTag));
        ApplyCoilGlow(fe, GoHomeButtonTag, TryReadBool(values, w.GoHomeTag), HomeAccent);
        ApplyCoilGlow(fe, GoWorkButtonTag, TryReadBool(values, w.GoWorkTag), WorkAccent);
    }

    /// <summary>
    /// 把到位状态应用到已渲染元素（与 <see cref="Update"/> 分离，便于脱离 Runtime 单测与设计态预览复用）。
    /// 状态机：原位亮=活塞缩回 | 工位亮=活塞伸出 | 都不亮=动作中（保持当前位置）| 双亮=信号异常红显。
    /// 按轮询节拍运行，所有视觉更新都做同值防抖，避免 200ms 一次的无效重绘。
    /// </summary>
    public static void ApplyState(FrameworkElement fe, CylinderWidget w, bool homeOn, bool workOn)
    {
        var fault = homeOn && workOn;

        ApplyLamp(fe, HomeLampTag, HomeChipTag, fault, homeOn, w.OnColor, w.OffColor);
        ApplyLamp(fe, WorkLampTag, WorkChipTag, fault, workOn, w.WorkOnColor, w.OffColor);

        if (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, SliderTag) is { } slider)
        {
            // 行程 = 行程区宽度 - 活塞宽；布局未完成时 ActualWidth=0，退化为原位
            var travelWidth = Math.Max(0,
                (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, TravelTag)?.ActualWidth ?? 0) - PistonWidth);

            // 活塞杆长度跟随行程区宽度：缩回时横贯缸筒（顶端贴住右端盖），拉伸控件时同步变化
            if (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, RodTag) is { } rod
                && Math.Abs(rod.Width - travelWidth) > 0.5)
                rod.Width = travelWidth;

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

    /// <summary>到位灯与芯片刷新：灯=径向渐变 + 同色光晕；芯片=到位时描边亮起 + 同色蒙层 + 外发光。</summary>
    private static void ApplyLamp(FrameworkElement fe, string lampTag, string chipTag, bool fault, bool on,
        ColorArgb onColor, ColorArgb offColor)
    {
        var color = fault ? FaultColor : on ? onColor : offColor;
        var lit = on || fault;

        if (ScreenRenderer.FindTaggedChild<Ellipse>(fe, lampTag) is { } lamp)
        {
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

        if (ScreenRenderer.FindTaggedChild<Border>(fe, chipTag) is { } chip)
        {
            var accent = ToMedia(color);
            var bg = lit ? Mix(ChipBase, accent, 0.16) : ChipBase;
            var edge = lit ? Mix(ChipEdge, accent, 0.8) : ChipEdge;

            if (chip.Background is not SolidColorBrush bgBrush || bgBrush.Color != bg)
                chip.Background = new SolidColorBrush(bg);
            if (chip.BorderBrush is not SolidColorBrush edgeBrush || edgeBrush.Color != edge)
                chip.BorderBrush = new SolidColorBrush(edge);

            // 芯片外发光只描一层淡光，别盖过按钮的线圈光晕
            if (lit)
            {
                if (chip.Effect is not DropShadowEffect chipGlow
                    || chipGlow.Color != accent
                    || chipGlow.ShadowDepth > 0)
                {
                    chip.Effect = new DropShadowEffect
                    {
                        Color = accent,
                        BlurRadius = 10,
                        ShadowDepth = 0,
                        Opacity = 0.45
                    };
                }
            }
            else if (chip.Effect is not DropShadowEffect { ShadowDepth: > 0 })
            {
                // 回到"芯片默认阴影"（阴影贴图保留体积感）
                chip.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 1,
                    Direction = 270,
                    Opacity = 0.35
                };
            }
        }
    }

    /// <summary>输出按钮的线圈光晕：对应输出为 true 时按钮外圈亮起方向强调色。</summary>
    private static void ApplyCoilGlow(FrameworkElement fe, string buttonTag, bool on, Color accent)
    {
        if (ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(fe, buttonTag) is not { } button) return;

        if (on)
        {
            if (button.Effect is not DropShadowEffect glow || glow.Color != accent)
                button.Effect = new DropShadowEffect
                {
                    Color = accent,
                    BlurRadius = 9,
                    ShadowDepth = 0,
                    Opacity = 0.7
                };
        }
        else if (button.Effect != null)
        {
            button.Effect = null;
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

    /// <summary>面板微光：顶部一层淡白提亮，底部压暗收边，做出"卡面受光"的层次。</summary>
    private static Brush PanelGlow() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF), 0),
            new GradientStop(Color.FromArgb(0x06, 0xFF, 0xFF, 0xFF), 0.4),
            new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.62),
            new GradientStop(Color.FromArgb(0x22, 0x00, 0x00, 0x00), 1)
        }
    };

    /// <summary>面板网格：22px 一张淡白线网（与示例的工程网格一致），随圆角裁切。</summary>
    private static Brush PanelGrid()
    {
        var lines = new GeometryGroup();
        lines.Children.Add(new LineGeometry(new Point(0, 0), new Point(22, 0)));
        lines.Children.Add(new LineGeometry(new Point(0, 0), new Point(0, 22)));
        var drawing = new GeometryDrawing(
            null,
            new Pen(new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)), 1),
            lines);
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 22, 22),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 22, 22),
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>缸体：以控件「缸体颜色」为基准的竖向金属渐变（顶面亮、中段压暗、底部回光）。</summary>
    private static Brush BodyGradient(ColorArgb baseColor)
    {
        var c = ToMedia(baseColor);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Lighten(c, 0.16), 0),
                new GradientStop(Darken(c, 0.2), 0.16),
                new GradientStop(Darken(c, 0.46), 0.5),
                new GradientStop(Darken(c, 0.34), 0.84),
                new GradientStop(Lighten(Darken(c, 0.1), 0.12), 1)
            }
        };
    }

    /// <summary>内腔导轨：比缸体更深的暗槽（上沿最暗，模拟内凹）。</summary>
    private static Brush RailGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x06, 0x0A, 0x0F), 0),
            new GradientStop(Color.FromRgb(0x14, 0x1E, 0x28), 0.5),
            new GradientStop(Color.FromRgb(0x24, 0x33, 0x41), 1)
        }
    };

    /// <summary>端盖：亮-暗-暗-回光的竖向渐变，与缸体拉开层次。</summary>
    private static Brush CapGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x4A, 0x60, 0x75), 0),
            new GradientStop(Color.FromRgb(0x26, 0x36, 0x46), 0.45),
            new GradientStop(Color.FromRgb(0x17, 0x24, 0x30), 0.55),
            new GradientStop(Color.FromRgb(0x3D, 0x52, 0x66), 1)
        }
    };

    /// <summary>活塞杆：竖向三段渐变模拟圆柱高光。</summary>
    private static Brush RodGradient() => new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xF2, 0xF7, 0xFB), 0),
            new GradientStop(Color.FromRgb(0x8F, 0xA2, 0xB5), 0.5),
            new GradientStop(Color.FromRgb(0xD4, 0xE0, 0xEA), 1)
        }
    };

    /// <summary>活塞：以控件「活塞颜色」为基准的横向渐变（左亮-中暗-右回光），塑造金属柱体。</summary>
    private static Brush PistonGradient(ColorArgb baseColor)
    {
        var c = ToMedia(baseColor);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Lighten(c, 0.48), 0),
                new GradientStop(Lighten(c, 0.12), 0.3),
                new GradientStop(Darken(c, 0.18), 0.68),
                new GradientStop(Lighten(c, 0.3), 1)
            }
        };
    }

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

    private static Effect Glow(Color color, double blur, double opacity) => new DropShadowEffect
    {
        Color = color,
        BlurRadius = blur,
        ShadowDepth = 0,
        Opacity = opacity
    };

    private static SolidColorBrush ToBrush(ColorArgb c) => new(ToMedia(c));

    private static SolidColorBrush ToBrush(Color c) => new(c);

    private static SolidColorBrush ToBrush(Color c, byte alpha) => new(Color.FromArgb(alpha, c.R, c.G, c.B));

    private static Color ToMedia(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static Color Lighten(Color c, double f) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * f),
        (byte)(c.G + (255 - c.G) * f),
        (byte)(c.B + (255 - c.B) * f));

    private static Color Darken(Color c, double f) => Color.FromRgb(
        (byte)(c.R * (1 - f)),
        (byte)(c.G * (1 - f)),
        (byte)(c.B * (1 - f)));

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    /// <summary>颜色明暗微调（负数变暗），用于灯圈等描边层次。</summary>
    private static ColorArgb Shade(ColorArgb c, int delta) => new(
        c.A,
        (byte)Math.Clamp(c.R + delta, 0, 255),
        (byte)Math.Clamp(c.G + delta, 0, 255),
        (byte)Math.Clamp(c.B + delta, 0, 255));

    // 方向箭头几何（7×9，填充后即实心三角）
    private const string ArrowLeft = "M 2,0 L 2,9 L 7,4.5 Z";
    private const string ArrowRight = "M 5,0 L 5,9 L 0,4.5 Z";
}
