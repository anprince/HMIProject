using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 显式词条字段（TextKey / OnTextKey / OffTextKey / TooltipKey）的渲染契约：
/// 有 Key 就用 Key，Key 查不到回退字面量，旧的 <c>@lang:</c> 前缀继续可用。
/// </summary>
public class LocalizedTextKeyTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }

    /// <summary>与 LocalizationService 同口径：带 @lang: 前缀先剥前缀；查不到返回 key 本身。</summary>
    private static ScreenRenderer CreateRenderer(params (string Key, string Value)[] entries)
    {
        var map = entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        return new ScreenRenderer(WidgetRegistry.Default, text =>
        {
            var key = text.StartsWith("@lang:", StringComparison.Ordinal) ? text[6..] : text;
            return map.TryGetValue(key, out var value) ? value : key;
        });
    }

    [Fact]
    public void TextLabel_TextKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.BtnStart.Text", "启动"));
            var w = new TextLabelWidget { Text = "Button", TextKey = "Main.BtnStart.Text" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("启动", Assert.IsType<TextBlock>(Assert.IsType<Border>(fe).Child).Text);
        });
    }

    [Fact]
    public void TextLabel_MissingKey_FallsBackToLiteral()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var w = new TextLabelWidget { Text = "现场文案", TextKey = "Missing.Key" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("现场文案", Assert.IsType<TextBlock>(Assert.IsType<Border>(fe).Child).Text);
        });
    }

    [Fact]
    public void TextLabel_LegacyAtLangPrefix_StillResolves()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("no_alarm", "无报警"));
            var w = new TextLabelWidget { Text = "@lang:no_alarm" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("无报警", Assert.IsType<TextBlock>(Assert.IsType<Border>(fe).Child).Text);
        });
    }

    [Fact]
    public void Button_TextKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.BtnStop.Text", "停止"));
            var w = new ButtonWidget { Text = "Button", TextKey = "Main.BtnStop.Text" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("停止", Assert.IsType<System.Windows.Controls.Button>(fe).Content);
        });
    }

    [Fact]
    public void ScrollLabel_TextKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Marquee.Text", "设备运行中"));
            var w = new ScrollLabelWidget { Text = "请输入滚动标签", TextKey = "Main.Marquee.Text" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("设备运行中", FindFirstText(fe));
        });
    }

    [Fact]
    public void ToggleSwitch_OnOffTextKey_Wins()
    {
        RunInSta(() =>
        {
            // 开关渲染成"Button 包 Grid"（Content 在模板应用后才进视觉树），
            // 这里直接构造 ApplyToggleState 需要的三个带标记子元素，验证文案解析契约。
            var renderer = CreateRenderer(("Main.Switch.On", "开"), ("Main.Switch.Off", "关"));
            var w = new ToggleSwitchWidget
            {
                OnText = "ON",
                OffText = "OFF",
                OnTextKey = "Main.Switch.On",
                OffTextKey = "Main.Switch.Off",
            };

            var text = new TextBlock { Tag = "ToggleText" };
            var grid = new Grid();
            grid.Children.Add(new Border { Tag = "ToggleTrack" });
            grid.Children.Add(new Border { Tag = "ToggleThumb" });
            grid.Children.Add(text);

            ScreenRenderer.ApplyToggleState(grid, w, isOn: true, renderer.Translate);
            Assert.Equal("开", text.Text);

            ScreenRenderer.ApplyToggleState(grid, w, isOn: false, renderer.Translate);
            Assert.Equal("关", text.Text);
        });
    }

    [Fact]
    public void TooltipKey_Resolves()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Lamp.Tip", "指示灯"));
            var w = new LampWidget { TooltipKey = "Main.Lamp.Tip" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("指示灯", fe.ToolTip);
        });
    }

    [Fact]
    public void RefreshLocalizedTexts_UpdatesPureTextInPlace()
    {
        RunInSta(() =>
        {
            var translations = new Dictionary<string, string> { ["Main.Label.Text"] = "旧文案" };
            var renderer = new ScreenRenderer(WidgetRegistry.Default,
                key => translations.TryGetValue(key, out var value) ? value : key);

            var canvas = new Canvas();
            canvas.Children.Add(renderer.Render(
                new TextLabelWidget { TextKey = "Main.Label.Text" }, designMode: false));

            translations["Main.Label.Text"] = "新文案";
            var pending = renderer.RefreshLocalizedTexts(canvas);

            Assert.Empty(pending);
            Assert.Equal("新文案", FindFirstText(canvas));
        });
    }

    [Fact]
    public void RefreshLocalizedTexts_ReturnsRenderTimeChromeForRebuild()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var canvas = new Canvas();
            canvas.Children.Add(renderer.Render(new UserLoginWidget(), designMode: false));

            var pending = renderer.RefreshLocalizedTexts(canvas);

            var item = Assert.Single(pending);
            Assert.IsType<UserLoginWidget>(item.Widget);
        });
    }

    [Fact]
    public void ScreenJump_LabelKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Nav.Next", "下一页"));
            var w = new ScreenJumpWidget { Label = ">>", LabelKey = "Main.Nav.Next" };

            var fe = renderer.Render(w, designMode: false);
            var button = FindFirstButton(fe);

            Assert.NotNull(button);
            Assert.Equal("下一页", button!.Content);
        });
    }

    [Fact]
    public void PopupWindow_LabelKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Popup.Open", "打开弹窗"));
            var w = new PopupWindowWidget { Label = "弹窗", LabelKey = "Main.Popup.Open" };

            var fe = renderer.Render(w, designMode: false);
            var button = FindFirstButton(fe);

            Assert.NotNull(button);
            Assert.Equal("打开弹窗", button!.Content);
        });
    }

    [Fact]
    public void Panel_TitleKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Panel.Title", "运行参数"));
            var w = new PanelWidget { Title = "参数", TitleKey = "Main.Panel.Title" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("运行参数", FindFirstText(fe));
        });
    }

    [Fact]
    public void RefreshLocalizedTexts_UpdatesScreenJumpAndPopupInPlace()
    {
        RunInSta(() =>
        {
            var translations = new Dictionary<string, string>
            {
                ["Main.Nav.Next"] = "下一页",
                ["Main.Popup.Open"] = "打开弹窗",
            };
            var renderer = new ScreenRenderer(WidgetRegistry.Default,
                key => translations.TryGetValue(key, out var value) ? value : key);

            var canvas = new Canvas();
            canvas.Children.Add(renderer.Render(
                new ScreenJumpWidget { Label = ">>", LabelKey = "Main.Nav.Next" }, designMode: false));
            canvas.Children.Add(renderer.Render(
                new PopupWindowWidget { Label = "弹窗", LabelKey = "Main.Popup.Open" }, designMode: false));

            translations["Main.Nav.Next"] = "Next page";
            translations["Main.Popup.Open"] = "Open popup";
            var pending = renderer.RefreshLocalizedTexts(canvas);

            Assert.Empty(pending);
            var contents = FindAllButtons(canvas).Select(b => b.Content).ToList();
            Assert.Contains("Next page", contents);
            Assert.Contains("Open popup", contents);
        });
    }

    [Fact]
    public void RefreshLocalizedTexts_ReturnsPanelForRebuild()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Panel.Title", "运行参数"));
            var panel = new PanelWidget { Title = "参数", TitleKey = "Main.Panel.Title" };
            var canvas = new Canvas();
            canvas.Children.Add(renderer.Render(panel, designMode: false));

            var pending = renderer.RefreshLocalizedTexts(canvas);

            Assert.Single(pending);
            Assert.Same(panel, pending[0].Widget);
        });
    }

    [Fact]
    public void ScreenJump_MissingKey_FallsBackToLabel()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var w = new ScreenJumpWidget { Label = "下一页", LabelKey = "Missing.Nav" };

            var fe = renderer.Render(w, designMode: false);
            var button = FindFirstButton(fe);

            Assert.NotNull(button);
            Assert.Equal("下一页", button!.Content);
        });
    }

    [Fact]
    public void PopupWindow_MissingKey_FallsBackToLabel()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var w = new PopupWindowWidget { Label = "打开弹窗", LabelKey = "Missing.Popup" };

            var fe = renderer.Render(w, designMode: false);
            var button = FindFirstButton(fe);

            Assert.NotNull(button);
            Assert.Equal("打开弹窗", button!.Content);
        });
    }

    [Fact]
    public void Panel_TitleKeyOnly_ShowsTitleBar()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Panel.Title", "运行参数"));
            var w = new PanelWidget { Title = "", TitleKey = "Main.Panel.Title" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("运行参数", FindFirstText(fe));
        });
    }

    [Fact]
    public void Panel_MissingKey_FallsBackToTitle()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var w = new PanelWidget { Title = "参数", TitleKey = "Missing.Panel" };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("参数", FindFirstText(fe));
        });
    }

    private static System.Windows.Controls.Button? FindFirstButton(System.Windows.DependencyObject root)
    {
        if (root is System.Windows.Controls.Button button) return button;

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindFirstButton(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }

    private static List<System.Windows.Controls.Button> FindAllButtons(System.Windows.DependencyObject root)
    {
        var result = new List<System.Windows.Controls.Button>();
        if (root is System.Windows.Controls.Button button) result.Add(button);

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            result.AddRange(FindAllButtons(System.Windows.Media.VisualTreeHelper.GetChild(root, i)));
        return result;
    }

    private static string FindFirstText(System.Windows.DependencyObject root)
    {
        if (root is TextBlock textBlock) return textBlock.Text;

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindFirstText(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (!string.IsNullOrEmpty(found)) return found;
        }
        return "";
    }

    [Fact]
    public void Numeric_UnitKey_Resolves()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Num.Unit", "毫米"));
            var w = new NumericWidget
            {
                AllowInput = false,
                DefaultValue = 12.5,
                Decimals = 1,
                Unit = "mm",
                UnitKey = "Main.Num.Unit",
            };

            var fe = renderer.Render(w, designMode: true);

            Assert.Equal("12.5 毫米", FindFirstText(fe));
        });
    }

    [Fact]
    public void Gauge_UnitAndCenterTitleKey_Resolve()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(
                ("Main.Gauge.Unit", "兆帕"),
                ("Main.Gauge.Title", "当前压力"));
            var w = new GaugeWidget
            {
                Unit = "MPa",
                UnitKey = "Main.Gauge.Unit",
                CenterTitle = "压力",
                CenterTitleKey = "Main.Gauge.Title",
            };

            var fe = renderer.Render(w, designMode: false);

            Assert.Equal("兆帕", ScreenRenderer.FindTaggedChild<TextBlock>(fe, "GaugeUnit")?.Text);
            Assert.Equal("当前压力", ScreenRenderer.FindTaggedChild<TextBlock>(fe, "GaugeTitle")?.Text);
        });
    }

    [Fact]
    public void BitStateSet_LabelKey_Wins()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer(("Main.Bit.Set", "置位"));
            var w = new BitStateSetWidget { Label = "Set", LabelKey = "Main.Bit.Set" };

            var fe = renderer.Render(w, designMode: false);
            var button = FindFirstButton(fe);

            Assert.NotNull(button);
            Assert.Equal("置位", button!.Content);
        });
    }

    [Fact]
    public void RefreshLocalizedTexts_ReturnsGaugeAndBitStateForRebuild_ButNotNumeric()
    {
        RunInSta(() =>
        {
            var renderer = CreateRenderer();
            var canvas = new Canvas();
            canvas.Children.Add(renderer.Render(new GaugeWidget(), designMode: false));
            canvas.Children.Add(renderer.Render(
                new BitStateSetWidget { Label = "置位" }, designMode: false));
            canvas.Children.Add(renderer.Render(
                new NumericWidget { Unit = "mm" }, designMode: false));

            var pending = renderer.RefreshLocalizedTexts(canvas);

            Assert.Equal(2, pending.Count);
            Assert.Contains(pending, p => p.Widget is GaugeWidget);
            Assert.Contains(pending, p => p.Widget is BitStateSetWidget);
            Assert.DoesNotContain(pending, p => p.Widget is NumericWidget);
        });
    }
}
