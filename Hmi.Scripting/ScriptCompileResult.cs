namespace Hmi.Scripting;

/// <summary>脚本编译结果</summary>
public sealed class ScriptCompileResult
{
    /// <summary>是否编译成功</summary>
    public bool Success { get; init; }

    /// <summary>编译错误信息（含行号）</summary>
    public IReadOnlyList<ScriptCompileError> Errors { get; init; } = Array.Empty<ScriptCompileError>();

    /// <summary>编译耗时（毫秒）</summary>
    public double CompileTimeMs { get; init; }

    public static ScriptCompileResult Ok(double compileTimeMs) =>
        new() { Success = true, CompileTimeMs = compileTimeMs };

    public static ScriptCompileResult Fail(IReadOnlyList<ScriptCompileError> errors, double compileTimeMs) =>
        new() { Success = false, Errors = errors, CompileTimeMs = compileTimeMs };
}

/// <summary>脚本编译错误</summary>
public sealed class ScriptCompileError
{
    public string Message { get; init; } = "";
    public int Line { get; init; }
    public int Column { get; init; }
    public string? LineText { get; init; }

    public override string ToString() =>
        $"(行 {Line}, 列 {Column}): {Message}";
}
