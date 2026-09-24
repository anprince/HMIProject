using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// Image / 状态图片控件「字体图标」（SourceType=Icon）模式渲染回归测试。
/// <para>
/// 历史缺陷：<c>ScreenRenderer</c> 用 <c>FontFamily</c> 单参构造传 pack URI，
/// WPF 把整串当「系统已安装字体族名」查，不按 URI 解析 → 静默回退 Arial
/// → Font Awesome 私有区（PUA）码点无字形 → 图标空白或豆腐块。
/// </para>
/// <para>
/// 断言策略：用实心圆字形（<see cref="IconGlyph.Circle"/>，U+F111 是实心圆盘）渲染后统计墨迹，
/// 以「墨迹包围盒填充率」区分三种形态——真实的实心字形（≈π/4）、空心豆腐框（Arial 缺字回退）、
/// 完全没有墨迹（字体解析失败且不回退）。仅统计「有没有像素」无法区分后两者，故必须看填充率。
/// </para>
/// WPF 元素必须在 STA 线程创建，故渲染用例统一经由 <see cref="RunInSta"/> 执行。
/// </summary>
public class ImageIconRenderTests
{
    /// <summary>在专用 STA 线程上执行用例（WPF FrameworkElement 要求 STA），异常回传到测试线程。</summary>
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

    /// <summary>渲染结果中的墨迹统计。</summary>
    private readonly record struct InkStats(
        int InkCount,
        int BoxWidth,
        int BoxHeight,
        double BoxFillRatio,
        double CentroidX,
        double CentroidY);

    private static byte[] RenderPixels(Widget widget, int width, int height, out int stride)
    {
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s);
        var fe = renderer.Render(widget, designMode: false);

        fe.Measure(new Size(width, height));
        fe.Arrange(new Rect(0, 0, width, height));
        fe.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(fe);

        stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    /// <summary>统计墨迹（alpha 超过阈值的像素）的包围盒、填充率与重心。</summary>
    private static InkStats MeasureInk(byte[] pixels, int stride, int width, int height)
    {
        const int AlphaThreshold = 40;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, ink = 0;
        double sumX = 0, sumY = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (pixels[y * stride + x * 4 + 3] <= AlphaThreshold) continue;
                ink++;
                sumX += x;
                sumY += y;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }

        if (ink == 0)
            return new InkStats(0, 0, 0, 0, 0, 0);

