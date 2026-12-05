using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 弹窗定位计算（纯函数，无 WPF 依赖）。
/// </summary>
/// <remarks>
/// 抽出来单测的原因：定位错位是弹窗最直观的缺陷，但在运行端只能靠肉眼发现；
/// 这里用 <see cref="RectD"/>/<see cref="PointD"/> 做成纯计算，三种模式与边界夹取都能直接断言。
/// 运行端负责把触发元件/画面坐标换算到弹窗宿主（可视区）坐标系，本类只做算式。
/// </remarks>
public static class PopupLayout
{
    /// <summary>标题栏高度（像素）。窗口总高 = 内容区高 + 该值（显示标题栏时）。</summary>
    public const double TitleBarHeight = 28;

    /// <summary>
    /// 计算弹窗左上角在宿主坐标系里的位置。
    /// </summary>
    /// <param name="mode">定位模式</param>
    /// <param name="anchorRect">触发元件在宿主坐标系里的矩形（仅 <see cref="PopupPositionMode.AlignToObject"/> 使用）</param>
    /// <param name="popupWidth">窗口总宽（含边框，不含投影）</param>
    /// <param name="popupHeight">窗口总高（内容区 + 标题栏）</param>
    /// <param name="hostWidth">宿主宽（可视区）</param>
    /// <param name="hostHeight">宿主高（可视区）</param>
    /// <param name="offsetX">水平偏移</param>
    /// <param name="offsetY">垂直偏移</param>
    /// <param name="absoluteX">绝对坐标 X（已换算到宿主坐标系，仅 <see cref="PopupPositionMode.Absolute"/> 使用）</param>
    /// <param name="absoluteY">绝对坐标 Y（同上）</param>
    /// <remarks>
    /// 结果一律夹取到宿主可视区内：窗口比可视区大时贴左上角，保证标题栏（拖动/关闭入口）始终可点到。
    /// </remarks>
    public static PointD Compute(PopupPositionMode mode,
        RectD anchorRect, double popupWidth, double popupHeight,
        double hostWidth, double hostHeight,
        double offsetX = 0, double offsetY = 0,
        double absoluteX = 0, double absoluteY = 0)
    {
        double left, top;

        switch (mode)
        {
            case PopupPositionMode.Center:
                left = (hostWidth - popupWidth) / 2 + offsetX;
                top = (hostHeight - popupHeight) / 2 + offsetY;
                break;

            case PopupPositionMode.Absolute:
                left = absoluteX + offsetX;
                top = absoluteY + offsetY;
                break;

            default: // AlignToObject
                left = anchorRect.X + offsetX;
                top = anchorRect.Y + offsetY;
                break;
        }

        return new PointD(
            ClampAxis(left, hostWidth - popupWidth),
            ClampAxis(top, hostHeight - popupHeight));
    }

    /// <summary>把坐标夹取到 [0, max]；max ≤ 0（窗口比宿主还大）时贴 0。</summary>
    private static double ClampAxis(double value, double max)
        => max <= 0 ? 0 : Math.Min(Math.Max(0, value), max);
}
