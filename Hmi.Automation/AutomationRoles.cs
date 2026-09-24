namespace Hmi.Automation;

/// <summary>
/// 自动化宿主角色。角色不只是展示用的标签，它同时是**本机状态文件的命名维度**：
/// 连接信息 <c>automation.token.{role}.json</c> 与设置 <c>automation-settings.{role}.json</c>。
/// </summary>
/// <remarks>
/// 之所以要把角色提升为一等概念：Studio 与运行端可能同时运行（改画面 + 看运行效果），
/// 而端点端口由系统分配（<see cref="AutomationOptions.Port"/> = 0），连接信息文件是外部 agent
/// 唯一的发现途径。共用一份的后果是「谁后启动就只连得上谁」，且先启动者退出时会把
/// 后启动者的信息一并删掉。角色名集中在这里定义，避免各处的字符串字面量漂移。
/// </remarks>
public static class AutomationRoles
{
    /// <summary>设计端（HmiStudio）。</summary>
    public const string Studio = "studio";

    /// <summary>运行端（HmiRuntime）。</summary>
    public const string Runtime = "runtime";

    /// <summary>全部已知角色（顺序即提示文案里的展示顺序）。</summary>
    public static readonly string[] All = [Studio, Runtime];

    /// <summary>规范化为小写已知角色；未知返回 <c>null</c>。</summary>
    public static string? Normalize(string? role)
        => string.Equals(role, Studio, StringComparison.OrdinalIgnoreCase) ? Studio
         : string.Equals(role, Runtime, StringComparison.OrdinalIgnoreCase) ? Runtime
         : null;

    /// <summary>是否是已知角色。</summary>
    public static bool IsKnown(string? role) => Normalize(role) is not null;

    /// <summary>角色的中文显示名（提示文案用）。</summary>
    public static string DisplayName(string role) => Normalize(role) switch
    {
        Runtime => "运行端(Runtime)",
        Studio => "设计端(Studio)",
        _ => role,
    };
}
