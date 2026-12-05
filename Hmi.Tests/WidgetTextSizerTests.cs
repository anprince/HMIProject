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
    public void MeasureRequired_CjkTitle_CoversRenderedInkWidth()
    {
        // 真机验收发现：autoFit 量出的宽度画到图上会截字（"…/ 多柱柱状图"被裁成"…/ 多柱柱"），
        // 测量值比渲染墨迹窄约 15%~20%。此用例用离线出图量真实墨迹，钉住"测量值覆盖墨迹"这条口径。
        // 判据只做单向（测量 ≥ 墨迹），因为墨迹右缘受抗锯齿/末字形留白影响，不会比推进宽度更大；
        // 反方向（量得过多）不会导致截字，不在这里约束。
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
            const double labelX = 24, labelWidth = 1300;
            label.X = labelX; label.Y = 10; label.Width = labelWidth; label.Height = 40;
            screen.Widgets.Add(label);

            var outPath = Path.Combine(Path.GetTempPath(), $"hmi_sizer_{Guid.NewGuid():N}.png");
            try
            {
                // 2 倍出图：字形边缘的量化误差从 1 DIP 降到 0.5 DIP，跨 DPI/渲染模式更稳
                const double scale = 2;
                ScreenImageRenderer.RenderToPng(screen, outPath, scale);

                var inkRightPx = GetInkRightEdgePx(outPath);
                Assert.True(inkRightPx > 0, "渲染图上没有找到标题墨迹");

                // 像素 px 覆盖 [px, px+1)：取 px+1 才是"墨迹最远到达的坐标"（偏保守）
                var inkWidth = (inkRightPx + 1) / scale - labelX;

                // 墨迹必须落在标签宽度内，否则说明文字被裁了、这条用例就失去意义
                Assert.True(inkWidth < labelWidth,
                    $"墨迹宽 {inkWidth:F1} 已达标签宽 {labelWidth}——文字被裁剪，本用例无法判断测量口径");

                // 墨迹天然比排版推进宽度窄一点点（末字形右侧留白 + 抗锯齿），给 2px 余量；
                // 历史缺陷是量出来窄 15%~20%（≈100px），这个余量远拦不住它。
                const double tolerance = 2.0;
                Assert.True(
                    measured!.Value.Width + tolerance >= inkWidth,
                    $"测量宽度 {measured.Value.Width:F1} 比渲染墨迹宽度 {inkWidth:F1}px 窄超过 {tolerance}px —— autoFit 会截字");
            }
            finally { if (File.Exists(outPath)) File.Delete(outPath); }
        });
    }

    /// <summary>
    /// 扫 PNG 取「墨迹最右像素列」。黑底 + 彩字：任一通道明显高于黑（&gt;24）即算墨迹，
    /// 因此抗锯齿边缘像素也算进去（比"只认接近纯色的像素"更靠外、更保守），不受具体文字颜色影响。
    /// </summary>
    private static int GetInkRightEdgePx(string pngPath)
    {
        using var fs = File.OpenRead(pngPath);
        using var bitmap = new Bitmap(Image.FromStream(fs));
        var right = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            // 自右向左扫，命中即止：省掉大部分空白列为零的遍历
            for (var x = bitmap.Width - 1; x > right; x--)
            {
                var p = bitmap.GetPixel(x, y);
                if (p.R > 24 || p.G > 24 || p.B > 24) { right = x; break; }
            }
        }
        return right;
    }
}
