using System.Threading;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 文本测量器回归——自动化工具「按文本自动撑开控件尺寸」的依据。
/// </summary>
/// <remarks>
/// WPF 元素必须在 STA 线程创建，故用例统一经 <see cref="RunInSta"/> 执行（与
/// <c>ImageIconRenderTests</c> 同一套做法）。
/// </remarks>
public class WidgetTextSizerTests
{
    /// <summary>在专用 STA 线程上执行用例，异常回传到测试线程。</summary>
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
    public void MeasureRequired_SkipsWidgetsWithoutMeasurableText()
    {
        RunInSta(() =>
        {
            // 矩形没有文本，不该被"撑开"
            Assert.Null(WidgetTextSizer.MeasureRequired(new RectangleWidget()));
        });
    }

    [Fact]
    public void MeasureRequired_EmptyText_ReturnsNull()
    {
        RunInSta(() =>
        {
            Assert.Null(WidgetTextSizer.MeasureRequired(new TextLabelWidget { Text = "" }));
        });
    }

    [Fact]
    public void MeasureRequired_GrowsWithTextAndFontSize()
    {
        RunInSta(() =>
        {
            var shortText = WidgetTextSizer.MeasureRequired(new TextLabelWidget { Text = "启动", FontSize = 14 });
            var longText = WidgetTextSizer.MeasureRequired(new TextLabelWidget { Text = "启动按钮（很长的一段文本）", FontSize = 14 });
            var bigFont = WidgetTextSizer.MeasureRequired(new TextLabelWidget { Text = "启动", FontSize = 28 });

            Assert.NotNull(shortText);
            Assert.NotNull(longText);
            Assert.NotNull(bigFont);

            Assert.True(longText!.Value.Width > shortText!.Value.Width, "文本更长时应量出更大宽度");
            Assert.True(bigFont!.Value.Width > shortText.Value.Width, "字号更大时应量出更大宽度");
            Assert.True(shortText.Value.Height > 0, "应量出正的文本高度");
        });
    }
}
