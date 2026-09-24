using System.Threading.Channels;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 趋势落盘缺陷回归测试（F16）：
/// 1) 落盘时间戳必须是采样真实时刻，不能按固定 0.1s 反推伪造；
/// 2) 刷盘失败必须保留待刷数据等下一轮重试，不能把整批标记为已刷而永久丢失；
/// 3) Configure 换变量集合时必须释放不再追踪的变量状态（否则按变量数无上限累积内存）。
/// </summary>
public class TrendBufferPersistenceTests
{
    private static TrendBuffer CreateBuffer(RecordingRepository? repo = null, int capacity = 16)
        => new(Channel.CreateUnbounded<BatchUpdate>().Reader, capacity, repo);

    [Fact]
    public async Task Flush_UsesRealSampleTimestamps()
    {
        var repo = new RecordingRepository();
        var buffer = CreateBuffer(repo);
        var t0 = new DateTime(2026, 9, 22, 10, 0, 0, DateTimeKind.Utc);

        buffer.Configure(new[] { "T1" });
        buffer.Add("T1", 1.0, t0);
        buffer.Add("T1", 2.0, t0.AddMilliseconds(200));

        await buffer.FlushAsync();

        var samples = repo.Samples.OrderBy(s => s.Ts).ToList();
        Assert.Equal(2, samples.Count);
        Assert.Equal(new DateTimeOffset(t0).ToUnixTimeSeconds(), samples[0].Ts, 3);
        // 真实间隔 0.2s；旧实现按固定 0.1s 反推，恒为 0.1
        Assert.InRange(samples[1].Ts - samples[0].Ts, 0.18, 0.22);
    }

    [Fact]
    public async Task Flush_WhenInsertFails_KeepsSamplesForRetry()
    {
        var repo = new RecordingRepository { FailNextInsert = true };
        var buffer = CreateBuffer(repo);

        buffer.Configure(new[] { "T1" });
        buffer.Add("T1", 1.0);
        buffer.Add("T1", 2.0);

        await buffer.FlushAsync(); // 第一次落盘失败

        Assert.Empty(repo.Samples);

        await buffer.FlushAsync(); // 下一轮重试

        Assert.Equal(2, repo.Samples.Count); // 旧实现把整批标记为已刷，这两条会永久丢失
        Assert.Equal(2, repo.InsertCalls);
    }

    [Fact]
    public void Configure_ReleasesStatesOfUntrackedTags()
    {
        var buffer = CreateBuffer(capacity: 8);

        buffer.Configure(new[] { "A", "B" });
        buffer.Add("A", 1);
        buffer.Add("B", 2);
        Assert.Equal(2, buffer.Snapshot().Count());

        buffer.Configure(new[] { "B" }); // 只追 B

        Assert.Equal(new[] { "B" }, buffer.Snapshot().Select(s => s.Tag).ToArray());
        Assert.Equal(new[] { "B" }, buffer.TrackedTags.ToArray());
    }

    [Fact]
    public async Task Flush_WithNoNewSamples_DoesNotInsert()
    {
        var repo = new RecordingRepository();
        var buffer = CreateBuffer(repo);
        buffer.Configure(new[] { "T1" });

        await buffer.FlushAsync();

        Assert.Equal(0, repo.InsertCalls);
    }

    /// <summary>记录型仓储：可指定下一次插入失败，用于验证失败重试</summary>
    private sealed class RecordingRepository : IDataRecordRepository
    {
        private readonly List<SampleRecord> _samples = new();

        public int InsertCalls { get; private set; }
        public bool FailNextInsert { get; set; }
        public IReadOnlyList<SampleRecord> Samples { get { lock (_samples) return _samples.ToList(); } }

        public Task InitializeAsync(string connectionString, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> DrainAsync(TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(true);

        public Task<int> InsertSamplesAsync(List<SampleRecord> records, CancellationToken ct = default)
        {
            InsertCalls++;
            if (FailNextInsert)
            {
                FailNextInsert = false;
                throw new InvalidOperationException("insert failed");
            }
            lock (_samples) _samples.AddRange(records);
            return Task.FromResult(records.Count);
        }

        public Task<List<SampleRecord>> QuerySamplesAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
            => Task.FromResult(Samples.Where(s => s.Tag == tagName).ToList());

        public Task<IReadOnlyList<TrendSample>> QuerySamplesDownsampledAsync(string tagName, DateTime from, DateTime to, int maxPoints, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TrendSample>>(Samples
                .Where(s => s.Tag == tagName)
                .OrderBy(s => s.Ts)
                .Take(Math.Max(0, maxPoints))
                .Select(s => new TrendSample(s.Value, (long)Math.Round(s.Ts * 1000.0)))
                .ToList());

        public Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct = default) => Task.FromResult(0);

        public Task<long> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default) => Task.FromResult(1L);

        public Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default) => Task.FromResult(1);

        public Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default)
            => Task.FromResult(new List<AlarmRecord>());

        public Task<AlarmQueryResult> QueryAlarmsPagedAsync(AlarmQuery query, CancellationToken ct = default)
            => Task.FromResult(new AlarmQueryResult());

        public Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default) => Task.FromResult(1);
    }
}
