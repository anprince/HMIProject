using Hmi.Controls;   // GroupContainerWidget 定义在 Hmi.Controls（控件具体类型层）
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>按 Id 在画面里递归查找控件（含 GroupContainer 的子控件）。</summary>
public static class WidgetFinder
{
    public static Widget? FindById(Screen screen, string widgetId) => FindByIdDeep(screen.Widgets, widgetId);

    public static Widget? FindByIdDeep(IEnumerable<Widget> widgets, string widgetId)
    {
        foreach (var w in widgets)
        {
            if (string.Equals(w.Id, widgetId, StringComparison.OrdinalIgnoreCase)) return w;

            if (w is GroupContainerWidget group)
            {
                var hit = FindByIdDeep(group.Children, widgetId);
                if (hit != null) return hit;
            }
        }
        return null;
    }
}
