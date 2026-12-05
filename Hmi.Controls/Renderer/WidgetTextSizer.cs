using System.Windows;
using System.Windows.Controls;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 按控件的显示文本量算所需尺寸——供「文字比控件宽时自动撑开」使用。
/// </summary>
/// <remarks>
/// <para>
/// 测量口径刻意与 <see cref="ScreenRenderer"/> 的绘制保持一致：标签渲染成
/// <c>new TextBlock { Text, FontSize }</c>，这里就用同样的 TextBlock 去 Measure，
/// 因此「量出来的宽度」不会与「画出来的宽度」出现系统性偏差。
/// 渲染端目前并不使用控件的 FontFamily/FontWeight/FontStyle（只有 FontSize 生效），
/// 所以这里也不加——否则会量得偏大。
/// </para>
/// <para>
/// 宿主 Application 级的隐式 <see cref="TextBlock"/> 样式（全局主题字体）两端都会生效：
/// 渲染端经资源查找自动拿到，探针端由 <see cref="ApplyAmbientTextStyle"/> 显式补上（分离元素
/// 查不到隐式样式）。漏掉这一步时 Studio 里「量出来的宽度」比「画出来的」窄约 9~12%，
/// autoFit 撑开后的标题仍会截字。
/// </para>
/// <para>
/// 已知限制：渲染端绘制前会对文本做翻译（<c>ScreenRenderer.T</c>，依赖每屏注入的翻译委托），
/// 这里量的是原始 <see cref="IHasMeasurableText.Text"/>。启用了翻译的工程里若译文明显更长，
/// 仍可能量不准——需要精确尺寸时由调用方在设置文本后显式给 Width。
/// </para>
/// <para>
/// 必须在 UI 线程调用：创建 <see cref="FrameworkElement"/> 需要 STA 线程与 Dispatcher。
/// </para>
/// </remarks>
public static class WidgetTextSizer
{
    /// <summary>
    /// 量算控件按当前文本所需的最小尺寸。
    /// </summary>
    /// <returns>
    /// 所需尺寸；控件未实现 <see cref="IHasMeasurableText"/>、或文本为空、或测量结果非正时返回 <c>null</c>。
    /// </returns>
    public static Size? MeasureRequired(Widget? widget)
    {
        if (widget is not IHasMeasurableText measurable) return null;
        if (string.IsNullOrEmpty(measurable.Text)) return null;

        var probe = new TextBlock
        {
            // 与渲染端一致：不换行，所以「宽度不够」就等于「文字被裁」
            TextWrapping = TextWrapping.NoWrap,
        };

        // 渲染端的 TextBlock 在视觉树里，会查到 Application 级的隐式 TextBlock 样式
        // （Studio/Runtime 的 App.xaml 都定义了全局主题字体 Consolas+雅黑）；而这里的探针是
        // 分离元素，查不到它——曾导致「量出来的宽度」比「画出来的宽度」窄约 9~12%
        // （Consolas 的空格/斜杠比雅黑宽，fs20 的标题 autoFit 后仍被截字）。这里显式取同一样式。
        ApplyAmbientTextStyle(probe);

        probe.Text = measurable.Text;
        probe.FontSize = measurable.FontSize > 0 ? measurable.FontSize : 12;

        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var size = probe.DesiredSize;
        return size.Width > 0 && size.Height > 0 ? size : null;
    }

    /// <summary>
    /// 取宿主应用定义的隐式 <see cref="TextBlock"/> 样式并应用到探针（渲染端会自动吃到它，探针不会）。
    /// 无 Application（离线渲染、单元测试）或没有该隐式样式时不动探针。
    /// </summary>
    internal static void ApplyAmbientTextStyle(TextBlock probe)
    {
        var app = Application.Current;
        if (app == null) return;

        // 隐式样式以 TargetType 为键存进 Application.Resources，TargetType 必然匹配 TextBlock
        if (app.TryFindResource(typeof(TextBlock)) is Style style)
            probe.Style = style;
    }
}
