using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Automation;

/// <summary>
/// 一次画面属性更新请求：<c>null</c> = 该字段不动；引用类字段可用哨兵值（见
/// <see cref="ScreenPropertySetter.IsClearSentinel"/>）表示"清除引用"——MCP 参数里没法把
/// "没传"与"传 null"区分开，所以清空必须用显式字符串表达。
/// </summary>
/// <remarks>
/// 字段名与 <see cref="Screen"/> 上的同名属性一一对应（见 <see cref="ScreenPropertySetter.EditableProperties"/>）：
/// Studio 侧靠这份对应关系把改动落进撤销栈。改名或加字段时必须两边同步，由单测校验一致性。
/// </remarks>
public sealed record ScreenUpdate
{
    public string? Name { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }

    /// <summary>底层画面（画面 Id / 名称 / 编号；哨兵值 = 清除该层）</summary>
    public string? BottomScreenId { get; init; }

    /// <summary>中层画面（画面 Id / 名称 / 编号；哨兵值 = 清除该层）</summary>
    public string? MiddleScreenId { get; init; }

    /// <summary>顶层画面（画面 Id / 名称 / 编号；哨兵值 = 清除该层）</summary>
    public string? TopScreenId { get; init; }

    public bool? ShowOverlay { get; init; }

    /// <summary>遮罩颜色 #AARRGGBB / #RRGGBB；空串 = 清空</summary>
    public string? OverlayColor { get; init; }

    /// <summary>安全级别（0~10）：运行端进入该画面所需的最低用户安全级别，0 = 不限制</summary>
    public int? MinSecurityLevel { get; init; }
}

/// <summary>
/// 画面属性写入（供 agent 的 <c>update_screen</c> 使用）。
/// </summary>
/// <remarks>
/// <para>
/// 三条契约：① **先全量校验、再落值**——校验失败时一个字段都不写（否则 agent 会留下半改状态）；
/// ② 分层引用复用 <see cref="ScreenLayerResolver"/> 的口径，自引用/悬空直接拒绝、成环只给警告
/// （与 <c>check_project</c> 的分级一致：循环在当前单层合成下不会出错）；
/// ③ 不抛异常，失败原因走 <c>error</c> 结构化返回——MCP 宿主会把异常替换成通用文案，agent 就看不到
/// "可用画面清单"这类必须据以自我纠正的信息了。
/// </para>
/// <para>
/// 真正落值之后才由 Studio 侧（<c>MainWindowViewModel.UpdateScreenById</c>）按属性差异登记撤销命令，
/// 因此这里刻意不碰 UI 与撤销栈，保持纯函数可单测。
/// </para>
/// </remarks>
public static class ScreenPropertySetter
{
    /// <summary>可被 <c>update_screen</c> 修改的 <see cref="Screen"/> 属性名（Studio 侧按它做撤销快照）。</summary>
    public static readonly IReadOnlyList<string> EditableProperties = new[]
    {
        nameof(Screen.Name),
        nameof(Screen.Width),
        nameof(Screen.Height),
        nameof(Screen.BottomScreenId),
        nameof(Screen.MiddleScreenId),
        nameof(Screen.TopScreenId),
        nameof(Screen.ShowOverlay),
        nameof(Screen.OverlayColor),
        nameof(Screen.MinSecurityLevel),
    };

    /// <summary>引用类字段的"清除"哨兵（大小写不敏感，忽略首尾空白）。</summary>
    private static readonly string[] ClearSentinels =
        { "", "none", "null", "clear", "-", "(none)", "(无)", "无" };

