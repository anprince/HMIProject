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
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly ConcurrentDictionary<string, Script<object>> _cache = new();

    /// <summary>已隔离的脚本（超时且未响应取消，疑似死循环）。重新编译或清缓存后解除。</summary>
    private readonly ConcurrentDictionary<string, byte> _quarantined = new();

    /// <summary>脚本执行指标（进程生命周期累计，由 ExecuteAsync 记录）</summary>
    public ScriptMetrics Metrics { get; } = new();

    /// <summary>脚本被隔离时触发（scriptId, 原因）。Runtime 订阅后向操作员警示。</summary>
    public event Action<string, string>? ScriptQuarantined;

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

            // 编译成功，加入缓存；重新编译成功即解除隔离（脚本大概率已被用户修改）
            _cache[scriptId] = script;
            _quarantined.TryRemove(scriptId, out _);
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

    /// <summary>
    /// 执行已编译/缓存的脚本。Tags.__host 已在编译时代码中注入为 Host 的赋值。
    /// Roslyn 的取消是协作式的且无法中断脚本内部挂起的 await，CPU 死循环更无法抢占——
    /// 直接 await RunAsync 会永久卡住调用方。这里把执行派发到线程池并用 WhenAny 检测
    /// "超时已到但脚本未完成"：放弃该执行并隔离脚本，由执行器/调度器在后续触发时跳过。
    /// </summary>
    /// <summary>执行脚本并记录运行指标（执行次数/失败/放弃/耗时/最近错误），供 script_status 与监控面板查询</summary>
    public async Task<ScriptExecutionResult> ExecuteAsync(
        string scriptId, IScriptHost host, CancellationToken ct = default, int? timeoutMs = null)
    {
        var stats = Metrics.GetOrAdd(scriptId);
        var result = await ExecuteCoreAsync(scriptId, host, ct, timeoutMs).ConfigureAwait(false);

        Interlocked.Increment(ref stats.Executions);
        Interlocked.Add(ref stats.TotalExecutionMs, (long)result.ExecutionTimeMs);
        if (!result.Success)
        {
            Interlocked.Increment(ref stats.Failures);
            if (result.Abandoned)
                Interlocked.Increment(ref stats.Abandoned);
            Interlocked.Exchange(ref stats.LastError, result.Error);
            Interlocked.Exchange(ref stats.LastErrorAtUtcTicks, DateTime.UtcNow.Ticks);
        }
        Interlocked.Exchange(ref stats.LastExecutedAtUtcTicks, DateTime.UtcNow.Ticks);
        return result;
    }

    private async Task<ScriptExecutionResult> ExecuteCoreAsync(
        string scriptId, IScriptHost host, CancellationToken ct = default, int? timeoutMs = null)
    {
        if (_quarantined.ContainsKey(scriptId))
            return ScriptExecutionResult.Fail(
                "脚本已因超时未响应取消被隔离（疑似死循环），重新编译或重新加载工程后解除",
                0, abandoned: true);

        if (!_cache.TryGetValue(scriptId, out var script))
            return ScriptExecutionResult.Fail($"脚本 {scriptId} 未编译", 0);

        var globals = new ScriptGlobals(host);
        var sw = Stopwatch.StartNew();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeoutMs is > 0) timeoutCts.CancelAfter(timeoutMs.Value);

        // 关键：RunAsync 对无 await 的同步脚本会在调用线程上"同步跑完"——
        // CPU 死循环会让 RunAsync 本身永不返回，WhenAny 永远没机会介入。
        // 必须把执行派发到线程池，调用方才能在超时后放弃；被放弃的执行仍占着一个线程池线程
        // （阻塞型循环无害，CPU 型循环会烧到进程退出），这是进程内脚本引擎的固有限制。
        var runTask = Task.Run(() => script.RunAsync(globals, timeoutCts.Token), timeoutCts.Token);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = timeoutCts.Token.Register(() => cancelled.TrySetResult());

        var winner = await Task.WhenAny(runTask, cancelled.Task).ConfigureAwait(false);

        if (winner != runTask && !runTask.IsCompleted)
        {
            // 触发取消的是外部 ct（停机）时不算死循环——停机放弃执行是正常语义
            if (ct.IsCancellationRequested)
            {
                sw.Stop();
                return ScriptExecutionResult.Fail("脚本执行被取消", sw.Elapsed.TotalMilliseconds);
            }

            _quarantined[scriptId] = 1;
            // 被放弃的任务仍在后台运行：挂上异常观察，避免将来 faulted 时变成未观察异常
            _ = runTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            sw.Stop();
            Logger.Error(
                "Script [{Id}] exceeded {Timeout}ms without responding to cancellation (suspected infinite loop) — quarantined",
                scriptId, timeoutMs);
            ScriptQuarantined?.Invoke(scriptId, $"执行超过 {timeoutMs}ms 未完成（疑似死循环）");
            return ScriptExecutionResult.Fail(
                $"脚本执行超过 {timeoutMs}ms 且未响应取消（疑似死循环），已放弃执行并隔离该脚本",
                sw.Elapsed.TotalMilliseconds, abandoned: true);
        }

        sw.Stop();
        try
        {
            var result = await runTask.ConfigureAwait(false);
            return ScriptExecutionResult.Ok(result.ReturnValue, sw.Elapsed.TotalMilliseconds, 0);
        }
        catch (OperationCanceledException)
        {
            return ScriptExecutionResult.Fail("脚本执行超时", sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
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
    public void Invalidate(string scriptId)
    {
        _cache.TryRemove(scriptId, out _);
        _quarantined.TryRemove(scriptId, out _);
    }

    /// <summary>清空所有编译缓存</summary>
    public void ClearCache()
    {
        _cache.Clear();
        _quarantined.Clear();
    }

    /// <summary>脚本是否已因未响应超时取消（疑似死循环）被隔离</summary>
    public bool IsQuarantined(string scriptId) => _quarantined.ContainsKey(scriptId);

    /// <summary>缓存中的脚本数量</summary>
    public int CacheCount => _cache.Count;

    /// <summary>获取所有缓存脚本 ID（用于 LoadScripts 时清理失效缓存）</summary>
    public ICollection<string> GetCacheKeys() => _cache.Keys;
}
