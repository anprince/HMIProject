using Hmi.Controls;
using Hmi.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hmi.Tests;

/// <summary>
/// 画面跳转按钮的「当前页高亮」与分层画面的「设计模式锁定层降透明」。
/// <para>
/// 真机背景：被各画面引用为底层的底部导航条要标出"你在这里"，且设计预览里的锁定层要比当前编辑画面暗，
/// 这两条都必须在设计器与运行端表现一致，所以实现放在 <see cref="ScreenRenderer"/> 由两端共用。
/// </para>
/// </summary>
public class ScreenJumpHighlightTests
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

    private static ScreenJumpWidget Jump(string target) => new()
    {
        Label = "导航",
        TargetScreenId = target,
        Width = 200,
        Height = 40,
        BackgroundColor = new ColorArgb(255, 0x26, 0x26, 0x26),
        FontColor = new ColorArgb(255, 0x9E, 0x9E, 0x9E),
        HighlightWhenActive = true,
        ActiveColor = new ColorArgb(255, 0x21, 0x96, 0xF3),
        InactiveColor = new ColorArgb(255, 0x26, 0x26, 0x26),
        ActiveFontColor = new ColorArgb(255, 0xFF, 0xFF, 0xFF),
    };

    private static Button Render(Widget w)
        => (Button)new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s).Render(w, designMode: false);

    private static Color BackgroundOf(Button b) => ((SolidColorBrush)b.Background).Color;

    [Fact]
    public void ApplyJumpHighlight_ActiveScreen_UsesActiveColors() => RunInSta(() =>
    {
        var jump = Jump("s1");
        var button = Render(jump);

        ScreenRenderer.ApplyJumpHighlight(button, jump, "s1");

        Assert.Equal(Color.FromRgb(0x21, 0x96, 0xF3), BackgroundOf(button));
        Assert.Equal(Colors.White, ((SolidColorBrush)button.Foreground).Color);
    });

    [Fact]
    public void ApplyJumpHighlight_OtherScreen_UsesInactiveColors() => RunInSta(() =>
    {
        var jump = Jump("s1");
        var button = Render(jump);

        ScreenRenderer.ApplyJumpHighlight(button, jump, "other");

        Assert.Equal(Color.FromRgb(0x26, 0x26, 0x26), BackgroundOf(button));
        Assert.Equal(Color.FromRgb(0x9E, 0x9E, 0x9E), ((SolidColorBrush)button.Foreground).Color);
    });

    /// <summary>默认图片（HighlightWhenActive=false）必须完全不变色——否则老画面外观回归。</summary>
    [Fact]
    public void ApplyJumpHighlight_Disabled_LeavesBaseColors() => RunInSta(() =>
    {
        var jump = Jump("s1");
        jump.HighlightWhenActive = false;
        var button = Render(jump);

        ScreenRenderer.ApplyJumpHighlight(button, jump, "s1");

        Assert.Equal(Color.FromRgb(0x26, 0x26, 0x26), BackgroundOf(button));
    });

    /// <summary>目标画面为空时不算"当前页"（未配置跳转的按钮不该高亮）。</summary>
    [Fact]
    public void ApplyJumpHighlight_EmptyTarget_NeverActive() => RunInSta(() =>
    {
        var jump = Jump("");
        var button = Render(jump);

        ScreenRenderer.ApplyJumpHighlight(button, jump, "");

        Assert.Equal(Color.FromRgb(0x26, 0x26, 0x26), BackgroundOf(button));
    });

    /// <summary>
    /// 遍历层树刷新高亮：运行端（切画面后）、设计画布、离线出图三处都靠它，
    /// 缺这一步的表现是"导航条三个入口长得一模一样"（出图路径曾漏掉，肉眼核对会误判高亮没实现）。
    /// </summary>
    [Fact]
    public void RefreshJumpHighlights_WalksLayeredTree() => RunInSta(() =>
    {
        var bottom = new Screen { Id = "nav", Name = "底部导航" };
        bottom.Widgets.Add(Jump("main"));                  // 目标是主画面
        var main = new Screen { Id = "main", Name = "主画面" };

        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var layered = renderer.RenderLayered(bottom, null, main, null, designMode: false);

        ScreenRenderer.RefreshJumpHighlights(layered, "main");

        var button = FindButton(layered);
        Assert.NotNull(button);
        Assert.Equal(Color.FromRgb(0x21, 0x96, 0xF3), ((SolidColorBrush)button!.Background).Color);
    });

    private static Button? FindButton(DependencyObject root)
    {
        if (root is Button b) return b;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindButton(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }

    // ─── 设计模式锁定层降透明 ───

    [Fact]
    public void RenderLayered_DimsLockedLayers_InDesignModeOnly() => RunInSta(() =>
    {
        var bottom = new Screen { Id = "nav", Name = "底部导航" };
        var main = new Screen { Id = "main", Name = "主画面" };
        main.Widgets.Add(new RectangleWidget { Width = 10, Height = 10 });
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);

        var design = (Grid)renderer.RenderLayered(bottom, null, main, null, designMode: true);
        Assert.Equal(ScreenRenderer.DesignDimmedOpacity, design.Children[0].Opacity);  // 底层
        Assert.Equal(1.0, design.Children[1].Opacity);                                  // 主控件不降

        var runtime = (Grid)renderer.RenderLayered(bottom, null, main, null, designMode: false);
        Assert.Equal(1.0, runtime.Children[0].Opacity);                                 // 运行端不降透明
    });
}
