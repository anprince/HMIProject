using System.Diagnostics;
using Hmi.Core;

namespace Hmi.PlcBench;

/// <summary>
/// 计数装饰器：包住真实驱动，统计协议请求数与失败点数，并可覆写声明的块读批上限
/// （收益矩阵要对比不同批上限，而引擎的批上限来自驱动能力声明）。
/// <para>
/// 请求数口径：<c>HslDeviceDriver.ReadBatchAsync</c> 对每个 ref 发一次协议请求（块读 ref 算一次），
/// 因此"refs 数 = 协议请求数"；TcpGate 代理另做帧数旁证。
/// </para>
/// </summary>
internal sealed class CountingDriver : IDeviceDriver
{
    private readonly IDeviceDriver _inner;
    private readonly DriverCapabilities _capabilities;

    private long _requestCount;
    private long _batchCalls;
    private long _failedPoints;
    private long _batchTotalTicks;

    public CountingDriver(IDeviceDriver inner, int? maxBlockWords = null, int? maxBlockBits = null)
    {
        _inner = inner;
        var caps = inner.Capabilities;
        _capabilities = caps with
        {
            MaxBlockReadWords = maxBlockWords ?? caps.MaxBlockReadWords,
            MaxBlockReadBits = maxBlockBits ?? caps.MaxBlockReadBits
        };
    }

    /// <summary>协议请求数（累计）</summary>
    public long RequestCount => Interlocked.Read(ref _requestCount);

    /// <summary>ReadBatchAsync 调用次数（= 轮询轮次）</summary>
    public long BatchCalls => Interlocked.Read(ref _batchCalls);

    /// <summary>返回非 Good 的点数（累计）</summary>
    public long FailedPoints => Interlocked.Read(ref _failedPoints);

    /// <summary>驱动侧读取累计耗时（ms）——不含引擎调度/发布，能直接反映请求数下降带来的收益</summary>
    public double BatchTotalMs => Interlocked.Read(ref _batchTotalTicks) * 1000.0 / Stopwatch.Frequency;

    public void ResetCounters()
    {
        Interlocked.Exchange(ref _requestCount, 0);
        Interlocked.Exchange(ref _batchCalls, 0);
        Interlocked.Exchange(ref _failedPoints, 0);
        Interlocked.Exchange(ref _batchTotalTicks, 0);
    }

    public string DriverId => _inner.DriverId;
    public bool IsConnected => _inner.IsConnected;
    public string? LastError => _inner.LastError;
    public DriverCapabilities Capabilities => _capabilities;

    public Task ConnectAsync(CancellationToken ct = default) => _inner.ConnectAsync(ct);

    public Task DisconnectAsync() => _inner.DisconnectAsync();

    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
        => _inner.ReadAsync(address, type, ct);

    public async Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var results = await _inner.ReadBatchAsync(refs, ct).ConfigureAwait(false);
        sw.Stop();

        // 请求数、耗时与失败点数的累加都发生在驱动返回之后：未返回的请求不计入本轮统计
        Interlocked.Add(ref _requestCount, refs.Length);
        Interlocked.Increment(ref _batchCalls);
        Interlocked.Add(ref _batchTotalTicks, sw.ElapsedTicks);

        long failed = 0;
        foreach (var r in results)
        {
            if (r.Quality != Quality.Good)
                failed++;
        }
        if (failed > 0)
            Interlocked.Add(ref _failedPoints, failed);

        return results;
    }

    public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
        => _inner.WriteAsync(address, value, type, ct);

    public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
        => _inner.WriteBatchAsync(refs, values, ct);
}
