using System.Windows;
using System.Windows.Controls;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>画面渲染器——将 Widget 数据模型映射为 WPF FrameworkElement</summary>
public interface IScreenRenderer
{
    FrameworkElement Render(Widget widget, bool designMode = false);
    FrameworkElement Render(Screen screen, bool designMode = false);

    /// <summary>
    /// 分层渲染（底层 → 中层 → 主画面 → 遮罩 → 顶层）。
    /// 没有中层时显式传 <c>null</c>；不提供省略 middle 的重载——多一个重载就多一条
    /// "到底画了几层"的歧义，而这种歧义在离屏出图里表现为"少了一层且没人发现"。
    /// </summary>
    FrameworkElement RenderLayered(Screen? bottom, Screen? middle, Screen main, Screen? top, bool designMode = false);
}
