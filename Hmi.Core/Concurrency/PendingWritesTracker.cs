namespace Hmi.Core;

/// <summary>
/// 在途写入跟踪器。
/// <para>
/// 报警落库、审计日志等写入都是 fire-and-forget（调用方不 await），进程退出时
/// <c>Application.Shutdown()</c> 会直接掐断尚未完成的写入。本跟踪器记录"已经开始、尚未结束"的写入数量，
/// 供退出流程在关闭前调用 <see cref="DrainAsync"/> 等待收尾。
/// </para>
/// <para>失败/取消的写入同样出账，否则退出流程只能等到超时。</para>
/// </summary>
public sealed class PendingWritesTracker
{
    private readonly object _lock = new();
    private int _inFlight;
    private TaskCompletionSource<bool>? _drained;

    /// <summary>当前在途写入数</summary>
    public int InFlight
    {
        get { lock (_lock) return _inFlight; }
    }

    /// <summary>登记一个在途写入任务（任务结束自动出账，异常在此被观察，不再上抛）</summary>
    public void Track(Task task)
    {
        Begin();
        _ = ObserveAsync(task);
    }

    /// <summary>登记一次在途写入；用返回对象 Dispose 结束登记（适合方法体内 using）</summary>
    public IDisposable BeginScope()
    {
        Begin();
        return new Scope(this);
    }

    /// <summary>等待所有在途写入结束；超时返回 false（调用方据此放弃等待并继续退出）</summary>
    public async Task<bool> DrainAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        Task drained;
        lock (_lock)
        {
            if (_inFlight == 0) return true;
            _drained ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            drained = _drained.Task;
        }

        try
        {
            await drained.WaitAsync(timeout, ct).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void Begin()
    {
        lock (_lock)
        {
            _inFlight++;
            _drained = null; // 有新的在途写入：上一轮等待已完成，需要重新计数
        }
    }

    private void End()
    {
        lock (_lock)
        {
            _inFlight--;
            if (_inFlight <= 0)
            {
                _inFlight = 0;
                _drained?.TrySetResult(true);
            }
        }
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch { /* 写入失败由写入方自己记录；此处只负责出账 */ }
        finally { End(); }
    }

    private sealed class Scope(PendingWritesTracker owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner.End();
        }
    }
}
