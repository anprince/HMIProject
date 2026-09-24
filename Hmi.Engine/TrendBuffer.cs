using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>趋势缓冲状态——记录环形缓冲和写入位置</summary>
internal sealed class TrendBufferState
{
    public double[] Buffer;
    /// <summary>与 Buffer 同槽索引：采样真实时刻（Unix 毫秒）</summary>
    public long[] TimestampsMs;
    public long WriteCount;        // 累计写入次数（不取模，用于计算差量范围）
    public long LastFlushedCount;  // 上次刷盘成功时的 WriteCount

    public TrendBufferState(int capacity)
    {
        Buffer = new double[capacity];
        TimestampsMs = new long[capacity];
    }
}

/// <summary>趋势数据缓冲——订阅 Channel&lt;BatchUpdate&gt;，内存环形缓冲 + 定时批量落盘</summary>
public sealed class TrendBuffer
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly PollEngine? _engine;
    private ChannelReader<BatchUpdate>? _reader;
    private readonly ConcurrentDictionary<string, TrendBufferState> _states = new();

    /// <summary>追踪集合：Configure 时整体替换（不在原集合上增删），消费线程读到的始终是完整快照</summary>
    private volatile HashSet<string> _trackedTags = new(StringComparer.Ordinal);

    private readonly int _capacity;
    private CancellationTokenSource? _cts;
    private readonly IDataRecordRepository? _repository;

    public TrendBuffer(ChannelReader<BatchUpdate> reader, int capacity = 3600, IDataRecordRepository? repository = null)
    {
        _reader = reader;
        _capacity = capacity;
        _repository = repository;
    }

    /// <summary>
    /// 由引擎构造：<b>订阅推迟到 <see cref="Start"/></b>。
    /// 构造期就 Subscribe() 会立刻占用一条消费者通道，而订阅方若从未 Start（当前运行端即是如此），
    /// 该通道无人读取，会随轮询无上限堆积。
    /// </summary>
    public TrendBuffer(PollEngine engine, int capacity = 3600, IDataRecordRepository? repository = null)
    {
        _engine = engine;
        _capacity = capacity;
        _repository = repository;
    }

    /// <summary>
    /// 配置需要追踪的变量列表。
    /// 会同时释放不再追踪的变量状态——每个变量占用 capacity×(8B 值 + 8B 时间戳)，
    /// 只增不删的话，反复换画面/改变量集会按变量数无上限累积内存。
    /// </summary>
    public void Configure(IEnumerable<string> tagNames)
    {
        var tracked = new HashSet<string>(tagNames, StringComparer.Ordinal);
        _trackedTags = tracked; // 整体替换发布，消费线程无需加锁

        foreach (var tagName in _states.Keys)
        {
            if (!tracked.Contains(tagName))
                _states.TryRemove(tagName, out _);
        }
    }

    /// <summary>启动后台消费循环 + 刷盘循环（此时才订阅引擎通道）</summary>
    public void Start()
    {
        if (_cts != null) return; // 防重复启动：两个消费循环共读同一通道会互相抢数据

        _reader ??= _engine?.Subscribe();
        if (_reader == null)
        {
            Logger.Warn("TrendBuffer.Start 缺少数据源（既未传入 ChannelReader，也未传入 PollEngine）");
            return;
        }

        _cts = new CancellationTokenSource();
        _ = ProcessLoopAsync(_reader, _cts.Token);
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

    private async Task ProcessLoopAsync(ChannelReader<BatchUpdate> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var update in reader.ReadAllAsync(ct))
            {
                var tracked = _trackedTags; // 取一次快照：Configure 可能并发替换集合
                if (tracked.Count > 0 && !tracked.Contains(update.TagId))
                    continue;
                if (update.Quality != Quality.Good) continue;

                AddInternal(update.TagId, update.TransformedValue, update.Timestamp);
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

    /// <summary>
    /// 将自上次成功刷盘以来的新数据批量写入存储。
    /// 失败时保留待刷范围等下一轮重试（旧实现把游标直接推到最新，整批数据永久丢失）；
    /// 代价是重复调用不会重复写入——游标只在成功后才推进，且单条 INSERT 在 SQLite 里是原子的。
    /// 注意：若失败持续到环形缓冲覆盖该区间，被覆盖的样本仍会丢失（环形缓冲的固有取舍）。
    /// </summary>
    internal async Task FlushToRepositoryAsync()
    {
        if (_repository == null) return;

        var records = new List<SampleRecord>();
        var flushed = new List<(TrendBufferState State, long SnapshotCount)>();

        foreach (var (tagName, state) in _states)
        {
            var lastFlushed = Volatile.Read(ref state.LastFlushedCount);
            var current = Volatile.Read(ref state.WriteCount);
            if (current <= lastFlushed) continue;

            // B17: 快照 WriteCount 并拷贝 Buffer/时间戳，防止 Flush 期间 AddInternal 并发写入同一槽
            int newCount = (int)Math.Min(current - lastFlushed, _capacity);
            var bufferSnapshot = new double[_capacity];
            var timestampSnapshot = new long[_capacity];
            Array.Copy(state.Buffer, 0, bufferSnapshot, 0, _capacity);
            Array.Copy(state.TimestampsMs, 0, timestampSnapshot, 0, _capacity);

            for (int i = 0; i < newCount; i++)
            {
                int pos = (int)((lastFlushed + i) % _capacity);
                records.Add(new SampleRecord
                {
                    Tag = tagName,
                    Value = bufferSnapshot[pos],
                    Ts = timestampSnapshot[pos] / 1000.0, // 采样真实时刻（Unix 秒）
                    Quality = 0
                });
            }

            flushed.Add((state, current));
        }

        if (records.Count == 0) return;

        try
        {
            await _repository.InsertSamplesAsync(records, CancellationToken.None).ConfigureAwait(false);

            // 只有落盘成功才推进游标
            foreach (var (state, snapshotCount) in flushed)
                Volatile.Write(ref state.LastFlushedCount, snapshotCount);

            Logger.Debug("Flushed {Count} samples to storage", records.Count);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to flush {Count} samples, will retry next tick", records.Count);
        }
    }

    private void AddInternal(string tagName, double value, DateTime? timestampUtc)
    {
        var state = _states.GetOrAdd(tagName, _ => new TrendBufferState(_capacity));
        var pos = Interlocked.Increment(ref state.WriteCount) - 1;
        int slot = (int)(pos % _capacity);
        state.Buffer[slot] = value;

        // 记录采样真实时刻（宁可存下来也不在刷盘时"反推"）
        var ts = timestampUtc ?? DateTime.UtcNow;
        if (ts.Kind == DateTimeKind.Unspecified)
            ts = DateTime.SpecifyKind(ts, DateTimeKind.Utc); // 工程内时间统一按 UTC 解释
        state.TimestampsMs[slot] = new DateTimeOffset(ts).ToUnixTimeMilliseconds();
    }

    /// <summary>立即刷盘（不等 5s 定时器）。退出前收尾与测试均可用；无新数据时不产生写入。</summary>
    public Task FlushAsync() => FlushToRepositoryAsync();

    /// <summary>手动添加采样（兼容旧 API；不传时间戳则取当前时刻）</summary>
    public void Add(string tagName, double value, DateTime? timestampUtc = null)
        => AddInternal(tagName, value, timestampUtc);

    /// <summary>查询历史趋势数据——从 SqlSugar 读取历史区间</summary>
    public async Task<List<SampleRecord>> QueryHistoryAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
    {
        if (_repository == null) return new List<SampleRecord>();
        return await _repository.QuerySamplesAsync(tagName, from, to, ct);
    }

    /// <summary>
    /// 降采样查询历史（时间正序，行数受 <paramref name="maxPoints"/> 约束）——供历史趋势控件绘制长跨度区间。
    /// 无仓储（如未落盘的测试宿主）时返回空序列，不抛异常。
    /// </summary>
    public async Task<IReadOnlyList<TrendSample>> QueryHistoryDownsampledAsync(
        string tagName, DateTime from, DateTime to, int maxPoints, CancellationToken ct = default)
    {
        if (_repository == null) return Array.Empty<TrendSample>();
        return await _repository.QuerySamplesDownsampledAsync(tagName, from, to, maxPoints, ct);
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

    /// <summary>已写入的样本数（环形回绕后不等于容量）。用于判断"是否已有数据"与排障。</summary>
    public int SampleCount(string tagName)
        => _states.TryGetValue(tagName, out var state)
            ? (int)Math.Min(Volatile.Read(ref state.WriteCount), _capacity)
            : 0;

    /// <summary>最新一个样本；未追踪或尚无样本时返回 null。</summary>
    public TrendSample? GetLast(string tagName)
    {
        if (!_states.TryGetValue(tagName, out var state)) return null;

        var written = Volatile.Read(ref state.WriteCount);
        if (written == 0) return null;

        var slot = (int)((written - 1) % _capacity);
        return new TrendSample(state.Buffer[slot], state.TimestampsMs[slot]);
    }

    /// <summary>
    /// 按时间正序返回最近 <paramref name="maxPoints"/> 个**已写入**样本。
    /// </summary>
    /// <remarks>
    /// 不能直接扫数组：三个数组按槽位复用，未写入的槽是 0，回绕后"最旧"的位置也不是下标 0。
    /// 起始序号由 <c>WriteCount</c> 推算，因此回绕前后都能拿到连续的正序样本。
    /// 读取不加锁——显示用途，极端并发下允许拿到"最后一次写入尚未完成"的样本，
    /// 与 <see cref="Snapshot"/> 的立场一致（不参与落盘与报警）。
    /// </remarks>
    public IReadOnlyList<TrendSample> GetRecent(string tagName, int maxPoints)
    {
        if (maxPoints <= 0) return Array.Empty<TrendSample>();
        if (!_states.TryGetValue(tagName, out var state)) return Array.Empty<TrendSample>();

        var written = Volatile.Read(ref state.WriteCount);
        var available = (int)Math.Min(written, _capacity);
        if (available == 0) return Array.Empty<TrendSample>();

        var count = Math.Min(available, maxPoints);
        var result = new TrendSample[count];
        var startSeq = written - count;   // 最近的 count 个：序号区间 [written-count, written)

        for (var i = 0; i < count; i++)
        {
            var seq = startSeq + i;
            var slot = (int)(seq % _capacity);
            result[i] = new TrendSample(state.Buffer[slot], state.TimestampsMs[slot]);
        }

        return result;
    }

    /// <summary>获取已追踪的变量名列表</summary>
    public IReadOnlyCollection<string> TrackedTags => _trackedTags;
}
