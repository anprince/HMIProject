using Hmi.Controls;
using Hmi.Core;
using System.Windows;
using System.Windows.Controls;

namespace Hmi.Tests;

/// <summary>
/// 分层合成的 z 序契约：主背景 → Bottom → Middle → 主控件 → 遮罩 → Top。
/// 这里直接检查 RenderLayered 的子元素顺序，防止把 Middle 错当成第二张底层、或把底色压到共享层之上。
/// </summary>
public class ScreenRendererLayerTests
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

    private static Screen NewLayer(string id, string name, params Widget[] widgets)
    {
        var screen = new Screen
        {
            Id = id,
            Name = name,
            BackgroundColor = new ColorArgb(255, 10, 20, 30),
        };
        screen.Widgets.AddRange(widgets);
        return screen;
    }

    [Fact]
    public void RenderLayered_MainBackgroundSitsUnderBottomAndMiddle() => RunInSta(() =>
    {
        var bottom = NewLayer("bottom", "底层");
        var middle = NewLayer("middle", "中层");
        var main = NewLayer("main", "主画面", new TextLabelWidget { Text = "main", Width = 20, Height = 20 });
        var top = NewLayer("top", "顶层");

        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var grid = (Grid)renderer.RenderLayered(bottom, middle, main, top, designMode: true);

        Assert.Equal(5, grid.Children.Count);
        Assert.IsType<System.Windows.Shapes.Rectangle>(grid.Children[0]);                              // 主底色：最下
        Assert.Equal(1.0, ((FrameworkElement)grid.Children[0]).Opacity);
        Assert.Equal(ScreenRenderer.DesignDimmedOpacity, ((FrameworkElement)grid.Children[1]).Opacity); // 底层：压在底色之上
        Assert.Equal(ScreenRenderer.DesignDimmedOpacity, ((FrameworkElement)grid.Children[2]).Opacity); // 中层
        Assert.IsType<Canvas>(grid.Children[3]);                                                       // 主控件
        Assert.Equal(1.0, ((FrameworkElement)grid.Children[3]).Opacity);
        Assert.Equal(ScreenRenderer.DesignDimmedOpacity, ((FrameworkElement)grid.Children[4]).Opacity); // 顶层
    });

    [Fact]
    public void RenderLayered_TopOverlayIsBelowTopLayer() => RunInSta(() =>
    {
        var bottom = NewLayer("bottom", "底层");
        var middle = NewLayer("middle", "中层");
        var main = NewLayer("main", "主画面");
        var top = NewLayer("top", "顶层");
        top.ShowOverlay = true;
        top.OverlayColor = new ColorArgb(128, 0, 0, 0);

        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var grid = (Grid)renderer.RenderLayered(bottom, middle, main, top, designMode: true);

        Assert.Equal(6, grid.Children.Count);
        Assert.IsType<System.Windows.Shapes.Rectangle>(grid.Children[4]);                              // 遮罩
        Assert.Equal(ScreenRenderer.DesignDimmedOpacity, ((FrameworkElement)grid.Children[5]).Opacity); // Top 在遮罩之上
    });
}
