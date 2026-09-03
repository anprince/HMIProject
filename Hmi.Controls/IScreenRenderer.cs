using System.Windows;
using System.Windows.Controls;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>画面渲染器——将 Widget 数据模型映射为 WPF FrameworkElement</summary>
public interface IScreenRenderer
{
    FrameworkElement Render(Widget widget, bool designMode = false);
    FrameworkElement Render(Screen screen, bool designMode = false);

    /// <summary>分层渲染三层画面（底层 → 中层 → 遮罩 → 上层）</summary>
    FrameworkElement RenderLayered(Screen? bottom, Screen main, Screen? top, bool designMode = false);
}
