namespace Hmi.Scripting;

/// <summary>
/// 脚本级联深度作用域：ScriptExecutor 在执行脚本前把当前深度写入 AsyncLocal，
/// ScriptContext 发布脚本写入时读取该深度并标记到 <see cref="Hmi.Core.BatchUpdate"/> 上，
/// 执行器据此识别"由脚本产生的更新"并限制联动级数（阻断脚本互写触发变量的 ping-pong 死循环）。
/// AsyncLocal 随执行上下文流动（含脚本内 fire-and-forget 的 PLC 下发任务），各并发脚本互不可见。
/// </summary>
internal static class ScriptCascade
{
    public static readonly AsyncLocal<int> Depth = new();
}
