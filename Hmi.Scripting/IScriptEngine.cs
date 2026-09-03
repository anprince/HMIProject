using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>脚本引擎接口——编译与执行</summary>
public interface IScriptEngine
{
    /// <summary>编译脚本代码（预编译验证用），返回编译结果</summary>
    ScriptCompileResult Compile(string scriptId, string code);

    /// <summary>执行已编译的脚本，传入 Host 上下文；若未编译则自动编译</summary>
    Task<ScriptExecutionResult> ExecuteAsync(string scriptId, IScriptHost host, CancellationToken ct = default);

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

    public static ScriptExecutionResult Ok(object? returnValue, double execMs, double compileMs) =>
        new() { Success = true, ReturnValue = returnValue, ExecutionTimeMs = execMs, CompileTimeMs = compileMs };

    public static ScriptExecutionResult Fail(string error, double execMs, double compileMs = 0) =>
        new() { Success = false, Error = error, ExecutionTimeMs = execMs, CompileTimeMs = compileMs };
}
