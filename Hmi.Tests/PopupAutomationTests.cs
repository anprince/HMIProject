using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 自动化（MCP / 脚本）打开弹窗时的默认形态：居中、遮罩、可关闭、尺寸缺省用画面尺寸。
/// 参数夹取必须在这里断言——运行端拿到的是构造好的元件数据，夹取错了只能靠肉眼看窗口。
/// </summary>
public class PopupAutomationTests
{
    private static Screen Screen() => new()
    {
        Id = "scr-popup-alarm",
        Name = "报警详情",
        Width = 400,
        Height = 260,
    };

    [Fact]
    public void CreateWidget_UsesCenteredModalDefaults()
    {
        var widget = PopupAutomation.CreateWidget(Screen());

        Assert.Equal("scr-popup-alarm", widget.TargetScreenId);
        Assert.Equal(PopupTriggerMode.Click, widget.TriggerMode);
        Assert.Equal(PopupPositionMode.Center, widget.PositionMode);
        Assert.Equal(0, widget.PopupWidth);      // 0 = 用目标画面尺寸
        Assert.Equal(0, widget.PopupHeight);
        Assert.True(widget.DimBackground);
        Assert.True(widget.CloseOnOutsideClick);
        Assert.True(widget.ShowTitleBar);
        Assert.True(widget.ShowCloseButton);
        Assert.True(widget.AllowDrag);
        Assert.True(widget.ShowShadow);
        Assert.Equal(0, widget.AutoCloseSeconds);
        Assert.Equal(PopupAutomation.DefaultZOrder, widget.ZOrder);
        Assert.Equal("", widget.Title);          // 空 → 运行端回落到画面名
    }

    [Fact]
    public void CreateWidget_NonModal_DisablesDimAndOutsideClick()
    {
        var widget = PopupAutomation.CreateWidget(Screen(), modal: false);

        Assert.False(widget.DimBackground);
        Assert.False(widget.CloseOnOutsideClick);
        // 遮罩色保留元件默认值（不遮罩时不会被画出来），这里只断言"不会因为非模态而丢掉配置"
        Assert.True(widget.OverlayColor.HasValue);
    }

    [Fact]
    public void CreateWidget_ClampsNegativeSizesToZero()
    {
        var widget = PopupAutomation.CreateWidget(Screen(), width: -100, height: -1);

        Assert.Equal(0, widget.PopupWidth);
        Assert.Equal(0, widget.PopupHeight);
    }

    [Fact]
    public void CreateWidget_ClampsAutoCloseSeconds()
    {
        Assert.Equal(PopupAutomation.MaxAutoCloseSeconds,
            PopupAutomation.CreateWidget(Screen(), autoCloseSeconds: int.MaxValue).AutoCloseSeconds);
        Assert.Equal(0, PopupAutomation.CreateWidget(Screen(), autoCloseSeconds: -5).AutoCloseSeconds);
        Assert.Equal(3, PopupAutomation.CreateWidget(Screen(), autoCloseSeconds: 3).AutoCloseSeconds);
    }

    [Fact]
    public void CreateWidget_TrimsTitleAndKeepsExplicitSize()
    {
        var widget = PopupAutomation.CreateWidget(Screen(), width: 300, height: 200, title: "  生产提示  ");

        Assert.Equal("生产提示", widget.Title);
        Assert.Equal(300, widget.PopupWidth);
        Assert.Equal(200, widget.PopupHeight);
    }

    [Fact]
    public void CreateWidget_DoesNotMutateScreen()
    {
        var screen = Screen();
        PopupAutomation.CreateWidget(screen, width: 300);

        Assert.Equal(400, screen.Width);
        Assert.Equal(260, screen.Height);
        Assert.Empty(screen.Widgets);   // 自动化弹窗不是工程元件，不写回画面
    }
}
