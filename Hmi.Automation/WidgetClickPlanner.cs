using System.Windows;
using System.Windows.Controls.Primitives;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>点击手势：怎么把一个"点击"施加到渲染元素上。</summary>
public enum ClickGesture
{
    /// <summary>无法点击（元素类型不支持）</summary>
    None = 0,

    /// <summary>按钮类：直接触发 <see cref="ButtonBase.ClickEvent"/>（不需要鼠标）</summary>
    InvokeClick = 1,

    /// <summary>非按钮类：派发左键按下 + 抬起（如报警条、弹窗遮罩的 MouseLeftButtonUp 处理器）</summary>
    MousePress = 2,
}

/// <summary>
/// MCP/脚本"点击画面元件"的判定规则（纯函数，可单测）。
/// </summary>
/// <remarks>
/// <para>
/// 运行端点击有两条路：**派发事件**（安全、不动鼠标，验控件接线）与**真实输入**（验命中/遮挡）。
/// 本类只回答两个问题：这个控件能不能点、该派发哪种事件——两条路共用同一套判定，
/// 避免"invoke 能点、input 点不到"这种口径分叉。
/// </para>
/// <para>
/// 刻意不用 `FrameworkElement` 实例做参数（只要 Type）：单元测试不必创建 WPF 元素，
/// 判定逻辑在 CI 里可覆盖；真正派发在运行端做。
/// </para>
/// </remarks>
public static class WidgetClickPlanner
{
    /// <summary>按元素运行时类型选手势。</summary>
    public static ClickGesture ChooseGesture(Type elementType)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        if (typeof(ButtonBase).IsAssignableFrom(elementType)) return ClickGesture.InvokeClick;
        if (typeof(FrameworkElement).IsAssignableFrom(elementType)) return ClickGesture.MousePress;
        return ClickGesture.None;
    }

    /// <summary>
    /// 控件类型是否有点击语义（只有这些类型允许 <c>click_widget</c>）。
    /// </summary>
    /// <remarks>
    /// 判定口径 = 运行端 <c>RegisterWidgetEvents</c> 里真的挂了点击处理器的类型。
    /// 其余控件（文本/指示灯/趋势/Slider/ComboBox…）没有"点击"这个动作，
    /// 让调用方改用 <c>write_tag</c> 或前进/后翻等专门工具，避免"点了没反应"的假成功。
    /// </remarks>
    public static bool IsClickable(Widget? widget) => widget switch
    {
        ButtonWidget => true,
        FunctionKeyWidget => true,
        ScreenJumpWidget => true,
        PopupWindowWidget => true,
        KnifeSwitchWidget => true,
        ToggleSwitchWidget => true,
        BitStateSetWidget => true,
        NumericWidget numeric => numeric.AllowInput,          // 关闭输入时点它不弹键盘，等于不可点
        UserLoginWidget login => login.DisplayMode == UserLoginDisplayMode.Login,
        RecipeCallWidget => true,
        SoundPlayerWidget => true,
        AlarmBarWidget bar => !string.IsNullOrEmpty(bar.TargetScreenId),  // 没配目标画面的报警条只是展示
        _ => false,
    };

    /// <summary>
    /// 按 Id（精确）或 Name（大小写不敏感）匹配点击目标；重名会全部返回，由调用方报错并列出候选。
    /// </summary>
    public static IReadOnlyList<Widget> Match(IEnumerable<Widget>? widgets, string? key)
    {
        if (widgets == null || string.IsNullOrWhiteSpace(key)) return Array.Empty<Widget>();

        var all = widgets.Where(w => w != null).ToList();

        var byId = all.Where(w => string.Equals(w.Id, key, StringComparison.Ordinal)).ToList();
        if (byId.Count > 0) return byId;

        return all.Where(w => string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
