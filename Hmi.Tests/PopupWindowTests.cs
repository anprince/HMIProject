using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 弹出窗口元件（威纶通「弹出窗口」对象）的回归测试。
/// <para>
/// 覆盖四层：序列化往返（新 $type 必须能被严格加载识别）、注册表登记（工具箱/属性面板/渲染共用）、
/// 占位渲染（设计期能看出弹的是哪张画面）、定位与关闭规则（纯函数，最容易错且在运行端只能靠肉眼发现）。
/// </para>
/// </summary>
public class PopupWindowTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    /// <summary>与 ProjectService.JsonOptions 同口径。</summary>
    private static JsonSerializerOptions Options() => new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        IncludeFields = true,
        Converters = { new WidgetJsonConverter(), new ColorArgbJsonConverter() }
    };

    // ══════════════════════════════════════════════════════════════
    // ① 序列化 + 注册
    // ══════════════════════════════════════════════════════════════

    [Fact]
    public void PopupWindow_JsonRoundTrip_KeepsAllProperties()
    {
        var widget = new PopupWindowWidget
        {
            Name = "报警弹窗",
            X = 10, Y = 20, Width = 120, Height = 40,
            TargetScreenId = "scr-popup-alarm",
            Title = "报警详情",
            Label = "查看",
            TriggerMode = PopupTriggerMode.BitLevel,
            TagName = "IO.AlarmShow",
            PositionMode = PopupPositionMode.Center,
            OffsetX = 12, OffsetY = -8,
            AbsoluteX = 100, AbsoluteY = 50,
            PopupWidth = 400, PopupHeight = 260,
            ZOrder = 3,
            ShowTitleBar = false,
            ShowCloseButton = false,
            AllowDrag = false,
            FrameBackgroundColor = new ColorArgb(255, 30, 30, 30),
            BorderColor = new ColorArgb(255, 33, 150, 243),
            BorderRadius = 10,
            ShowShadow = false,
            BackgroundColor = new ColorArgb(255, 0, 120, 200),
            FontColor = new ColorArgb(255, 255, 255, 255),
            FontSize = 14,
            DimBackground = false,
            OverlayColor = new ColorArgb(64, 0, 0, 0),
            CloseOnOutsideClick = false,
            AutoCloseSeconds = 5,
        };

        var json = JsonSerializer.Serialize<Widget>(widget, Options());
        Assert.Contains("\"$type\":\"PopupWindow\"", json);

        var restored = Assert.IsType<PopupWindowWidget>(
            JsonSerializer.Deserialize<Widget>(json, Options()));

        Assert.Equal(widget.TargetScreenId, restored.TargetScreenId);
        Assert.Equal(widget.Title, restored.Title);
        Assert.Equal(widget.Label, restored.Label);
        Assert.Equal(PopupTriggerMode.BitLevel, restored.TriggerMode);
        Assert.Equal("IO.AlarmShow", restored.TagName);
        Assert.Equal(PopupPositionMode.Center, restored.PositionMode);
        Assert.Equal(12, restored.OffsetX);
        Assert.Equal(-8, restored.OffsetY);
        Assert.Equal(100, restored.AbsoluteX);
        Assert.Equal(50, restored.AbsoluteY);
        Assert.Equal(400, restored.PopupWidth);
        Assert.Equal(260, restored.PopupHeight);
        Assert.Equal(3, restored.ZOrder);
        Assert.False(restored.ShowTitleBar);
        Assert.False(restored.ShowCloseButton);
        Assert.False(restored.AllowDrag);
        Assert.Equal(10, restored.BorderRadius);
        Assert.False(restored.ShowShadow);
        Assert.False(restored.DimBackground);
        Assert.False(restored.CloseOnOutsideClick);
        Assert.Equal(5, restored.AutoCloseSeconds);
        Assert.Equal(new ColorArgb(255, 0, 120, 200), restored.BackgroundColor);
        Assert.Equal(new ColorArgb(255, 255, 255, 255), restored.FontColor);
        Assert.Equal(new ColorArgb(64, 0, 0, 0), restored.OverlayColor);
        Assert.Equal(new ColorArgb(255, 30, 30, 30), restored.FrameBackgroundColor);
        Assert.Equal(new ColorArgb(255, 33, 150, 243), restored.BorderColor);
    }

    [Fact]
    public void PopupWindow_IsRegisteredWithSchemaAndIcon()
    {
        var registry = WidgetRegistry.CreateDefault();
        var schema = registry.GetSchema(typeof(PopupWindowWidget));

        Assert.NotNull(schema);
        Assert.Equal(nameof(WidgetType.PopupWindow), schema!.Discriminator);
        Assert.Equal("系统", schema.Category);
        Assert.Equal("弹出窗口", schema.DisplayName);

        // 工具箱图标键必须在 IconGlyph 表里（否则工具箱显示空白/豆腐块）
        Assert.Contains(IconGlyph.GetAllIcons(), kv => kv.Key == schema.IconKey);

        // 关键属性必须出现在属性面板里（否则用户配不出弹窗）
        var names = schema.Properties.Select(p => p.Name).ToHashSet();
        Assert.Contains(nameof(PopupWindowWidget.TargetScreenId), names);
        Assert.Contains(nameof(PopupWindowWidget.TriggerMode), names);
        Assert.Contains(nameof(PopupWindowWidget.PositionMode), names);
        Assert.Contains(nameof(PopupWindowWidget.DimBackground), names);
        // 位触发要用变量：DataBoundWidget 的统一注入必须生效
        Assert.Contains(nameof(PopupWindowWidget.TagName), names);

        // 目标画面用画面选择器编辑器，变量用变量选择器
        Assert.Equal("ScreenSelector",
            schema.Properties.First(p => p.Name == nameof(PopupWindowWidget.TargetScreenId)).Editor);
        Assert.Equal("TagPicker",
            schema.Properties.First(p => p.Name == nameof(PopupWindowWidget.TagName)).Editor);
    }

    // ══════════════════════════════════════════════════════════════
    // ② 占位渲染
    // ══════════════════════════════════════════════════════════════

    [Fact]
    public void DesignRender_ShowsTargetScreenName() => RunInSta(() =>
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s)
        {
            ScreenNameResolver = id => id == "scr-alarm" ? "报警详情" : null,
        };

        var w = new PopupWindowWidget { Label = "查看", TargetScreenId = "scr-alarm" };
        var button = Assert.IsType<Button>(renderer.Render(w, designMode: true));

        Assert.Contains("查看", button.Content as string);
        Assert.Contains("报警详情", button.Content as string);
        Assert.False(button.IsHitTestVisible);   // 设计态必须可穿透，否则选不中控件
    });

    [Fact]
    public void DesignRender_UnassignedScreen_HintsClearly() => RunInSta(() =>
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var w = new PopupWindowWidget { Label = "弹窗" };

        var button = Assert.IsType<Button>(renderer.Render(w, designMode: true));

        Assert.Contains("未指定画面", button.Content as string);
        Assert.NotNull(button.ToolTip);
    });

    [Fact]
    public void RuntimeRender_IsClickableButtonWithLabel() => RunInSta(() =>
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var w = new PopupWindowWidget { Label = "设置", TargetScreenId = "scr-setup" };

        var button = Assert.IsType<Button>(renderer.Render(w, designMode: false));

        Assert.Equal("设置", button.Content as string);  // 运行端不加"· 画面名"后缀
        Assert.True(button.IsHitTestVisible);
        Assert.Same(w, button.Tag);
    });

    // ══════════════════════════════════════════════════════════════
    // ③ 定位
    // ══════════════════════════════════════════════════════════════

    [Fact]
    public void Layout_AlignToObject_UsesAnchorPlusOffset()
    {
        var pos = PopupLayout.Compute(PopupPositionMode.AlignToObject,
            new RectD(100, 200, 80, 36), popupWidth: 300, popupHeight: 200,
            hostWidth: 1024, hostHeight: 768, offsetX: 10, offsetY: 5);

        Assert.Equal(110, pos.X);
        Assert.Equal(205, pos.Y);
    }

    [Fact]
    public void Layout_Center_IgnoresAnchor()
    {
        var pos = PopupLayout.Compute(PopupPositionMode.Center,
            new RectD(0, 0, 50, 50), popupWidth: 400, popupHeight: 200,
            hostWidth: 1000, hostHeight: 600);

        Assert.Equal(300, pos.X);
        Assert.Equal(200, pos.Y);
    }

    [Fact]
    public void Layout_Absolute_UsesAbsoluteCoordinates()
    {
        var pos = PopupLayout.Compute(PopupPositionMode.Absolute,
            RectD.Empty, popupWidth: 200, popupHeight: 100,
            hostWidth: 1000, hostHeight: 600, absoluteX: 40, absoluteY: 60);

        Assert.Equal(40, pos.X);
        Assert.Equal(60, pos.Y);
    }

    [Fact]
    public void Layout_ClampsIntoHost()
    {
        // 右侧越界 → 贴右
        var right = PopupLayout.Compute(PopupPositionMode.Absolute,
            RectD.Empty, popupWidth: 300, popupHeight: 200, hostWidth: 800, hostHeight: 600,
            absoluteX: 700, absoluteY: 500);
        Assert.Equal(500, right.X);
        Assert.Equal(400, right.Y);

        // 负偏移 → 贴左上
        var left = PopupLayout.Compute(PopupPositionMode.AlignToObject,
            new RectD(20, 30, 10, 10), popupWidth: 200, popupHeight: 100,
            hostWidth: 800, hostHeight: 600, offsetX: -500, offsetY: -500);
        Assert.Equal(0, left.X);
        Assert.Equal(0, left.Y);

        // 窗口比宿主还大 → 也贴 0，保证标题栏/关闭按钮可点到
        var huge = PopupLayout.Compute(PopupPositionMode.Center,
            RectD.Empty, popupWidth: 2000, popupHeight: 1000, hostWidth: 800, hostHeight: 600);
        Assert.Equal(0, huge.X);
        Assert.Equal(0, huge.Y);
    }

    // ══════════════════════════════════════════════════════════════
    // ④ 关闭规则
    // ══════════════════════════════════════════════════════════════

    [Fact]
    public void CloseRule_AutoClose_OnlyWhenConfiguredAndElapsed()
    {
        var opened = new DateTime(2026, 12, 1, 8, 0, 0);

        var noTimeout = new PopupWindowWidget { AutoCloseSeconds = 0 };
        Assert.False(PopupCloseRule.ShouldAutoClose(noTimeout, opened, opened.AddHours(1)));

        var timeout = new PopupWindowWidget { AutoCloseSeconds = 3 };
        Assert.False(PopupCloseRule.ShouldAutoClose(timeout, opened, opened.AddSeconds(2.9)));
        Assert.True(PopupCloseRule.ShouldAutoClose(timeout, opened, opened.AddSeconds(3)));
    }

    [Fact]
    public void CloseRule_BitLevel_OpensOnTrueClosesOnFalseIgnoresUnknown()
    {
        Assert.True(PopupCloseRule.ShouldOpenByBit(PopupTriggerMode.BitLevel, true));
        Assert.False(PopupCloseRule.ShouldOpenByBit(PopupTriggerMode.BitLevel, false));
        Assert.True(PopupCloseRule.ShouldCloseByBit(PopupTriggerMode.BitLevel, false));
        Assert.False(PopupCloseRule.ShouldCloseByBit(PopupTriggerMode.BitLevel, true));

        // 读不到值（通信中断/未绑定）时既不打开也不关闭，避免误关用户正在看的窗口
        Assert.False(PopupCloseRule.ShouldOpenByBit(PopupTriggerMode.BitLevel, null));
        Assert.False(PopupCloseRule.ShouldCloseByBit(PopupTriggerMode.BitLevel, null));

        // 点击触发不参与位判定
        Assert.False(PopupCloseRule.ShouldOpenByBit(PopupTriggerMode.Click, true));
        Assert.False(PopupCloseRule.ShouldCloseByBit(PopupTriggerMode.Click, false));
    }

    [Fact]
    public void DeepClone_GivesNewIdAndKeepsConfig()
    {
        var w = new PopupWindowWidget
        {
            TargetScreenId = "scr-x",
            TriggerMode = PopupTriggerMode.BitLevel,
            TagName = "IO.Show",
            AutoCloseSeconds = 7,
        };

        var clone = Assert.IsType<PopupWindowWidget>(w.DeepClone());

        Assert.NotEqual(w.Id, clone.Id);
        Assert.Equal("scr-x", clone.TargetScreenId);
        Assert.Equal(PopupTriggerMode.BitLevel, clone.TriggerMode);
        Assert.Equal("IO.Show", clone.TagName);
        Assert.Equal(7, clone.AutoCloseSeconds);
    }

    // ══════════════════════════════════════════════════════════════
    // ⑤ 标题栏拖动 vs ✕ 关闭按钮
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 拖动监听的是 Preview（隧道）事件，祖先先于 ✕ 收到按下。
    /// 若拖动在 Preview 里无条件 CaptureMouse + Handled=true，Button 就永远收不到 MouseDown/Up，
    /// Click 不触发 —— 表现为"点 ✕ 关不掉弹窗"。
    /// </summary>
    [Fact]
    public void TitleBarDrag_DoesNotSwallowCloseButtonInput() => RunInSta(() =>
    {
        var (_, close, glyph, title) = BuildTitleBar();

        // 事件源是按钮内部的图标时也要认得出（真实输入的 OriginalSource 是图标，不是按钮）
        Assert.True(PopupTitleBarDrag.IsFromButton(glyph));
        Assert.True(PopupTitleBarDrag.IsFromButton(close));
        Assert.False(PopupTitleBarDrag.IsFromButton(title));

        var onClose = PreviewDownAt(glyph);
        glyph.RaiseEvent(onClose);
        Assert.False(onClose.Handled);      // 放行 → Button 能收到按下、Click 生效

        // 标题文字上的按下仍然当拖动起点
        var onTitle = PreviewDownAt(title);
        title.RaiseEvent(onTitle);
        Assert.True(onTitle.Handled);
    });

    /// <summary>搭一棵「宿主 → 外框 → 标题栏(Grid) + ✕ 按钮」的最小视觉树，并挂上生产用的拖动处理。</summary>
    private static (Grid Bar, Button Close, TextBlock Glyph, TextBlock Title) BuildTitleBar()
    {
        var bar = new Grid { Width = 400, Height = 28 };
        var title = new TextBlock { Text = "Popup verify" };
        var glyph = new TextBlock { Text = "x" };
        var close = new Button { Content = glyph, Width = 32, Height = 28 };
        bar.Children.Add(title);
        bar.Children.Add(close);

        var frame = new Border { Margin = new Thickness(10, 20, 0, 0), Child = bar };
        var host = new Canvas { Width = 800, Height = 600 };
        host.Children.Add(frame);

        bar.Measure(new Size(400, 28));
        bar.Arrange(new Rect(0, 0, 400, 28));
        close.ApplyTemplate();
        bar.UpdateLayout();

        PopupTitleBarDrag.Attach(bar, frame, host);
        return (bar, close, glyph, title);
    }

    private static MouseButtonEventArgs PreviewDownAt(UIElement source) => new(Mouse.PrimaryDevice, 0, MouseButton.Left)
    {
        // 真实输入走隧道的 Mouse.PreviewMouseDown，UIElement 再把它派生成 PreviewMouseLeftButtonDown
        RoutedEvent = Mouse.PreviewMouseDownEvent,
        Source = source,
    };
}