        var boxW = maxX - minX + 1;
        var boxH = maxY - minY + 1;
        return new InkStats(ink, boxW, boxH, (double)ink / (boxW * boxH), sumX / ink, sumY / ink);
    }

    /// <summary>统计接近指定颜色的像素数量（用于区分占位框里图标与提示文字）。</summary>
    private static int CountPixelsNear(byte[] pixels, int stride, int width, int height,
        byte r, byte g, byte b, int tolerance)
    {
        var count = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * stride + x * 4;
                if (pixels[i + 3] <= 40) continue;
                if (Math.Abs(pixels[i] - b) <= tolerance &&        // Pbgra32: B,G,R,A
                    Math.Abs(pixels[i + 1] - g) <= tolerance &&
                    Math.Abs(pixels[i + 2] - r) <= tolerance)
                    count++;
            }
        }
        return count;
    }

    private static ImageWidget IconWidget(string glyph, FaFontStyle style, int size = 100) => new()
    {
        Name = "iconImage",
        Width = size,
        Height = size,
        SourceType = ImageSourceType.Icon,
        IconGlyph = glyph,
        IconFont = style
    };

    /// <summary>
    /// 图标模式必须画出「实心」墨迹：填充率高说明拿到的是真实 FA 字形；
    /// 字体解析失败回退 Arial 时得到的是空心豆腐框（填充率极低），不显示时则完全没有墨迹。
    /// 字形写法两种都要支持：Unicode 码点、图标名。
    /// </summary>
    [Theory]
    [InlineData(IconGlyph.Circle)]
    [InlineData("Circle")]
    public void ImageWidget_IconMode_DrawsSolidGlyphInk(string glyphInput)
    {
        const int Size = 100;

        RunInSta(() =>
        {
            var widget = IconWidget(glyphInput, FaFontStyle.Solid, Size);
            var pixels = RenderPixels(widget, Size, Size, out var stride);
            var stats = MeasureInk(pixels, stride, Size, Size);

            Assert.True(stats.InkCount > 0,
                $"图标模式没有画出任何墨迹（InkCount=0）——字体未解析，画布上会是空白。");
            Assert.True(stats.BoxFillRatio > 0.5,
                $"图标墨迹填充率仅 {stats.BoxFillRatio:F2}（墨迹 {stats.InkCount} 像素，" +
                $"包围盒 {stats.BoxWidth}×{stats.BoxHeight}），说明画出的不是实心字形" +
                $"（字体解析失败回退到系统字体时会渲染成空心豆腐框）。");
        });
    }

    /// <summary>图标必须居中于控件框内：Canvas 会忽略对齐属性，靠容器与文本对齐实现居中的回归保护。</summary>
    [Fact]
    public void ImageWidget_IconMode_CentersGlyphInWidgetBox()
    {
        const int Size = 100;

        RunInSta(() =>
        {
            var pixels = RenderPixels(IconWidget(IconGlyph.Circle, FaFontStyle.Solid, Size), Size, Size, out var stride);
            var stats = MeasureInk(pixels, stride, Size, Size);
            Assert.True(stats.InkCount > 0, "图标模式没有画出任何墨迹，无法判断居中。");

            // 墨迹重心应落在控件中心（±8px 容差）
            Assert.True(Math.Abs(stats.CentroidX - Size / 2.0) <= 8,
                $"图标墨迹横向重心 {stats.CentroidX:F1}，期望接近控件中心 {Size / 2.0}（贴左则偏小）。");
            Assert.True(Math.Abs(stats.CentroidY - Size / 2.0) <= 8,
                $"图标墨迹纵向重心 {stats.CentroidY:F1}，期望接近控件中心 {Size / 2.0}（贴顶则偏小）。");

            // 圆形字形在正方形控件内应近似等比：包围盒宽高比接近 1
            Assert.True(Math.Abs((double)stats.BoxWidth / stats.BoxHeight - 1) < 0.15,
                $"图标包围盒 {stats.BoxWidth}×{stats.BoxHeight} 宽高比偏离 1，画的可能不是圆形字形，或被拉伸。");
        });
    }

    /// <summary>
    /// 所选字体样式画不出该字形时（Play 只存在于 Solid，却指定 Regular），渲染必须自动回退到可用样式：
    /// 宁可换个样式画出来，也不能静默留白。
    /// </summary>
    [Fact]
    public void ImageWidget_IconMode_RequestedStyleWithoutGlyph_FallsBackAndStillDraws()
    {
        const int Size = 100;

        RunInSta(() =>
        {
            Assert.False(FontAwesomeFonts.HasGlyph(FaFontStyle.Regular, IconGlyph.Play),
                "前提失效：Play 本来是 Regular 里就有的字形，本用例需要改用一个 Regular 缺失的字形。");

            var pixels = RenderPixels(IconWidget(IconGlyph.Play, FaFontStyle.Regular, Size), Size, Size, out var stride);
            var stats = MeasureInk(pixels, stride, Size, Size);

            Assert.True(stats.InkCount > 0, "样式不可用时图标完全没画出来（应回退到可用样式）。");
            Assert.True(stats.BoxFillRatio > 0.35,
                $"回退后墨迹填充率仅 {stats.BoxFillRatio:F2}，画出的疑似豆腐框而非真实字形。");
        });
    }

    /// <summary>未设置图片源时的占位框：既要画出 FA 图标，也要画出提示文字。</summary>
    [Fact]
    public void ImageWidget_Placeholder_DrawsIconAndHintText()
    {
        const int Width = 120, Height = 90;

        RunInSta(() =>
        {
            var widget = new ImageWidget { Name = "emptyImage", Width = Width, Height = Height };
            var pixels = RenderPixels(widget, Width, Height, out var stride);

            // 占位框：图标 = Gray(#808080)，提示文字 = DarkGray(#A9A9A9)，底色 = LightGray(#D3D3D3)
            var iconInk = CountPixelsNear(pixels, stride, Width, Height, 0x80, 0x80, 0x80, tolerance: 8);
            var hintInk = CountPixelsNear(pixels, stride, Width, Height, 0xA9, 0xA9, 0xA9, tolerance: 8);

            Assert.True(iconInk >= 20, $"占位框里的 FA 图标没有画出来（Gray 墨迹仅 {iconInk} 像素）——字体未解析。");
            Assert.True(hintInk >= 20, $"占位框里的提示文字没有画出来（DarkGray 墨迹仅 {hintInk} 像素）。");
        });
    }

    /// <summary>状态图片继承 Image：图标模式必须与 Image 控件表现一致（此前渲染器完全不处理，设了必空白）。</summary>
    [Fact]
    public void StateImageWidget_IconMode_DrawsSolidGlyphInk()
    {
        const int Size = 100;

        RunInSta(() =>
        {
            var widget = new StateImageWidget
            {
                Name = "stateImage",
                Width = Size,
                Height = Size,
                SourceType = ImageSourceType.Icon,
                IconGlyph = IconGlyph.Circle,
                IconFont = FaFontStyle.Solid
            };

            var pixels = RenderPixels(widget, Size, Size, out var stride);
            var stats = MeasureInk(pixels, stride, Size, Size);

            Assert.True(stats.InkCount > 0, "状态图片的图标模式没有画出任何墨迹（渲染器未处理 Icon 模式）。");
            Assert.True(stats.BoxFillRatio > 0.5,
                $"状态图片图标墨迹填充率仅 {stats.BoxFillRatio:F2}，画出的疑似豆腐框。");
            Assert.True(Math.Abs(stats.CentroidX - Size / 2.0) <= 8 && Math.Abs(stats.CentroidY - Size / 2.0) <= 8,
                $"状态图片图标未居中（重心 {stats.CentroidX:F1},{stats.CentroidY:F1}）。");
        });
    }
}
