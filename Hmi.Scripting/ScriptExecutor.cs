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

    /// <summary>
    /// 脚本联动级联深度上限：脚本写入产生的更新每经过一次脚本执行深度 +1，
    /// 达到上限的更新不再触发 OnTagChange 脚本——两个/多个脚本互写触发变量的 ping-pong 循环到此为止。
    /// 来自轮询/操作员的更新深度为 0，不受影响。
    /// </summary>
    public const int MaxCascadeDepth = 4;

    private readonly ChannelReader<BatchUpdate> _reader;
    private readonly IScriptEngine _engine;
    private IScriptHost _host;
    private readonly CSharpScriptEngine? _cachedEngine; // 预编译用
    private readonly int _executionTimeoutMs;

    private IReadOnlyList<ScriptDef> _scripts = Array.Empty<ScriptDef>();

    /// <summary>TagId → 关联的脚本列表（用于 OnTagChange 快速匹配）</summary>
    private Dictionary<string, List<ScriptDef>> _tagScriptIndex = new();

    /// <summary>TagId → 上次触发脚本时的 (Raw, Quality)。轮询每个周期都会发布全部变量，
    /// 只有值或质量真正变化才触发（OnTagChange 语义）。仅消费循环线程访问。</summary>
    private readonly Dictionary<string, (object? Raw, Quality Quality)> _lastTriggerValues = new();

    /// <summary>已记录过"跳过隔离脚本"日志的脚本（每个加载周期一次，避免日志风暴）。多个工作队列并发访问。</summary>
    private readonly ConcurrentDictionary<string, byte> _quarantineSkipLogged = new();

    /// <summary>TagId → 上次级联熔断日志时刻（限频 10s）。仅消费循环线程访问。</summary>
    private readonly Dictionary<string, DateTime> _depthGateLogAt = new();

    /// <summary>ScriptId → 独立执行队列。每个 OnTagChange 脚本一个串行工作循环：
    /// 慢脚本只堵自己的队列，不影响其他脚本（消除队头阻塞）。</summary>
    private readonly Dictionary<string, ScriptWorker> _workers = new();

    /// <summary>LoadScripts 启动的后台预编译任务（编译移出调用线程，Start 前应等待完成）</summary>
    private Task _compileTask = Task.CompletedTask;

    private CancellationTokenSource? _cts;

    /// <summary>单个脚本的独立执行队列与工作循环</summary>
    private sealed class ScriptWorker
    {
        public required Channel<BatchUpdate> Queue { get; init; }
        public required CancellationTokenSource Cts { get; init; }
        public Task? LoopTask { get; set; }
    }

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

        // 重新加载后首条更新视为变化（脚本逻辑可能已改变），避免依赖上一代的旧基线
        _lastTriggerValues.Clear();
        _quarantineSkipLogged.Clear();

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

            // 预编译移出调用线程（Roslyn 编译是 CPU 密集操作，脚本多时同步编译会卡 UI 数秒）：
            // LoadScripts 立即返回，Start 前用 WhenScriptsCompiledAsync() 等待编译完成
            var engine = _cachedEngine;
            var toCompile = scripts
                .Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.ScriptBody))
                .ToList();
            var loadedScripts = scripts;

            _compileTask = Task.Run(() =>
            {
                int compiled = 0, failed = 0;
                foreach (var script in toCompile)
                {
                    var result = engine.Compile(script.Id, script.ScriptBody);
                    if (result.Success) compiled++;
                    else
                    {
                        failed++;
                        Logger.Warn("Script [{Id}] compile failed: {Errors}",
                            script.Id, string.Join("; ", result.Errors));
                    }
                }

                // Prune cache: remove scripts no longer in the list
                var activeIds = loadedScripts.Select(s => s.Id).ToHashSet();
                foreach (var key in engine.GetCacheKeys().Where(k => !activeIds.Contains(k)).ToList())
                    engine.Invalidate(key);

                Logger.Info("ScriptExecutor loaded {Total} scripts: {Compiled} compiled, {Failed} failed, {OnTagChange} tag-triggered",
                    loadedScripts.Count, compiled, failed, _tagScriptIndex.Count);
            });
        }
        else
        {
            _compileTask = Task.CompletedTask;
            Logger.Info("ScriptExecutor loaded {Total} scripts, {OnTagChange} tag-triggered",
                scripts.Count, _tagScriptIndex.Count);
        }
    }

    /// <summary>等待 LoadScripts 启动的后台预编译完成（未加载或已加载完则立即返回）</summary>
    public Task WhenScriptsCompiledAsync() => _compileTask;

    /// <summary>启动后台事件消费循环与各脚本的独立工作队列。幂等：重复调用会先停掉旧循环。</summary>
    public void Start()
    {
        Stop();

        _cts = new CancellationTokenSource();
        _ = ProcessLoopAsync(_cts.Token);

        // 每个被 OnTagChange 触发的脚本一个独立串行队列（脚本按 TriggerCondition 唯一分组，不会重复建队）
        foreach (var script in _tagScriptIndex.Values.SelectMany(v => v))
        {
            var queue = Channel.CreateBounded<BatchUpdate>(new BoundedChannelOptions(64)
            {
                FullMode = BoundedChannelFullMode.DropOldest, // 拥塞时丢旧保新：脚本语义是读当前值，不是逐条回放
                SingleReader = true,
                SingleWriter = true,
            });
            var worker = new ScriptWorker
            {
                Queue = queue,
                Cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token),
            };
            worker.LoopTask = WorkerLoopAsync(script, queue, worker.Cts.Token);
            _workers[script.Id] = worker;
        }

        Logger.Info("ScriptExecutor started with {Count} tag-triggered scripts", _tagScriptIndex.Count);
    }

    /// <summary>停止消费循环与所有工作队列（幂等：未启动时调用为无操作）</summary>
    public void Stop()
    {
        var hadLoops = _workers.Count > 0 || _cts != null;

        foreach (var worker in _workers.Values)
        {
            try { worker.Cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        _workers.Clear();

        if (_cts != null)
        {
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }

        if (hadLoops)
            Logger.Info("ScriptExecutor stopped");
    }

    private async Task ProcessLoopAsync(CancellationToken ct)
    {
        try
        {
            // 预编译是后台任务（LoadScripts 返回时未必完成）：消费循环等编译就绪再开始处理，
            // 否则调用方忘记等待时首拍更新会全部命中"脚本未编译"被丢掉
            await _compileTask;

            await foreach (var update in _reader.ReadAllAsync(ct))
            {
                if (!_tagScriptIndex.TryGetValue(update.TagId, out var scripts)) continue;

                // OnTagChange 语义：轮询每周期发布全部变量，值与质量都未变不触发
                if (!TrackValueChange(update)) continue;

                // 级联熔断：脚本写入的更新达到深度上限不再触发脚本，阻断联动循环
                if (update.ScriptCascadeDepth >= MaxCascadeDepth)
                {
                    LogDepthGateThrottled(update.TagId);
                    continue;
                }

                // 派发到各脚本的独立队列（TryWrite + DropOldest 永不阻塞消费循环，
                // 慢脚本只积压自己的队列，不再拖累其他脚本）
                foreach (var script in scripts)
                {
                    if (_workers.TryGetValue(script.Id, out var worker))
                        worker.Queue.Writer.TryWrite(update);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "ScriptExecutor process loop error");
        }
    }

    /// <summary>单个脚本的串行执行循环：同脚本严格按序，跨脚本并行。</summary>
    private async Task WorkerLoopAsync(ScriptDef script, Channel<BatchUpdate> queue, CancellationToken ct)
    {
        try
        {
            await foreach (var update in queue.Reader.ReadAllAsync(ct))
            {
                // 脚本内通过 ScriptContext 写入的更新会带上当前深度（+1），供级联判定
                ScriptCascade.Depth.Value = update.ScriptCascadeDepth + 1;
                try
                {
                    if (!SkipIfQuarantined(script))
                        await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
                }
                finally
                {
                    ScriptCascade.Depth.Value = 0;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "Script worker loop error [{Id}] {Name}", script.Id, script.Name);
        }
    }

    /// <summary>
    /// 直接按触发器类型执行匹配的脚本（供外部调用：画面生命周期 / 控件事件）。
    /// </summary>
    public async Task ExecuteTriggerAsync(ScriptTriggerType triggerType, string? condition, CancellationToken ct = default)
    {
        await _compileTask; // 同上：等后台预编译就绪

        var matchedScripts = _scripts
            .Where(s => s.Enabled && s.TriggerType == triggerType &&
                        string.Equals(s.TriggerCondition ?? "", condition ?? "", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 外部触发属于"事件源"（相当于深度 0 的自然更新），脚本写入按深度 1 起算
        ScriptCascade.Depth.Value = 1;
        try
        {
            foreach (var script in matchedScripts)
            {
                if (SkipIfQuarantined(script)) continue;
                await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            ScriptCascade.Depth.Value = 0;
        }
    }

    /// <summary>执行"无触发条件"的全局脚本（如 OnProjectLoad / OnProjectUnload）</summary>
    public async Task ExecuteGlobalTriggerAsync(ScriptTriggerType triggerType, CancellationToken ct = default)
    {
        await _compileTask; // 同上：等后台预编译就绪

        var matchedScripts = _scripts
            .Where(s => s.Enabled && s.TriggerType == triggerType)
            .ToList();

        ScriptCascade.Depth.Value = 1;
        try
        {
            foreach (var script in matchedScripts)
            {
                if (SkipIfQuarantined(script)) continue;
                await ExecuteWithTimeoutAsync(script, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            ScriptCascade.Depth.Value = 0;
        }
    }

    /// <summary>
    /// 脚本运行状态快照：脚本定义 + 引擎累计指标 + 隔离状态。
    /// 供 Runtime 的 MCP script_status 工具与未来监控面板查询。
    /// </summary>
    public IReadOnlyList<ScriptStatusEntry> GetMetricsSnapshot()
    {
        var metrics = _cachedEngine?.Metrics;
        var snapshot = metrics?.Snapshot();
        var list = new List<ScriptStatusEntry>(_scripts.Count);

        foreach (var s in _scripts)
        {
            ScriptRunStats? stats = null;
            snapshot?.TryGetValue(s.Id, out stats);
            var executed = stats != null && Interlocked.Read(ref stats.Executions) > 0;

            list.Add(new ScriptStatusEntry(
                s.Id, s.Name, s.TriggerType, s.TriggerCondition, s.Enabled,
                Quarantined: _engine.IsQuarantined(s.Id),
                Executions: stats?.Executions ?? 0,
                Failures: stats?.Failures ?? 0,
                Abandoned: stats?.Abandoned ?? 0,
                AvgExecutionMs: executed
                    ? (double)Interlocked.Read(ref stats!.TotalExecutionMs) / Interlocked.Read(ref stats.Executions)
                    : 0,
                LastExecutedAtUtc: ToUtc(stats?.LastExecutedAtUtcTicks),
                LastError: stats?.LastError,
                LastErrorAtUtc: ToUtc(stats?.LastErrorAtUtcTicks)));
        }
        return list;

        static DateTime? ToUtc(long? ticks)
            => ticks is > 0 ? new DateTime(ticks.Value, DateTimeKind.Utc) : null;
    }

    /// <summary>记录更新值并判断与上次触发相比是否变化（值或质量）。首次出现视为变化。</summary>
    private bool TrackValueChange(in BatchUpdate update)
    {
        var changed = !_lastTriggerValues.TryGetValue(update.TagId, out var prev)
            || prev.Quality != update.Quality
            || !ValuesEqual(prev.Raw, update.Raw);
        _lastTriggerValues[update.TagId] = (update.Raw, update.Quality);
        return changed;
    }

    private static bool ValuesEqual(object? a, object? b)
    {
        // Raw 类型数组（DataType.Raw）按内容比较，否则引用不等会每周期都触发
        if (a is byte[] ba && b is byte[] bb)
            return ba.AsSpan().SequenceEqual(bb);
        return Equals(a, b);
    }

    private bool SkipIfQuarantined(ScriptDef script)
    {
        if (!_engine.IsQuarantined(script.Id)) return false;
        if (_quarantineSkipLogged.TryAdd(script.Id, 1))
            Logger.Warn("Script [{Id}] {Name} 已被隔离（疑似死循环）——重新编译/重新加载工程前跳过执行",
                script.Id, script.Name);
        return true;
    }

    private void LogDepthGateThrottled(string tagId)
    {
        var now = DateTime.UtcNow;
        if (_depthGateLogAt.TryGetValue(tagId, out var last) && (now - last).TotalSeconds < 10) return;
        _depthGateLogAt[tagId] = now;
        Logger.Warn("Tag {TagId} 的脚本级联深度已达上限 {Max}——本次更新不再触发脚本（疑似脚本联动循环）",
            tagId, MaxCascadeDepth);
    }

    private async Task ExecuteWithTimeoutAsync(ScriptDef script, CancellationToken ct)
    {
        var timeoutMs = script.TimeoutMs > 0 ? script.TimeoutMs : _executionTimeoutMs;
        var sw = Stopwatch.StartNew();
        try
        {
            // 超时由引擎内部强制：超时未完成（无论死循环还是长 await）都会被引擎放弃并隔离（result.Abandoned）；
            // 外部 ct 触发（停机）走"被取消"路径，不隔离
            var result = await _engine.ExecuteAsync(script.Id, _host, ct, timeoutMs).ConfigureAwait(false);
            sw.Stop();

            if (!result.Success)
            {
                if (result.Abandoned)
                {
                    Logger.Error("Script [{Id}] {Name} 已放弃执行并隔离（{Elapsed:F1}ms）：{Error}",
                        script.Id, script.Name, sw.Elapsed.TotalMilliseconds, result.Error);
                }
                else
                {
                    Logger.Warn("Script [{Id}] {Name} execution failed ({Elapsed:F1}ms): {Error}",
                        script.Id, script.Name, sw.Elapsed.TotalMilliseconds, result.Error);
                }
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
