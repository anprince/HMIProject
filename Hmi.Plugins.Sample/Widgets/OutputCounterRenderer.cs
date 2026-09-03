using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Plugins.Sample.Widgets;

/// <summary>
/// 产出计数卡片的渲染工厂与运行时刷新委托。
/// <para>
/// 这里演示第三方插件控件的完整闭环：
/// <list type="number">
/// <item><see cref="Render"/> —— 设计态与运行态共用的渲染逻辑（WPF 绘制只出现在这里，控件类保持纯数据）。</item>
/// <item><see cref="Update"/> —— 运行时刷新委托，由 Runtime 的 <c>UpdateWidgetValue</c> 在类型 switch 未命中时回调。</item>
/// </list>
/// 两个委托都在 <see cref="SampleWidgetModule"/> 中随控件一起注册，宿主无需任何改动。
/// </para>
/// </summary>
public static class OutputCounterRenderer
{
    /// <summary>数值文本元素的 Tag（运行时靠它在视觉树里定位要刷新的元素）</summary>
    public const string ValueTag = "CounterValue";

    /// <summary>标题文本元素的 Tag</summary>
    public const string TitleTag = "CounterTitle";

    /// <summary>达成率文本元素的 Tag</summary>
    public const string ProgressTag = "CounterProgress";

    // ══════════════════════════════════════════════════════════════
    // 渲染
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 渲染工厂：签名与 <c>WidgetSchema.RenderFactory</c> 一致（渲染器实例, 控件数据, 是否设计态）。
    /// 首参可复用渲染器的本地化 <c>T()</c> 与设计态助手 <c>SafeDesign</c>，本控件暂不需要。
    /// </summary>
    public static FrameworkElement Render(ScreenRenderer renderer, Widget widget, bool designMode)
    {
        var w = (OutputCounterWidget)widget;

        var title = new TextBlock
        {
            Tag = TitleTag,
            Text = w.Title,
            FontSize = w.TitleFontSize,
            Foreground = new SolidColorBrush(ToColor(w.TitleColor)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var value = new TextBlock
        {
            Tag = ValueTag,
            Text = FormatValue(w, w.Value),
            FontSize = w.ValueFontSize,
            FontWeight = ToWpfFontWeight(w.FontWeight),
            FontStyle = ToWpfFontStyle(w.FontStyle),
            Foreground = new SolidColorBrush(ToColor(w.ValueColor)),
            HorizontalAlignment = ToWpfHorizontalAlignment(w.TextAlignment),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrEmpty(w.FontFamily))
            value.FontFamily = new FontFamily(w.FontFamily);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        grid.Children.Add(title);
        Grid.SetRow(value, 1);
        grid.Children.Add(value);

        if (w.ShowProgress && w.Target > 0)
        {
            var progress = new TextBlock
            {
                Tag = ProgressTag,
                Text = FormatProgress(w, w.Value),
                FontSize = Math.Max(w.TitleFontSize - 1, 8),
                Foreground = new SolidColorBrush(ToColor(w.TitleColor)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(progress, 2);
            grid.Children.Add(progress);
        }

        var border = new Border
        {
            Child = grid,
            // 背景/圆角由 ScreenRenderer.ApplyCommon + EnsureBorderRadius 统一应用（IHasBorder），
            // 但 Border 元素的边框色/宽度不在其处理范围内，故在此显式设置。
            BorderBrush = w.BorderBrush.HasValue && w.BorderThickness > 0
                ? new SolidColorBrush(ToColor(w.BorderBrush.Value))
                : null,
            BorderThickness = new Thickness(w.BorderBrush.HasValue ? w.BorderThickness : 0)
        };

        return ScreenRenderer.SafeDesign(border, designMode);
    }

    // ══════════════════════════════════════════════════════════════
    // 运行时刷新
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 运行时刷新委托：签名与 <c>WidgetSchema.ValueUpdater</c> 一致。
    /// Runtime 的 <c>UpdateWidgetValue</c> 在内置控件的 switch 未命中时回调本方法，
    /// 传入已解析好的 bindingKey 与本轮值快照。
    /// </summary>
    public static void Update(FrameworkElement fe, Widget widget, string? bindingKey,
        IReadOnlyDictionary<string, TagValue> values)
    {
        if (widget is not OutputCounterWidget w) return;
        if (string.IsNullOrEmpty(bindingKey)) return;
        if (!values.TryGetValue(bindingKey, out var tv)) return;

        SetValue(fe, w, RawValue.ToDouble(tv.Raw));
    }

    /// <summary>
    /// 把数值写到已渲染的元素上（与 <see cref="Update"/> 分离，便于脱离 Runtime 直接单测）。
    /// 用 <see cref="ScreenRenderer.FindTaggedChild{T}"/> 按 Tag 定位，可穿透任意容器层级。
    /// </summary>
    public static void SetValue(FrameworkElement fe, OutputCounterWidget w, double val)
    {
        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, ValueTag) is { } valueText)
        {
            valueText.Text = FormatValue(w, val);
            valueText.Foreground = new SolidColorBrush(
                ToColor(w.Target > 0 && val >= w.Target ? w.ReachedColor : w.ValueColor));
        }

        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, ProgressTag) is { } progressText)
            progressText.Text = FormatProgress(w, val);
    }

    // ══════════════════════════════════════════════════════════════
    // 文本格式化
    // ══════════════════════════════════════════════════════════════

    /// <summary>数值文本：按 Decimals 定小数位 + 单位后缀</summary>
    public static string FormatValue(OutputCounterWidget w, double val)
    {
        var text = val.ToString($"F{Math.Clamp(w.Decimals, 0, 4)}", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(w.Unit) ? text : $"{text} {w.Unit}";
    }

    /// <summary>达成率文本：如「达成率 65%」</summary>
    public static string FormatProgress(OutputCounterWidget w, double val)
    {
        if (w.Target <= 0) return "";
        var percent = val / w.Target * 100.0;
        return $"达成率 {percent.ToString("F0", CultureInfo.InvariantCulture)}%";
    }

    // ══════════════════════════════════════════════════════════════
    // 类型转换（Hmi.Core 的枚举/结构体 → WPF 类型）
    // ══════════════════════════════════════════════════════════════

    private static Color ToColor(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static FontWeight ToWpfFontWeight(WidgetFontWeight weight) => weight switch
    {
        WidgetFontWeight.Light => FontWeights.Light,
        WidgetFontWeight.Medium => FontWeights.Medium,
        WidgetFontWeight.SemiBold => FontWeights.SemiBold,
        WidgetFontWeight.Bold => FontWeights.Bold,
        WidgetFontWeight.ExtraBold => FontWeights.ExtraBold,
        _ => FontWeights.Normal
    };

    private static FontStyle ToWpfFontStyle(WidgetFontStyle style) => style switch
    {
        WidgetFontStyle.Italic => FontStyles.Italic,
        WidgetFontStyle.Oblique => FontStyles.Oblique,
        _ => FontStyles.Normal
    };

    private static HorizontalAlignment ToWpfHorizontalAlignment(WidgetTextAlignment a) => a switch
    {
        WidgetTextAlignment.Left => HorizontalAlignment.Left,
        WidgetTextAlignment.Right => HorizontalAlignment.Right,
        WidgetTextAlignment.Justify => HorizontalAlignment.Stretch,
        _ => HorizontalAlignment.Center
    };
}
