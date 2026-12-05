using Hmi.Core;

namespace Hmi.Runtime.Views.Controls;

/// <summary>
/// 数字小键盘的浮动定位（纯算法，无 WPF 类型）。
/// 规则与抽离前 <c>MainWindow.PositionKeypadNear/SetKeypadPosition</c> 完全一致：
/// 控件下方优先 → 上方翻转 → 贴底 → 四边夹取。
/// </summary>
public static class KeypadPlacement
{
    /// <summary>距宿主边缘的最小留白（px）。</summary>
    public const double EdgeMargin = 8;

    /// <summary>键盘与触发控件之间的间距（px）。</summary>
    public const double Gap = 4;

    /// <param name="owner">触发控件在宿主坐标系中的矩形。</param>
    /// <param name="keypad">键盘尺寸。</param>
    /// <param name="host">宿主尺寸。</param>
    public static PointD Place(RectD owner, SizeD keypad, SizeD host)
    {
        var top = owner.Bottom + Gap;
        if (top + keypad.Height > host.Height - EdgeMargin)
            top = owner.Y - keypad.Height - Gap;
        if (top < EdgeMargin)
            top = host.Height - keypad.Height - EdgeMargin;

        var maxLeft = Math.Max(EdgeMargin, host.Width - keypad.Width - EdgeMargin);
        var maxTop = Math.Max(EdgeMargin, host.Height - keypad.Height - EdgeMargin);

        return new PointD(
            Math.Clamp(owner.X, EdgeMargin, maxLeft),
            Math.Clamp(top, EdgeMargin, maxTop));
    }
}
