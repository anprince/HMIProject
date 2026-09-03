using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>性能快照——供 UI 定时采样</summary>
public sealed class PerfSnapshot
{
    public DateTime Timestamp { get; set; }
    public int ScanRateHz { get; set; }
    public int TotalTags { get; set; }
    public int UpdateCount { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public double SuccessRate => TotalTags > 0 ? (double)SuccessCount / TotalTags * 100 : 100;
    public double AvgLatencyMs { get; set; }
    public long MemoryMB { get; set; }
    public int QueueLength { get; set; }
    public double FrameRate { get; set; }
}

/// <summary>性能监控——采样通信/内存/扫描频率指标（M4-1）</summary>
public sealed class PerformanceMonitor
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly ChannelReader<BatchUpdate> _reader;
    private readonly Process _process;
    private CancellationTokenSource? _cts;

    private int _updateCount;
    private int _successCount;
    private int _failureCount;
    private int _scanTickCount;
    private double _totalLatencyMs;
    private int _latencySampleCount;

    public PerfSnapshot Snapshot { get; private set; } = new();

    public PerformanceMonitor(ChannelReader<BatchUpdate> reader)
    {
        _reader = reader;
        _process = Process.GetCurrentProcess();
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_cts.Token));
        _ = Task.Run(() => CollectStatsLoop(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void SetFrameRate(double fps) => Snapshot.FrameRate = fps;

    private async Task RunAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(1000, ct);
            _process.Refresh();

            var elapsed = sw.Elapsed.TotalSeconds;
            var snap = new PerfSnapshot
            {
                Timestamp = DateTime.Now,
                ScanRateHz = (int)(_scanTickCount / Math.Max(elapsed, 0.001)),
                TotalTags = Snapshot.TotalTags,
                UpdateCount = Interlocked.Exchange(ref _updateCount, 0),
                SuccessCount = Interlocked.Exchange(ref _successCount, 0),
                FailureCount = Interlocked.Exchange(ref _failureCount, 0),
                AvgLatencyMs = _latencySampleCount > 0 ? _totalLatencyMs / _latencySampleCount : 0,
                MemoryMB = _process.WorkingSet64 / 1024 / 1024,
                QueueLength = 0 // ChannelReader doesn't expose count easily
            };

            Interlocked.Exchange(ref _scanTickCount, 0);
            Interlocked.Exchange(ref _totalLatencyMs, 0);
            Interlocked.Exchange(ref _latencySampleCount, 0);

            Snapshot = snap;
            sw.Restart();
        }
    }

    private async Task CollectStatsLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var update = await _reader.ReadAsync(ct);
                Interlocked.Increment(ref _scanTickCount);
                Interlocked.Increment(ref _updateCount);

                if (update.Quality == Quality.Good)
                    Interlocked.Increment(ref _successCount);
                else
                    Interlocked.Increment(ref _failureCount);

                // Track latency (approximate via timestamp difference)
                var latencyMs = (DateTime.UtcNow - update.Timestamp).TotalMilliseconds;
                InterlockedAdd(ref _totalLatencyMs, latencyMs);
                Interlocked.Increment(ref _latencySampleCount);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Logger.Debug(ex, "Perf stats read error"); }
        }
    }

    // Thread-safe double addition via CompareExchange loop
    private static void InterlockedAdd(ref double location, double value)
    {
        double original, result;
        do
        {
            original = location;
            result = original + value;
        }
        while (Interlocked.CompareExchange(ref location, result, original) != original);
    }

    public void SetTotalTags(int count) => Snapshot.TotalTags = count;
}
