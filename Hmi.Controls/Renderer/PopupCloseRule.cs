namespace Hmi.Controls;

/// <summary>
/// 弹窗关闭规则（纯函数，无 WPF 依赖），供运行端 200ms tick 判定。
/// </summary>
/// <remarks>
/// 只有"到点自动关"和"位触发"两类条件值得抽出来单测：
/// 标题栏 ✕ 与点击窗外是用户显式动作，接在事件里即可。
/// </remarks>
public static class PopupCloseRule
{
    /// <summary>打开后是否已到自动关闭时间（<see cref="PopupWindowWidget.AutoCloseSeconds"/> = 0 表示不自动关闭）。</summary>
    public static bool ShouldAutoClose(PopupWindowWidget widget, DateTime openedAt, DateTime now)
        => widget.AutoCloseSeconds > 0
           && (now - openedAt).TotalSeconds >= widget.AutoCloseSeconds;

    /// <summary>
    /// 位触发是否要求"现在打开"。<paramref name="bitValue"/> 为 null 表示读不到值
    /// （通信中断 / 未绑定变量），此时一律不动作，避免把"读不到"当成 0 而误关窗。
    /// </summary>
    public static bool ShouldOpenByBit(PopupTriggerMode mode, bool? bitValue)
        => mode == PopupTriggerMode.BitLevel && bitValue == true;

    /// <summary>位触发是否要求"现在关闭"（位归零关闭）。规则同 <see cref="ShouldOpenByBit"/>。</summary>
    public static bool ShouldCloseByBit(PopupTriggerMode mode, bool? bitValue)
        => mode == PopupTriggerMode.BitLevel && bitValue == false;
}
