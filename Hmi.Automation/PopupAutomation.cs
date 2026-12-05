using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// 自动化（MCP / 脚本）打开弹窗时的默认形态。
/// </summary>
/// <remarks>
/// <para>
/// 自动化没有"触发元件"，所以不能沿用画面元件的 <see cref="PopupPositionMode.AlignToObject"/>：
/// 一律居中 + 遮罩 + 可关闭，尺寸缺省就是目标画面自身尺寸。这里只做数据构造，
/// 真正的开窗仍走运行端同一条 <c>MainWindow.OpenPopup</c>（遮罩、轮询接入、脚本钩子都复用）。
/// </para>
/// <para>
/// 抽成独立纯函数是为了可单测：参数夹取（负尺寸、超长自动关闭）在运行端只能靠肉眼发现。
/// </para>
/// </remarks>
public static class PopupAutomation
{
    /// <summary>自动关闭上限（秒）——一天，超过按一天算，避免按毫秒误解成"永不关闭"。</summary>
    public const int MaxAutoCloseSeconds = 86400;

    /// <summary>自动化弹窗的叠放次序：压在人手打开的弹窗（默认 0）之上，便于 agent 引起操作员注意。</summary>
    public const int DefaultZOrder = 50;

    /// <summary>
    /// 构造一个"自动化用"的弹窗元件数据。
    /// </summary>
    /// <param name="screen">目标画面（弹窗内容）</param>
    /// <param name="width">窗口内容区宽度（≤0 = 目标画面宽度）</param>
    /// <param name="height">窗口内容区高度（≤0 = 目标画面高度）</param>
    /// <param name="modal">是否加遮罩并拦截下层点击（同时决定"点窗外是否关闭"）</param>
    /// <param name="autoCloseSeconds">多少秒后自动关闭（0 = 不自动关闭；上限 <see cref="MaxAutoCloseSeconds"/>）</param>
    /// <param name="title">标题栏文字（空白 = 运行端回落到画面名）</param>
    public static PopupWindowWidget CreateWidget(Screen screen, double width = 0, double height = 0,
        bool modal = true, int autoCloseSeconds = 0, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(screen);

        return new PopupWindowWidget
        {
            TargetScreenId = screen.Id,
            Title = title?.Trim() ?? "",
            Label = "弹窗",
            TriggerMode = PopupTriggerMode.Click,
            PositionMode = PopupPositionMode.Center,
            PopupWidth = Math.Max(0, width),
            PopupHeight = Math.Max(0, height),
            ShowTitleBar = true,
            ShowCloseButton = true,
            AllowDrag = true,
            ShowShadow = true,
            BorderRadius = 8,
            DimBackground = modal,
            CloseOnOutsideClick = modal,
            AutoCloseSeconds = Math.Clamp(autoCloseSeconds, 0, MaxAutoCloseSeconds),
            ZOrder = DefaultZOrder,
        };
    }
}
