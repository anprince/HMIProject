using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 文本探针（自动化 <c>list_widgets.text</c> 的数据来源）：
/// 取的是**渲染后**的文案，因此能直接验证语种切换是否生效。
/// </summary>
public class WidgetTextProbeTests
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

    private static ScreenRenderer CreateRenderer() => new(WidgetRegistry.Default, key => key switch
    {
        "Main.T.Text" => "启动",
        "Main.T.On" => "开",
        "Main.T.Off" => "关",
        "Main.T.Jump" => "去报警",
        "Main.T.Popup" => "工艺参数",
        "Main.T.Panel" => "面板标题",
        "Main.T.Unit" => "℃",
        "Main.T.GaugeTitle" => "当前车速",
        "Main.T.Bit" => "置位",
        _ => key,
    });

    /// <summary>穿透 EnsureBorderRadius 的圆角包裹层（与运行端 EnumerateVisibleWidgetsOnce 同口径）。</summary>
    private static FrameworkElement Unwrap(FrameworkElement fe)
        => fe is Border { Child: FrameworkElement inner } && inner.Tag is Widget ? inner : fe;

    [Fact]
    public void TextLabel_ReturnsResolvedTextAndKey()
    {
        RunInSta(() =>
        {
            var widget = new TextLabelWidget { Text = "", TextKey = "Main.T.Text" };
            var actual = Unwrap(CreateRenderer().Render(widget, designMode: false));

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("启动", text);
            Assert.Equal("Main.T.Text", key);
        });
    }

    [Fact]
    public void TextLabel_WithoutKey_KeyIsNull_AndTextIsLiteral()
    {
        RunInSta(() =>
        {
            var widget = new TextLabelWidget { Text = "现场文案" };
            var actual = Unwrap(CreateRenderer().Render(widget, designMode: false));

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("现场文案", text);
            Assert.Null(key);
        });
    }

    [Fact]
    public void Button_ReturnsContentAndKey()
    {
        RunInSta(() =>
        {
            var widget = new ButtonWidget { Text = "", TextKey = "Main.T.Text" };
            var actual = Unwrap(CreateRenderer().Render(widget, designMode: false));

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("启动", text);
            Assert.Equal("Main.T.Text", key);
        });
    }

    [Fact]
    public void ScrollLabel_ReturnsTextAndKey()
    {
        RunInSta(() =>
        {
            var widget = new ScrollLabelWidget { Text = "", TextKey = "Main.T.Text" };
            var actual = Unwrap(CreateRenderer().Render(widget, designMode: false));

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("启动", text);
            Assert.Equal("Main.T.Text", key);
        });
    }

    [Fact]
    public void ToggleSwitch_UsesKeyOfCurrentState()
    {
        RunInSta(() =>
        {
            var widget = new ToggleSwitchWidget
            {
                OnTextKey = "Main.T.On",
                OffTextKey = "Main.T.Off",
            };

            var text = new TextBlock { Tag = "ToggleText" };
            var thumb = new Border { Tag = "ToggleThumb" };
            var grid = new Grid();
            grid.Children.Add(new Border { Tag = "ToggleTrack" });
            grid.Children.Add(thumb);
            grid.Children.Add(text);

            Grid.SetColumn(thumb, 0);
            ScreenRenderer.ApplyToggleState(grid, widget, isOn: false, key => widget.OffTextKey == key ? "关" : "开");
            var off = WidgetTextProbe.Read(grid, widget);
            Assert.Equal("关", off.Text);
            Assert.Equal("Main.T.Off", off.Key);

            Grid.SetColumn(thumb, 1);
            ScreenRenderer.ApplyToggleState(grid, widget, isOn: true, key => widget.OnTextKey == key ? "开" : "关");
            var on = WidgetTextProbe.Read(grid, widget);
            Assert.Equal("开", on.Text);
            Assert.Equal("Main.T.On", on.Key);
        });
    }

    [Fact]
    public void ScreenJump_ReturnsContentAndKey()
    {
        RunInSta(() =>
        {
            var widget = new ScreenJumpWidget { Label = "", LabelKey = "Main.T.Jump" };
            var actual = CreateRenderer().Render(widget, designMode: false);

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("去报警", text);
            Assert.Equal("Main.T.Jump", key);
        });
    }

    [Fact]
    public void PopupWindow_WithBorderRadius_ReturnsContentAndKey()
    {
        RunInSta(() =>
        {
            // PopupWindowWidget 的 BorderRadius 只用于运行端弹窗框，触发元件本身不包裹；
            // 这里显式套一层同款圆角 Border（Tag 已指向控件），锁定探针穿透包裹层的能力。
            var widget = new PopupWindowWidget { Label = "", LabelKey = "Main.T.Popup", BorderRadius = 8 };
            var button = CreateRenderer().Render(widget, designMode: false);
            var actual = new Border { Child = button, Tag = widget, CornerRadius = new CornerRadius(8) };

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("工艺参数", text);
            Assert.Equal("Main.T.Popup", key);
        });
    }

    [Fact]
    public void Panel_ReturnsTitleAndKey()
    {
        RunInSta(() =>
        {
            var widget = new PanelWidget { Title = "", TitleKey = "Main.T.Panel" };
            var actual = CreateRenderer().Render(widget, designMode: false);

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("面板标题", text);
            Assert.Equal("Main.T.Panel", key);
        });
    }

    [Fact]
    public void Gauge_PrefersUnitThenTitle()
    {
        RunInSta(() =>
        {
            var withUnit = new GaugeWidget { Unit = "", UnitKey = "Main.T.Unit", CenterTitleKey = "Main.T.GaugeTitle" };
            var unit = WidgetTextProbe.Read(CreateRenderer().Render(withUnit, designMode: false), withUnit);
            Assert.Equal("℃", unit.Text);
            Assert.Equal("Main.T.Unit", unit.Key);

            // 无单位时回退到中央标题
            var withTitle = new GaugeWidget { UnitKey = null, CenterTitleKey = "Main.T.GaugeTitle" };
            var title = WidgetTextProbe.Read(CreateRenderer().Render(withTitle, designMode: false), withTitle);
            Assert.Equal("当前车速", title.Text);
            Assert.Equal("Main.T.GaugeTitle", title.Key);
        });
    }

    [Fact]
    public void BitStateSet_ReturnsContentAndKey()
    {
        RunInSta(() =>
        {
            var widget = new BitStateSetWidget { Label = "", LabelKey = "Main.T.Bit" };
            var actual = CreateRenderer().Render(widget, designMode: false);

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Equal("置位", text);
            Assert.Equal("Main.T.Bit", key);
        });
    }

    [Fact]
    public void NonTextWidget_ReturnsNulls()
    {
        RunInSta(() =>
        {
            var widget = new LampWidget();
            var actual = Unwrap(CreateRenderer().Render(widget, designMode: false));

            var (text, key) = WidgetTextProbe.Read(actual, widget);

            Assert.Null(text);
            Assert.Null(key);
        });
    }
}
