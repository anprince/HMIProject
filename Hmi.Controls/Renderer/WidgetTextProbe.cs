using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 读取控件**当前渲染出的**文案与对应词条 Key，供运行端自动化的 <c>list_widgets.text</c> 使用。
/// </summary>
/// <remarks>
/// 刻意读渲染元素而不是模型字符串：操作员看到的是渲染结果（已解析多语言、Key 缺失时回退原文），
/// 这样"切了语种但画面没变"这类问题才能被脚本直接断言出来。
/// 只覆盖有静态文案的控件；数值/时间/报警行等动态文本不返回，避免把 PLC 值误当文案。
/// </remarks>
public static class WidgetTextProbe
{
    /// <summary>取控件的渲染文案与词条 Key；不支持的控件返回 <c>(null, null)</c>。</summary>
    public static (string? Text, string? Key) Read(FrameworkElement actual, Widget widget)
    {
        actual = Unwrap(actual);

        switch (widget)
        {
            case TextLabelWidget label:
                return (FindFirstText(actual), label.TextKey);

            case ScrollLabelWidget scroll:
                return (FindFirstText(actual), scroll.TextKey);

            case ButtonWidget button:
                return ((actual as System.Windows.Controls.Button)?.Content as string, button.TextKey);

            case FunctionKeyWidget functionKey:
                return ((actual as System.Windows.Controls.Button)?.Content as string, functionKey.LabelKey);

            case ScreenJumpWidget jump:
                return ((actual as System.Windows.Controls.Button)?.Content as string, jump.LabelKey);

            case PopupWindowWidget popup:
                return ((actual as System.Windows.Controls.Button)?.Content as string, popup.LabelKey);

            case PanelWidget panel:
                return (FindFirstText(actual), panel.TitleKey);

            case GaugeWidget gauge:
            {
                var unit = ScreenRenderer.FindTaggedChild<TextBlock>(actual, "GaugeUnit");
                if (unit != null) return (unit.Text, gauge.UnitKey);

                var title = ScreenRenderer.FindTaggedChild<TextBlock>(actual, "GaugeTitle");
                return (title?.Text, gauge.CenterTitleKey);
            }

            case BitStateSetWidget bitset:
                return ((actual as System.Windows.Controls.Button)?.Content as string, bitset.LabelKey);

            case ToggleSwitchWidget toggle:
            {
                var text = ScreenRenderer.FindTaggedChild<TextBlock>(actual, "ToggleText")?.Text;

                // 当前开/关态与 ApplyToggleState 同口径：圆钮在第 1 列 = 开
                var thumb = ScreenRenderer.FindTaggedChild<FrameworkElement>(actual, "ToggleThumb");
                var isOn = thumb != null && Grid.GetColumn(thumb) == 1;
                return (text, isOn ? toggle.OnTextKey : toggle.OffTextKey);
            }

            default:
                return (null, null);
        }
    }

    /// <summary>穿透 <see cref="ScreenRenderer"/> 的圆角包裹层（BorderRadius &gt; 0 时产生）。</summary>
    private static FrameworkElement Unwrap(FrameworkElement fe)
        => fe is Border { Child: FrameworkElement inner } && inner.Tag is Widget ? inner : fe;

    /// <summary>第一个 TextBlock 的文案（穿透圆角包裹层与布局容器）。</summary>
    private static string? FindFirstText(DependencyObject? root)
    {
        if (root == null) return null;
        if (root is TextBlock textBlock) return textBlock.Text;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindFirstText(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }

        return null;
    }
}
