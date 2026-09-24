using Hmi.Automation.Dto;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// 画面布局静态分析（纯计算，不渲染）：越界、零尺寸、负坐标、同层重叠。
/// </summary>
/// <remarks>
/// 只覆盖画面顶层控件；GroupContainer 的子控件不参与——它们的坐标相对容器，
/// 需递归做变换矩阵才能得出屏幕坐标，且设计上容器的子控件允许超出容器边界。
/// </remarks>
public static class LayoutAnalyzer
{
    public static IReadOnlyList<LayoutIssueDto> Analyze(Screen screen)
    {
        var issues = new List<LayoutIssueDto>();
        var widgets = screen.Widgets;

        foreach (var w in widgets)
        {
            if (w.Width <= 0 || w.Height <= 0)
                issues.Add(new LayoutIssueDto("zero-size", "error", w.Id, w.Name,
                    $"控件尺寸为零或负: {w.Width}x{w.Height}", null));

            if (w.X < 0 || w.Y < 0)
                issues.Add(new LayoutIssueDto("negative-position", "error", w.Id, w.Name,
                    $"控件左上角超出画面边界: ({w.X}, {w.Y})", null));

            if (w.X + w.Width > screen.Width || w.Y + w.Height > screen.Height)
                issues.Add(new LayoutIssueDto("out-of-bounds", "warning", w.Id, w.Name,
                    $"控件超出画面 {screen.Width}x{screen.Height}：右下角 = ({w.X + w.Width}, {w.Y + w.Height})", null));
        }

        // 重叠只报同层（ZIndex 相同）的——背景板压住内容属正常设计，跨层重叠是刻意为之
        for (var i = 0; i < widgets.Count; i++)
        {
            for (var j = i + 1; j < widgets.Count; j++)
            {
                var a = widgets[i];
                var b = widgets[j];
                if (a.ZIndex != b.ZIndex) continue;
                if (!Intersects(a, b)) continue;

                issues.Add(new LayoutIssueDto("overlap", "info", a.Id, a.Name,
                    $"与控件 '{b.Name}'（{b.Id}）在同一层级重叠", b.Id));
            }
        }

        return issues;
    }

    /// <summary>矩形相交判定：边缘相触不算重叠（用严格小于）。</summary>
    private static bool Intersects(Widget a, Widget b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width &&
        a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}
