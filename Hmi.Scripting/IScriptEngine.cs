using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>脚本引擎接口——编译与执行</summary>
public interface IScriptEngine
{
    /// <summary>编译脚本代码（预编译验证用），返回编译结果</summary>
    ScriptCompileResult Compile(string scriptId, string code);

    /// <summary>
    /// 执行已编译的脚本，传入 Host 上下文；若未编译则自动编译。
    /// 超时由引擎内部按 <paramref name="timeoutMs"/> 强制：脚本未在期限内完成即放弃执行并隔离。
    /// （实测 Roslyn 的取消 token 无法中断脚本内部挂起的 await，也没有抢占式中断——
    /// 无论脚本是否含 await，超时未完成只能放弃。外部 ct 触发视为停机取消，不隔离。）
    /// </summary>
    Task<ScriptExecutionResult> ExecuteAsync(
        string scriptId, IScriptHost host, CancellationToken ct = default, int? timeoutMs = null);

    /// <summary>脚本是否已因"超时且未响应取消"（疑似死循环）被隔离。重新编译该脚本或清空缓存后解除。</summary>
    bool IsQuarantined(string scriptId);

    /// <summary>移除指定脚本的编译缓存</summary>
    void Invalidate(string scriptId);

    /// <summary>清空所有编译缓存</summary>
    void ClearCache();
}

/// <summary>脚本执行结果</summary>
public sealed class ScriptExecutionResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public object? ReturnValue { get; init; }
    public double ExecutionTimeMs { get; init; }
    public double CompileTimeMs { get; init; }

    /// <summary>true 表示脚本未响应超时取消被放弃执行并隔离（Roslyn 取消是协作式的，CPU 死循环无法中断）</summary>
    public bool Abandoned { get; init; }

    public static ScriptExecutionResult Ok(object? returnValue, double execMs, double compileMs) =>
        new() { Success = true, ReturnValue = returnValue, ExecutionTimeMs = execMs, CompileTimeMs = compileMs };

    public static ScriptExecutionResult Fail(string error, double execMs, double compileMs = 0, bool abandoned = false) =>
        new() { Success = false, Error = error, ExecutionTimeMs = execMs, CompileTimeMs = compileMs, Abandoned = abandoned };
}
