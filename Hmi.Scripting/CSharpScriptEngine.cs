using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>
/// 基于 Roslyn Scripting API 的 C# 脚本引擎。
/// 维护编译缓存，避免每次触发重复编译。
/// 脚本内可通过全局变量 <c>Host</c> (IScriptHost) 与系统交互。
/// 支持通过 SetExternalReferences 加载第三方 DLL。
/// 支持通过 SetTags 注入 Tags 静态包装类，提供变量级 IntelliSense 和类型安全访问。
/// </summary>
public sealed class CSharpScriptEngine : IScriptEngine
{
    private readonly ConcurrentDictionary<string, Script<object>> _cache = new();

    /// <summary>外部 DLL 引用路径（由 ScriptExecutor 在 LoadScripts 时注入）</summary>
    private List<string> _externalReferences = new();

    /// <summary>Tags 静态类源码前缀（由 SetTags 注入），编译时前置拼接到用户代码</summary>
    private string _tagsPrefixCode = "";

    /// <summary>Tags 前缀代码的行数（用于编译错误行号偏移）</summary>
    private int _tagsPrefixLineCount;

    /// <summary>设置外部 DLL 引用路径（清空旧路径并设置新路径，同时清空编译缓存）</summary>
    public void SetExternalReferences(IEnumerable<string> paths)
    {
        _externalReferences = paths.ToList();
        ClearCache();
    }

    /// <summary>
    /// 设置工程变量表（生成 Tags 静态类源码，注入到后续所有 Compile 调用中）。
    /// 传入 null 或空列表将清除 Tags 注入。
    /// </summary>
    public void SetTags(IReadOnlyList<Tag>? tags)
    {
        if (tags != null && tags.Count > 0)
        {
            _tagsPrefixCode = TagWrapperGenerator.Generate(tags)
                + "\nTags.__host = Host;\n";
            _tagsPrefixLineCount = _tagsPrefixCode.Count(c => c == '\n');
        }
        else
        {
            _tagsPrefixCode = "";
            _tagsPrefixLineCount = 0;
        }
        ClearCache();
    }

    /// <summary>编译脚本代码，返回编译结果（不含执行）。Tags 前缀代码会自动注入。</summary>
    public ScriptCompileResult Compile(string scriptId, string code)
    {
        // 检查用户代码是否为空（Tags 前缀不计数）
        if (string.IsNullOrWhiteSpace(code))
            return ScriptCompileResult.Fail(
                new[] { new ScriptCompileError { Message = "脚本代码为空", Line = 1 } }, 0);

        var sw = Stopwatch.StartNew();
        try
        {
            var options = ScriptOptions.Default
                .WithImports(ScriptReferenceResolver.DefaultImports)
                .WithReferences(ScriptReferenceResolver.GetAssemblies(_externalReferences));

            // 拼接 Tags 前缀 + 用户代码
            string fullCode = _tagsPrefixCode + code;

            var script = CSharpScript.Create<object>(fullCode, options, typeof(ScriptGlobals));
            var diagnostics = script.Compile();

            sw.Stop();
            var errors = diagnostics
                .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .Select(d =>
                {
                    int rawLine = d.Location.GetLineSpan().StartLinePosition.Line + 1;
                    // 偏移行号：用户代码的行号从 1 开始
                    int userLine = rawLine - _tagsPrefixLineCount;
                    if (userLine < 1) userLine = 1;
                    return new ScriptCompileError
                    {
                        Message = d.GetMessage(),
                        Line = userLine,
                        Column = d.Location.GetLineSpan().StartLinePosition.Character + 1,
                        LineText = d.Location.SourceTree?.GetText().Lines
                            .ElementAtOrDefault(rawLine - 1).ToString()
                    };
                })
                .ToList();

            if (errors.Count > 0)
                return ScriptCompileResult.Fail(errors, sw.Elapsed.TotalMilliseconds);

            // 编译成功，加入缓存
            _cache[scriptId] = script;
            return ScriptCompileResult.Ok(sw.Elapsed.TotalMilliseconds);
        }
        catch (CompilationErrorException cex)
        {
            sw.Stop();
            var errors = cex.Diagnostics
                .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .Select(d =>
                {
                    int rawLine = d.Location.GetLineSpan().StartLinePosition.Line + 1;
                    int userLine = rawLine - _tagsPrefixLineCount;
                    if (userLine < 1) userLine = 1;
                    return new ScriptCompileError
                    {
                        Message = d.GetMessage(),
                        Line = userLine,
                        Column = d.Location.GetLineSpan().StartLinePosition.Character + 1,
                    };
                })
                .ToList();

            return ScriptCompileResult.Fail(errors, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>执行已编译/缓存的脚本。Tags.__host 已在编译时代码中注入为 Host 的赋值。</summary>
    public async Task<ScriptExecutionResult> ExecuteAsync(
        string scriptId, IScriptHost host, CancellationToken ct = default)
    {
        if (!_cache.TryGetValue(scriptId, out var script))
            return ScriptExecutionResult.Fail($"脚本 {scriptId} 未编译", 0);

        var sw = Stopwatch.StartNew();
        try
        {
            var globals = new ScriptGlobals(host);
            var result = await script.RunAsync(globals, cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();

            return ScriptExecutionResult.Ok(result.ReturnValue, sw.Elapsed.TotalMilliseconds, 0);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return ScriptExecutionResult.Fail("脚本执行超时", sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return ScriptExecutionResult.Fail(ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>编译并执行脚本（Studio 编译检查用）</summary>
    public async Task<ScriptExecutionResult> CompileAndExecuteAsync(
        string scriptId, string code, IScriptHost host, CancellationToken ct = default)
    {
        var compileResult = Compile(scriptId, code);
        if (!compileResult.Success)
            return ScriptExecutionResult.Fail(
                string.Join("; ", compileResult.Errors.Select(e => e.ToString())),
                0, compileResult.CompileTimeMs);

        var execResult = await ExecuteAsync(scriptId, host, ct).ConfigureAwait(false);
        return execResult.Success
            ? ScriptExecutionResult.Ok(execResult.ReturnValue, execResult.ExecutionTimeMs, compileResult.CompileTimeMs)
            : ScriptExecutionResult.Fail(execResult.Error ?? "", execResult.ExecutionTimeMs, compileResult.CompileTimeMs);
    }

    /// <summary>移除单个脚本缓存</summary>
    public void Invalidate(string scriptId) => _cache.TryRemove(scriptId, out _);

    /// <summary>清空所有编译缓存</summary>
    public void ClearCache() => _cache.Clear();

    /// <summary>缓存中的脚本数量</summary>
    public int CacheCount => _cache.Count;

    /// <summary>获取所有缓存脚本 ID（用于 LoadScripts 时清理失效缓存）</summary>
    public ICollection<string> GetCacheKeys() => _cache.Keys;
}
