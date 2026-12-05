namespace Hmi.Automation;

/// <summary>
/// 自动化宿主进程级上下文。每个宿主进程（Studio/Runtime）只有一个实例，
/// 由启动时代码调用 <see cref="Initialize"/> 设置，工具实现通过它做权限校验。
/// </summary>
public static class AutomationContext
{
    private static AutomationOptions? _options;

    public static AutomationOptions Options =>
        _options ?? throw new InvalidOperationException("自动化上下文未初始化（宿主启动顺序有误）");

    public static bool IsInitialized => _options != null;

    public static void Initialize(AutomationOptions options) => _options = options;

    /// <summary>
    /// 权限校验（非抛出版本）：已授予返回 null，不足返回可直接展示的中文原因。
    /// 工具层 Guard 用它把拒绝转成结构化 <c>{ ok:false, error }</c>——抛异常会被 MCP 宿主
    /// 换成通用文案，Remedy 指引到不了 agent。
    /// </summary>
    public static string? Check(AutomationPermissions required)
    {
        if (!IsInitialized) return "自动化上下文未初始化（宿主启动顺序有误）";

        var granted = Options.Permissions;
        if ((granted & required) == required) return null;

        var name = required switch
        {
            AutomationPermissions.Read => "读取",
            AutomationPermissions.WriteProject => "写入工程（修改控件/画面）",
            AutomationPermissions.WriteRuntime => "写入运行时变量",
            _ => required.ToString(),
        };
        return $"未授予「{name}」权限，操作被拒绝。{Remedy()}";
    }

    /// <summary>权限校验：不足时抛出带中文说明的异常（MCP 会把它转成 isError 文本返回给 agent）。</summary>
    public static void Ensure(AutomationPermissions required)
    {
        var denial = Check(required);
        if (denial != null) throw new InvalidOperationException(denial);
    }

    /// <summary>
    /// 越权时的自救指引：按角色指向**真实的修改位置**。运行端没有设置界面、只能手改 JSON，
    /// 笼统地说「请在设置中开启」会让运行端的使用者无处可去。
    /// </summary>
    private static string Remedy() => AutomationRoles.Normalize(Options.Role) switch
    {
        AutomationRoles.Runtime =>
            $"请在 {AutomationSettingsStore.PathFor(AutomationRoles.Runtime)} 的 permissions 中加上对应项"
            + "（如 \"Read, WriteRuntime\"），改完重启运行端生效。",
        _ => "请在 Studio 的「参数配置 → 自动化服务(MCP)」设置中开启对应权限。",
    };
}
