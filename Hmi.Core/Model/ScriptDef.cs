namespace Hmi.Core;

/// <summary>脚本定义——工程级可执行 C# 代码片段</summary>
public sealed class ScriptDef
{
    /// <summary>全局唯一标识</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>脚本名称（用户可读）</summary>
    public string Name { get; set; } = "";

    /// <summary>触发器类型</summary>
    public ScriptTriggerType TriggerType { get; set; }

    /// <summary>
    /// 触发条件：
    /// - OnTagChange → Tag 名称
    /// - OnTimer → 周期毫秒数（如 "1000"）
    /// - OnScreenLoad/Unload → ScreenId
    /// - OnButtonClick → WidgetId
    /// - OnProjectLoad/Unload → 空
    /// </summary>
    public string? TriggerCondition { get; set; }

    /// <summary>C# 脚本源代码（通过 Roslyn 编译执行，全局变量 Host 提供 IScriptHost 能力）</summary>
    public string ScriptBody { get; set; } = "";

    /// <summary>是否启用（禁用后不编译不执行）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>执行超时（毫秒），0 使用默认值（5000ms）</summary>
    public int TimeoutMs { get; set; }
}