    /// <summary>该字符串是否表示"清除引用"。</summary>
    public static bool IsClearSentinel(string? value)
        => value != null && ClearSentinels.Any(s => string.Equals(s, value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 应用一次画面属性更新。
    /// </summary>
    /// <param name="project">工程（解析引用、体检分层引用用）</param>
    /// <param name="screen">目标画面</param>
    /// <param name="update">要改的字段（null = 不动）</param>
    /// <param name="error">失败原因；成功为 null</param>
    /// <param name="warnings">不阻断的成功提醒（如引用成环、缩小画面导致控件越界）</param>
    /// <returns>成功写入返回 true；校验失败返回 false 且**未改动任何字段**。</returns>
    public static bool TryApply(Project project, Screen screen, ScreenUpdate update,
        out string? error, out IReadOnlyList<string> warnings)
    {
        error = null;
        warnings = Array.Empty<string>();

        var oldWidth = screen.Width;
        var oldHeight = screen.Height;

        // ── 1) 先算出所有要写的值并校验（不落值）──

        var name = screen.Name;
        if (update.Name != null)
        {
            name = update.Name.Trim();
            if (name.Length == 0)
            {
                error = "画面名称不能为空";
                return false;
            }

            // 重名会同时毁掉"按名称定位画面"（工具与人工都依赖它）：一律拒绝，不静默改名
            var clash = project.Screens.FirstOrDefault(s =>
                !string.Equals(s.Id, screen.Id, StringComparison.Ordinal) &&
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (clash != null)
            {
                error = $"画面名称 '{name}' 已被其他画面占用（编号 {clash.ScreenNumber}），请换一个名字";
                return false;
            }
        }

        var width = screen.Width;
        if (update.Width.HasValue)
        {
            if (!IsValidSize(update.Width.Value))
            {
                error = $"画面宽度必须是大于 0 的有限数值（收到 {update.Width.Value}）";
                return false;
            }
            width = update.Width.Value;
        }

        var height = screen.Height;
        if (update.Height.HasValue)
        {
            if (!IsValidSize(update.Height.Value))
            {
                error = $"画面高度必须是大于 0 的有限数值（收到 {update.Height.Value}）";
                return false;
            }
            height = update.Height.Value;
        }

        string? bottomId = screen.BottomScreenId;
        if (update.BottomScreenId != null &&
            !TryResolveRef(project, screen, update.BottomScreenId, "底层", out bottomId, out error))
            return false;

        string? middleId = screen.MiddleScreenId;
        if (update.MiddleScreenId != null &&
            !TryResolveRef(project, screen, update.MiddleScreenId, "中层", out middleId, out error))
            return false;

        string? topId = screen.TopScreenId;
        if (update.TopScreenId != null &&
            !TryResolveRef(project, screen, update.TopScreenId, "顶层", out topId, out error))
            return false;

        var showOverlay = update.ShowOverlay ?? screen.ShowOverlay;

        var securityLevel = screen.MinSecurityLevel;
        if (update.MinSecurityLevel.HasValue)
        {
            var level = update.MinSecurityLevel.Value;
            if (level < 0 || level > 10)
            {
                error = $"安全级别必须在 0~10（收到 {level}）；0 = 不限制，10 = 管理员";
                return false;
            }
            securityLevel = level;
        }

        var overlayColor = screen.OverlayColor;
        if (update.OverlayColor != null)
        {
            if (string.IsNullOrWhiteSpace(update.OverlayColor))
            {
                overlayColor = null;   // 空串 = 清空（与 update_widget 对颜色属性的约定一致）
            }
            else
            {
                try
                {
                    overlayColor = ColorArgb.Parse(update.OverlayColor.Trim());
                }
                catch (Exception ex)
                {
                    error = $"遮罩颜色 '{update.OverlayColor}' 无效（应形如 #AARRGGBB 或 #RRGGBB）：{ex.Message}";
                    return false;
                }
            }
        }

        // ── 2) 落值 ──

        screen.Name = name;
        screen.Width = width;
        screen.Height = height;
        screen.BottomScreenId = bottomId;
        screen.MiddleScreenId = middleId;
        screen.TopScreenId = topId;
        screen.ShowOverlay = showOverlay;
        screen.OverlayColor = overlayColor;
        screen.MinSecurityLevel = securityLevel;

        // ── 3) 事后提醒（不阻断）──

        var notes = new List<string>();

        // 成环：例如 A 的底层设为 B、而 B 的底层又是 A。与 check_project 一样按"警告"处理
        foreach (var issue in ScreenLayerResolver.Inspect(project).Where(i => i.ScreenId == screen.Id))
            notes.Add(issue.Message);

        if (Math.Abs(width - oldWidth) > 0.001 || Math.Abs(height - oldHeight) > 0.001)
        {
            var outOfBounds = screen.Widgets.Count(w => ProjectChecker.IsOutOfBounds(w, width, height));
            if (outOfBounds > 0)
                notes.Add($"缩小后 {outOfBounds} 个控件超出画面边界（{width:F0}x{height:F0}）" +
                          "，check_project 会按警告报出；必要时用 update_widget / move_widget 调整位置");
        }

        warnings = notes;
        return true;
    }

    private static bool IsValidSize(double value) => double.IsFinite(value) && value > 0;

    /// <summary>解析分层引用：哨兵值 → 清除；否则按 Id / 名称 / 编号定位，失败时给出可读原因与可用画面清单。</summary>
    private static bool TryResolveRef(Project project, Screen screen, string raw, string kindLabel,
        out string? id, out string? error)
    {
        error = null;

        if (IsClearSentinel(raw))
        {
            id = null;
            return true;
        }

        Screen referenced;
        try
        {
            referenced = ProjectProjection.ResolveScreen(project, raw.Trim());
        }
        catch (InvalidOperationException ex)
        {
            id = null;
            error = $"{kindLabel}画面引用无效：{ex.Message}";
            return false;
        }

        if (string.Equals(referenced.Id, screen.Id, StringComparison.Ordinal))
        {
            id = null;
            error = $"画面「{screen.Name}」不能把{kindLabel}引用指向自己（会导致该层被禁用）";
            return false;
        }

        id = referenced.Id;
        return true;
    }
}
