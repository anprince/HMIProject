using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Hmi.Controls;

/// <summary>
/// 弹窗标题栏拖动（运行端 <c>BuildPopupTitleBar</c> 用）。
/// </summary>
/// <remarks>
/// <para>
/// 拖动改外框 <see cref="FrameworkElement.Margin"/>（外框在宿主 Grid 里以 Left/Top 对齐定位）。
/// </para>
/// <para>
/// 关键点：标题栏上的 ✕ 是 <see cref="ButtonBase"/>，而拖动监听的是 **Preview**（隧道）事件——
/// 祖先先于按钮收到按下。若这里无条件 <c>CaptureMouse() + Handled = true</c>，按钮就永远收不到
/// MouseDown/Up，<c>Click</c> 不触发，表现为「点 ✕ 关不掉弹窗」。
/// 因此源在按钮里时必须原样放行（同自定义数字键盘标题栏的处理）。
/// </para>
/// </remarks>
public static class PopupTitleBarDrag
{
    /// <summary>给标题栏挂上拖动处理。<paramref name="coordinateSpace"/> 是 Margin 所相对的宿主。</summary>
    public static void Attach(FrameworkElement bar, FrameworkElement frame, FrameworkElement coordinateSpace)
    {
        ArgumentNullException.ThrowIfNull(bar);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(coordinateSpace);

        var dragging = false;
        var origin = new Point();
        var marginOrigin = new Thickness();

        bar.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // 关闭按钮自己的点击：不抢捕获、不标记已处理，让 Button 正常吃到按下
            if (IsFromButton((e.OriginalSource ?? e.Source) as DependencyObject)) return;

            dragging = true;
            origin = e.GetPosition(coordinateSpace);
            marginOrigin = frame.Margin;
            bar.CaptureMouse();
            e.Handled = true;
        };

        bar.PreviewMouseMove += (_, e) =>
        {
            if (!dragging) return;
            var current = e.GetPosition(coordinateSpace);
            frame.Margin = new Thickness(
                marginOrigin.Left + (current.X - origin.X),
                marginOrigin.Top + (current.Y - origin.Y),
                0, 0);
        };

        bar.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            bar.ReleaseMouseCapture();
            e.Handled = true;
        };
    }

    /// <summary>事件源是否落在按钮里（含按钮内部的文字/图标），这类元素要自己吃点击，不能当拖动起点。</summary>
    public static bool IsFromButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ButtonBase) return true;

            // 图标/文字可能还没进视觉树（模板未展开），此时退回逻辑树继续向上找按钮
            var parent = source is Visual or Visual3D ? VisualTreeHelper.GetParent(source) : null;
            source = parent ?? LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}
