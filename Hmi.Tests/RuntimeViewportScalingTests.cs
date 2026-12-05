using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Automation;
using Hmi.Automation.Dto;

namespace Hmi.Tests;

/// <summary>
/// 运行端等比适配（Viewbox）回归测试。
/// </summary>
/// <remarks>
/// 运行端把画面宿主包进 <c>Viewbox</c>（Stretch=Uniform）铺满窗口。这里锁住两条不能被破坏的契约：
/// 1) 被缩放的是祖先容器，设计根自己的布局尺寸仍是设计分辨率 —— 换算/命中全靠这一点；
/// 2) 运行端截图（<see cref="WindowImageRenderer"/>）截设计根时仍是设计像素、内容不被裁切，
///    否则 MCP 的 screenshot 会随显示器分辨率变尺寸，金标准比对全部失效。
/// </remarks>
public class RuntimeViewportScalingTests
{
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

    private static Grid BuildDesignRoot(double width, double height)
        => new() { Width = width, Height = height, Background = Brushes.Black };

    private static Viewbox WrapInViewbox(FrameworkElement child, Size viewport)
    {
        var viewbox = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.Both,
            Child = child,
        };
        viewbox.Measure(viewport);
        viewbox.Arrange(new Rect(new Point(0, 0), viewport));
        viewbox.UpdateLayout();
        return viewbox;
    }

    [Fact]
    public void ViewboxChild_KeepsDesignLayoutSize_WhileVisualIsScaled()
    {
        RunInSta(() =>
        {
            var designRoot = BuildDesignRoot(1024, 768);
            var viewbox = WrapInViewbox(designRoot, new Size(1536, 1152));

            // 布局尺寸仍是设计分辨率：ScreenHost/DesignRoot 的一切坐标换算以此为准
            Assert.Equal(1024, designRoot.ActualWidth);
            Assert.Equal(768, designRoot.ActualHeight);

            // 缩放只体现在视觉变换上（1536/1024 = 1.5）
            var corner = designRoot.TransformToAncestor(viewbox).Transform(new Point(1024, 768));
            Assert.Equal(1536, corner.X, 3);
            Assert.Equal(1152, corner.Y, 3);
        });
    }

    [Fact]
    public void RenderElementToPng_OfViewboxChild_StaysDesignPixels()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_viewbox_{Guid.NewGuid():N}.png");
        try
        {
            RunInSta(() =>
            {
                var designRoot = BuildDesignRoot(100, 50);
                designRoot.Children.Add(new Border
                {
                    Width = 10,
                    Height = 10,
                    Background = Brushes.Red,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                });

                // 视口是设计尺寸的 1.5 倍
                WrapInViewbox(designRoot, new Size(150, 75));

                RenderResultDto result = WindowImageRenderer.RenderElementToPng(designRoot, outPath);

                Assert.Equal(100, result.Width);
                Assert.Equal(50, result.Height);

                // 右下角的红块必须在图里（换算成 1.5 倍再裁切就会丢），证明截的是完整设计面
                var (b, g, r, a) = ReadPixel(outPath, 95, 45);
                Assert.Equal(255, a);
                Assert.Equal(255, r);
                Assert.Equal(0, g);
                Assert.Equal(0, b);
            });
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }

    private static (byte B, byte G, byte R, byte A) ReadPixel(string path, int x, int y)
    {
        var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var buffer = new byte[4];
        converted.CopyPixels(new Int32Rect(x, y, 1, 1), buffer, 4, 0);
        return (buffer[0], buffer[1], buffer[2], buffer[3]);
    }
}
