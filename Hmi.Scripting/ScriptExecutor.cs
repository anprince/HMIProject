using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Scripting;

/// <summary>
/// 脚本执行器——订阅 PollEngine 的 Channel&lt;BatchUpdate&gt;，
/// 对标 AlarmEvaluator 模式，在后台循环中消费 Tag 更新事件并触发匹配的脚本。
/// 同时支持外部直接调用（画面生命周期、控件事件等）。
/// </summary>
public sealed class ScriptExecutor
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly ChannelReader<BatchUpdate> _reader;
    private readonly IScriptEngine _engine;
    private IScriptHost _host;
    private readonly CSharpScriptEngine? _cachedEngine; // 预编译用
    private readonly int _executionTimeoutMs;

    private IReadOnlyList<ScriptDef> _scripts = Array.Empty<ScriptDef>();

    /// <summary>TagId → 关联的脚本列表（用于 OnTagChange 快速匹配）</summary>
    private Dictionary<string, List<ScriptDef>> _tagScriptIndex = new();

    private CancellationTokenSource? _cts;

    public ScriptExecutor(
        ChannelReader<BatchUpdate> reader,
        IScriptEngine engine,
        IScriptHost host,
        int executionTimeoutMs = 5000)
    {
        _reader = reader;
        _engine = engine;
        _host = host;
        _cachedEngine = engine as CSharpScriptEngine;
        _executionTimeoutMs = executionTimeoutMs;
    }

    /// <summary>更新 Host 上下文（工程加载后由 MainWindow 调用，注入真实 TagCache/DeviceManager/导航能力）</summary>
    public void SetHost(IScriptHost host) => _host = host;

    /// <summary>加载/热更新脚本定义列表，同时预编译所有启用的脚本</summary>
    /// <param name="scripts">脚本定义列表</param>
    /// <param name="projectDirectory">工程目录（用于解析相对路径引用和约定目录自动发现）</param>
    /// <param name="scriptReferences">工程级脚本引用 DLL 路径</param>
    /// <param name="tags">工程 Tag 定义列表（用于 Tags 静态类生成和类型感知）</param>
    public void LoadScripts(
        IReadOnlyList<ScriptDef> scripts,
        string? projectDirectory = null,
        List<string>? scriptReferences = null,
        IReadOnlyList<Tag>? tags = null)
    {
        _scripts = scripts;

        // 构建 TagId → 脚本索引
        _tagScriptIndex = scripts
            .Where(s => s.Enabled && s.TriggerType == ScriptTriggerType.OnTagChange && !string.IsNullOrEmpty(s.TriggerCondition))
            .GroupBy(s => s.TriggerCondition!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 解析并注入外部 DLL 引用路径到引擎
        if (_cachedEngine != null)
        {
            var refs = ScriptReferenceResolver.MergeReferencePaths(scriptReferences, projectDirectory);
            _cachedEngine.SetExternalReferences(refs);

            // 设置 Tags 定义（用于 Tags 静态类生成和类型感知）
            _cachedEngine.SetTags(tags);

            // 预编译所有启用的脚本
            int compiled = 0, failed = 0;
            foreach (var script in scripts.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.ScriptBody)))
            {
                var result = _cachedEngine.Compile(script.Id, script.ScriptBody);
                if (result.Success) compiled++;
                else
                {
                    failed++;
                    Logger.Warn("Script [{Id}] compile failed: {Errors}",
                        script.Id, string.Join("; ", result.Errors));
                }
            }
            Logger.Info("ScriptExecutor loaded {Total} scripts: {Compiled} compiled, {Failed} failed, {OnTagChange} tag-triggered",
                scripts.Count, compiled, failed, _tagScriptIndex.Count);

            // Prune cache: remove scripts no longer in the list
            var activeIds = scripts.Select(s => s.Id).ToHashSet();
            foreach (var key in _cachedEngine.GetCacheKeys().Where(k => !activeIds.Contains(k)).ToList())
                _cachedEngine.Invalidate(key);
        }
        else
        {
            Logger.Info("ScriptExecutor loaded {Total} scripts, {OnTagChange} tag-triggered",
                scripts.Count, _tagScriptIndex.Count);
        }
    }

    /// <summary>启动后台事件消费循环</summary>
    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = ProcessLoopAsync(_cts.Token);
        Logger.Info("ScriptExecutor started with {Count} tag-triggered scripts", _tagScriptIndex.Count);
    }

    /// <summary>停止消费循环</summary>
    public void Stop()
    {
        _cts?.Cancel();
        Logger.Info("ScriptExecutor stopped");
    }

    private async Task ProcessLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var update in _reader.ReadAllAsync(ct))
            {
                if (!_tagScriptIndex.TryGetValue(update.TagId, out var scripts)) continue;

                foreach (var script in scripts)
                {
                    await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "ScriptExecutor process loop error");
        }
    }

    /// <summary>
    /// 直接按触发器类型执行匹配的脚本（供外部调用：画面生命周期 / 控件事件）。
    /// </summary>
    public async Task ExecuteTriggerAsync(ScriptTriggerType triggerType, string? condition, CancellationToken ct = default)
    {
        var matchedScripts = _scripts
            .Where(s => s.Enabled && s.TriggerType == triggerType &&
                        string.Equals(s.TriggerCondition ?? "", condition ?? "", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var script in matchedScripts)
        {
            await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
        }
    }

    /// <summary>执行"无触发条件"的全局脚本（如 OnProjectLoad / OnProjectUnload）</summary>
    public async Task ExecuteGlobalTriggerAsync(ScriptTriggerType triggerType, CancellationToken ct = default)
    {
        var matchedScripts = _scripts
            .Where(s => s.Enabled && s.TriggerType == triggerType)
            .ToList();

        foreach (var script in matchedScripts)
        {
            await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
        }
    }

    private async Task ExecuteWithTimeoutAsync(ScriptDef script, CancellationToken ct)
    {
        var timeoutMs = script.TimeoutMs > 0 ? script.TimeoutMs : _executionTimeoutMs;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await _engine.ExecuteAsync(script.Id, _host, cts.Token).ConfigureAwait(false);
            sw.Stop();

            if (!result.Success)
            {
                Logger.Warn("Script [{Id}] {Name} execution failed ({Elapsed:F1}ms): {Error}",
                    script.Id, script.Name, sw.Elapsed.TotalMilliseconds, result.Error);
            }
            else if (sw.Elapsed.TotalMilliseconds > 100)
            {
                Logger.Info("Script [{Id}] {Name} executed in {Elapsed:F1}ms",
                    script.Id, script.Name, sw.Elapsed.TotalMilliseconds);
            }
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            Logger.Warn("Script [{Id}] {Name} timed out after {Elapsed:F1}ms (limit {Limit}ms)",
                script.Id, script.Name, sw.Elapsed.TotalMilliseconds, timeoutMs);
        }
        catch (Exception ex)
        {
            sw.Stop();
            Logger.Error(ex, "Script [{Id}] {Name} unexpected error", script.Id, script.Name);
        }
    }
}
