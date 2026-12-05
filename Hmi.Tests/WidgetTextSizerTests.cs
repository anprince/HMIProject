using System.Drawing;
using System.Threading;
using Hmi.Automation;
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

    [Fact]
    public void MeasureRequired_CjkTitle_MatchesRenderedInkWidth()
    {
        // 真机验收发现：autoFit 量出的宽度画到图上会截字（"…/ 多柱柱状图"被裁成"…/ 多柱柱"），
        // 测量值比渲染墨迹窄约 15%~20%。此用例用离线出图量真实墨迹，钉住测量口径，
        // 防止再回退到"量出来不够宽"的状态。
        RunInSta(() =>
        {
            const string title = "趋势与图表 — 实时曲线 / 示波器 / 仪表盘 / 液位 / 环形进度 / 多柱柱状图";
            var label = new TextLabelWidget
            {
                Name = "标题", Text = title, FontSize = 20, FontColor = new ColorArgb(255, 45, 130, 210),
            };
            var measured = WidgetTextSizer.MeasureRequired(label);
            Assert.NotNull(measured);

            var screen = new Screen { Name = "S", Width = 1400, Height = 80, BackgroundColor = ColorArgb.Black };
            label.X = 24; label.Y = 10; label.Width = 1300; label.Height = 40;
            screen.Widgets.Add(label);

            var outPath = Path.Combine(Path.GetTempPath(), $"hmi_sizer_{Guid.NewGuid():N}.png");
            try
            {
                ScreenImageRenderer.RenderToPng(screen, outPath);
                var inkRight = GetTextInkRightEdge(outPath, textBlue: (45, 130, 210));
                // 墨迹右缘相对文本起点的宽度（标签画在 x=24，文本框内左对齐）
                var inkWidth = inkRight - 24;

                Assert.True(inkWidth > 0, "渲染图上没有找到标题墨迹");
                Assert.True(
                    measured!.Value.Width >= inkWidth,
                    $"测量宽度 {measured.Value.Width:F0} 小于渲染墨迹宽度 {inkWidth}px —— autoFit 会截字");
            }
            finally { if (File.Exists(outPath)) File.Delete(outPath); }
        });
    }

    /// <summary>扫 PNG：找到最右侧「接近文本蓝」的像素 X（黑底 + 蓝字，逐通道容差 60）。</summary>
    private static int GetTextInkRightEdge(string pngPath, (int R, int G, int B) textBlue)
    {
        using var fs = File.OpenRead(pngPath);
        using var bitmap = new Bitmap(Image.FromStream(fs));
        var right = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var p = bitmap.GetPixel(x, y);
            if (Math.Abs(p.R - textBlue.R) <= 60 && Math.Abs(p.G - textBlue.G) <= 60 && Math.Abs(p.B - textBlue.B) <= 60)
                right = Math.Max(right, x);
        }
        return right;
    }
}
