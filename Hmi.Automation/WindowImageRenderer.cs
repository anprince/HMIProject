// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Automation.Dto;

namespace Hmi.Automation;

/// <summary>
/// 把已渲染的 WPF 元素（运行端画面区）截成 PNG。**必须在 UI 线程调用**——
/// 与 <see cref="ScreenImageRenderer"/>（离线渲染内存 Screen、内部自建 STA 线程）的区别是：
/// 它截的是屏幕上真实的视觉树，含实时数据绑定后的样子，这正是运行端调试要看的。
/// </summary>
public static class WindowImageRenderer
{
    /// <summary>截取元素当前显示内容到 PNG，返回落盘绝对路径与像素尺寸。</summary>
    public static RenderResultDto RenderElementToPng(FrameworkElement element, string outputPath, double scale = 1.0)
    {
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale), scale, "缩放倍数必须为正数");
        if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("输出路径为空", nameof(outputPath));

        var fullPath = Path.GetFullPath(outputPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var width = Math.Max(1, (int)Math.Round(element.ActualWidth * scale));
        var height = Math.Max(1, (int)Math.Round(element.ActualHeight * scale));

        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(fullPath);
        encoder.Save(fs);

        return new RenderResultDto(fullPath, width, height);
    }
}
