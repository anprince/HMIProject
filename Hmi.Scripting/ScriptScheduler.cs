using Hmi.Core;
using NLog;

namespace Hmi.Scripting;

/// <summary>
/// 定时脚本调度器——为 OnTimer 类型脚本提供独立的 PeriodicTimer 循环。
/// 不受 PollEngine 轮询频率影响，可配置任意间隔。
/// </summary>
public sealed class ScriptScheduler
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly IScriptEngine _engine;
    private IScriptHost _host;
    private readonly int _executionTimeoutMs;

    private readonly Dictionary<string, (PeriodicTimer Timer, CancellationTokenSource Cts)> _timers = new();
    private IReadOnlyList<ScriptDef> _scripts = Array.Empty<ScriptDef>();

    public ScriptScheduler(IScriptEngine engine, IScriptHost host, int executionTimeoutMs = 5000)
    {
        _engine = engine;
        _host = host;
        _executionTimeoutMs = executionTimeoutMs;
    }

    /// <summary>更新 Host 上下文</summary>
    public void SetHost(IScriptHost host) => _host = host;

    /// <summary>加载定时脚本并启动调度</summary>
    public void LoadAndStart(IReadOnlyList<ScriptDef> scripts)
    {
        StopAll();
        _scripts = scripts;

        var timerScripts = scripts
            .Where(s => s.Enabled && s.TriggerType == ScriptTriggerType.OnTimer &&
                        !string.IsNullOrEmpty(s.TriggerCondition) &&
                        int.TryParse(s.TriggerCondition, out _))
            .ToList();

        foreach (var script in timerScripts)
        {
            var periodMs = int.Parse(script.TriggerCondition!);
            if (periodMs <= 0) continue;

            var cts = new CancellationTokenSource();
            var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(periodMs));
            _timers[script.Id] = (timer, cts);
            _ = RunLoopAsync(script, timer, periodMs, cts.Token);
        }

        Logger.Info("ScriptScheduler started {Count} timer scripts", _timers.Count);
    }

    private async Task RunLoopAsync(ScriptDef script, PeriodicTimer timer, int periodMs, CancellationToken ct)
    {
        var timeoutMs = script.TimeoutMs > 0 ? script.TimeoutMs : _executionTimeoutMs;
        var quarantineLogged = false;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                // 超时由引擎内部强制；未响应取消的死循环会被引擎放弃并隔离，此后跳过执行
                if (_engine.IsQuarantined(script.Id))
                {
                    if (!quarantineLogged)
                    {
                        quarantineLogged = true;
                        Logger.Error("Timer script [{Id}] {Name} 已被隔离（疑似死循环）——重新编译/重新加载工程前跳过执行",
                            script.Id, script.Name);
                    }
                    continue;
                }

                try
                {
                    var result = await _engine.ExecuteAsync(script.Id, _host, ct, timeoutMs).ConfigureAwait(false);
                    if (!result.Success)
                    {
                        if (result.Abandoned)
                        {
                            Logger.Error("Timer script [{Id}] {Name} 已放弃执行并隔离（{Period}ms 周期）：{Error}",
                                script.Id, script.Name, periodMs, result.Error);
                        }
                        else
                        {
                            Logger.Warn("Timer script [{Id}] {Name} execution failed: {Error}",
                                script.Id, script.Name, result.Error);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    Logger.Warn("Timer script [{Id}] {Name} timed out ({Period}ms cycle)", script.Id, script.Name, periodMs);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Timer script [{Id}] {Name} error", script.Id, script.Name);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            timer.Dispose();
        }
    }

    /// <summary>停止所有定时脚本</summary>
    public void StopAll()
    {
        foreach (var (_, (_, cts)) in _timers)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        _timers.Clear();
    }
}
