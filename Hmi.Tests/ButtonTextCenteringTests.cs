using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 按钮文字居中回归测试。
/// <para>
/// 按钮为让 PressColor/HoverColor/DisabledColor 生效必须换自定义 ControlTemplate，
/// 而模板里的 ContentPresenter 若不显式对齐，内容会按 Control 默认语义
/// （HorizontalContentAlignment/VerticalContentAlignment = Left/Top）缩到左上角。
/// 真机现象即「所有按钮文字都在左上角」，故把「文字水平垂直居中」钉成回归契约：
/// 设计态与运行态共用同一模板，居中即所见即所得。
/// </para>
/// WPF 元素必须在 STA 线程创建，故用例统一经由 RunInSta 执行。
/// </summary>
public class ButtonTextCenteringTests
{
    /// <summary>在专用 STA 线程上执行用例（WPF FrameworkElement 要求 STA），异常回传到测试线程。</summary>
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

    [Fact]
    public void Render_Button_ContentAlignmentIsCenter() => RunInSta(() =>
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault());
        var btn = new ButtonWidget { Text = "启动", Width = 132, Height = 36 };

        var fe = renderer.Render(btn);

        var button = Assert.IsType<Button>(fe);
        Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
        Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
    });

    [Fact]
    public void Render_Button_TemplateContentPresenter_IsCentered() => RunInSta(() =>
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault());
        var btn = new ButtonWidget { Text = "启动", Width = 132, Height = 36 };

        var button = Assert.IsType<Button>(renderer.Render(btn));
        button.Measure(new Size(btn.Width, btn.Height));
        button.Arrange(new Rect(0, 0, btn.Width, btn.Height));
        button.ApplyTemplate();

        var presenter = FindDescendant<ContentPresenter>(button);
        Assert.NotNull(presenter);
        // 真正决定文字落点的是模板内的 ContentPresenter 自身对齐（其内容对齐默认仍是 Left/Top）
        Assert.Equal(HorizontalAlignment.Center, presenter!.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, presenter.VerticalAlignment);
    });

    /// <summary>在视觉树里按类型深度优先找第一个后代（模板展开后才有 ContentPresenter）。</summary>
    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) return hit;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }
}
