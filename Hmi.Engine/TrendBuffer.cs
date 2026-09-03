using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>趋势缓冲状态——记录环形缓冲和写入位置</summary>
internal sealed class TrendBufferState
{
    public double[] Buffer;
    public long WriteCount;        // 累计写入次数（不取模，用于计算差量范围）
    public long LastFlushedCount;  // 上次刷盘时的 WriteCount

    public TrendBufferState(int capacity)
    {
        Buffer = new double[capacity];
    }
}

/// <summary>趋势数据缓冲——订阅 Channel&lt;BatchUpdate&gt;，内存环形缓冲 + 定时批量落盘</summary>
public sealed class TrendBuffer
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly ChannelReader<BatchUpdate> _reader;
    private readonly ConcurrentDictionary<string, TrendBufferState> _states = new();
    private readonly HashSet<string> _trackedTags = new();
    private readonly int _capacity;
    private CancellationTokenSource? _cts;
    private readonly IDataRecordRepository? _repository;

    public TrendBuffer(ChannelReader<BatchUpdate> reader, int capacity = 3600, IDataRecordRepository? repository = null)
    {
        _reader = reader;
        _capacity = capacity;
        _repository = repository;
    }

    /// <summary>配置需要追踪的变量列表</summary>
    public void Configure(IEnumerable<string> tagNames)
    {
        _trackedTags.Clear();
        foreach (var t in tagNames)
            _trackedTags.Add(t);
    }

    /// <summary>启动后台消费循环 + 刷盘循环</summary>
    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = ProcessLoopAsync(_cts.Token);
        if (_repository != null)
            _ = FlushLoopAsync(_cts.Token);
        Logger.Info("TrendBuffer started, tracking {Count} tags, persist={Persist}", _trackedTags.Count, _repository != null);
    }

    /// <summary>停止消费循环</summary>
    public void Stop()
    {
        _cts?.Cancel();
        Logger.Info("TrendBuffer stopped");
    }

    private async Task ProcessLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var update in _reader.ReadAllAsync(ct))
            {
                if (_trackedTags.Count > 0 && !_trackedTags.Contains(update.TagId))
                    continue;
                if (update.Quality != Quality.Good) continue;

                AddInternal(update.TagId, update.TransformedValue);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "TrendBuffer process loop error");
        }
    }

    /// <summary>后台刷盘循环：每 5 秒批量写入 SqlSugar</summary>
    private async Task FlushLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await FlushToRepositoryAsync();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error(ex, "FlushLoopAsync error");
        }
    }

    /// <summary>将自上次刷盘以来的新数据批量写入存储</summary>
    internal async Task FlushToRepositoryAsync()
    {
        if (_repository == null) return;

        var records = new List<SampleRecord>();
        var nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var (tagName, state) in _states)
        {
            var lastFlushed = Volatile.Read(ref state.LastFlushedCount);
            var current = Volatile.Read(ref state.WriteCount);
            if (current <= lastFlushed) continue;

            // B17: 快照 WriteCount 并拷贝 Buffer，防止 Flush 期间 AddInternal 并发写入同一槽
            int newCount = (int)Math.Min(current - lastFlushed, _capacity);
            var bufferSnapshot = new double[_capacity];
            Array.Copy(state.Buffer, 0, bufferSnapshot, 0, _capacity);
            Volatile.Write(ref state.LastFlushedCount, current);

            for (int i = 0; i < newCount; i++)
            {
                int pos = (int)((lastFlushed + i) % _capacity);
                records.Add(new SampleRecord
                {
                    Tag = tagName,
                    Value = bufferSnapshot[pos],
                    Ts = nowTs - (newCount - 1 - i) * 0.1, // 近似时间戳回填
                    Quality = 0
                });
            }
        }

        if (records.Count > 0)
        {
            try
            {
                await _repository.InsertSamplesAsync(records, CancellationToken.None);
                Logger.Debug("Flushed {Count} samples to storage", records.Count);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to flush {Count} samples", records.Count);
                // 丢弃失败的批，避免重复写入旧数据；下次从最新位置开始
                foreach (var state in _states.Values)
                    Volatile.Write(ref state.LastFlushedCount, state.WriteCount);
            }
        }
    }

    private void AddInternal(string tagName, double value)
    {
        var state = _states.GetOrAdd(tagName, _ => new TrendBufferState(_capacity));
        var pos = Interlocked.Increment(ref state.WriteCount) - 1;
        state.Buffer[pos % _capacity] = value;
    }

    /// <summary>手动添加采样（兼容旧 API）</summary>
    public void Add(string tagName, double value)
        => AddInternal(tagName, value);

    /// <summary>查询历史趋势数据——从 SqlSugar 读取历史区间</summary>
    public async Task<List<SampleRecord>> QueryHistoryAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
    {
        if (_repository == null) return new List<SampleRecord>();
        return await _repository.QuerySamplesAsync(tagName, from, to, ct);
    }

    public IEnumerable<(string Tag, double[] Values)> Snapshot()
    {
        foreach (var (tag, state) in _states)
        {
            var result = new double[_capacity];
            Array.Copy(state.Buffer, 0, result, 0, _capacity);
            yield return (tag, result);
        }
    }

    public double[] Get(string tagName)
    {
        if (_states.TryGetValue(tagName, out var state))
            return state.Buffer;
        return Array.Empty<double>();
    }

    /// <summary>获取已追踪的变量名列表</summary>
    public IReadOnlyCollection<string> TrackedTags => _trackedTags;
}
