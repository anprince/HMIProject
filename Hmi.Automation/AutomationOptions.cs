namespace Hmi.Automation;

/// <summary>
/// 自动化（MCP）服务的运行时配置。
/// </summary>
/// <remarks>
/// <para>
/// 持久化在 <c>%APPDATA%\HmiStudio\automation-settings.{role}.json</c>（按角色分文件，见
/// <see cref="AutomationSettingsStore.PathFor"/>），**绝不写入工程文件**——工程会被分享、提交，
/// 而开关与权限是「本机本用户」的策略。令牌更不落盘（每次进程启动随机生成）。
/// </para>
/// <para>
/// 两端默认值不同（见 <see cref="AutomationSettingsStore.LoadForStartup"/>）：Studio 默认关闭、
/// 需在设置页显式开启；运行端默认开启且只读——产线机通常只装运行端，若默认关闭则自动化永远开不起来。
/// </para>
/// </remarks>
public sealed class AutomationOptions
{
    /// <summary>总开关。Studio 默认 false（须显式开启）；运行端默认 true（只读）。</summary>
    public bool Enable { get; set; }

    /// <summary>监听端口。0 = 由系统分配（推荐）。</summary>
    public int Port { get; set; }

    /// <summary>已授予的权限位。</summary>
    public AutomationPermissions Permissions { get; set; } = AutomationPermissions.Read;

    /// <summary>本次进程启动时随机生成的访问令牌。</summary>
    public string Token { get; set; } = "";

    /// <summary>宿主角色，取值见 <see cref="AutomationRoles"/>（studio / runtime）。</summary>
    public string Role { get; set; } = AutomationRoles.Studio;

    /// <summary>当前打开的工程路径（供 agent 判断连的是哪个工程）。</summary>
    public string? ProjectPath { get; set; }
}
