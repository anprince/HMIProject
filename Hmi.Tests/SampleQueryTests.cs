using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 采样表的历史查询与保留期清理（历史趋势的数据底座）：
/// 1) 分桶降采样必须**限行数**又**保毛刺**（纯等间隔抽稀会把尖峰整段抹掉）；
/// 2) 结果按时间正序、只含目标变量与目标区间；
/// 3) 保留期清理只删采样表，报警历史不受影响。
/// 全部走真实 SQLite（临时库），因为分桶用的是窗口函数——只有真库才能证明这条 SQL 可执行。
/// </summary>
public class SampleQueryTests
{
    private static string GetTempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"hmi_samples_{Guid.NewGuid():N}.db");

    private static void Cleanup(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(dbPath + suffix); } catch { }
        }
    }

    private static List<SampleRecord> BuildSeries(string tag, DateTime startLocal, int count, double value, int stepSeconds = 1)
        => Enumerable.Range(0, count).Select(i => new SampleRecord
        {
            Tag = tag,
            Value = value,
            Ts = UnixTime.ToSeconds(startLocal.AddSeconds(i * stepSeconds))
        }).ToList();

    [Fact]
    public async Task Downsample_LongRange_CapsPointCountAndKeepsPeaks()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var start = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Local);

            // 600 个 1s 采样，基线 10；i=100 埋谷值 -500、i=300 埋尖峰 500
            var samples = BuildSeries("T1", start, 600, 10);
            samples[100].Value = -500;
            samples[300].Value = 500;
            await repo.InsertSamplesAsync(samples);

            var result = await repo.QuerySamplesDownsampledAsync("T1", start, start.AddMinutes(10), maxPoints: 50);

            Assert.True(result.Count <= 50, $"返回点数应受 maxPoints 约束，实际 {result.Count}");
            Assert.True(result.Count >= 4, $"应至少回传若干桶的极值，实际 {result.Count}");

            // 毛刺必须留下（区间极值就是"这段时间到底发生过什么"的唯一证据）
            Assert.Contains(result, s => Math.Abs(s.Value - 500) < 1e-6);
            Assert.Contains(result, s => Math.Abs(s.Value + 500) < 1e-6);

            // 时间正序（绘图按顺序连线，乱序会画出回溯的锯齿）
            for (int i = 1; i < result.Count; i++)
                Assert.True(result[i].TimestampMs >= result[i - 1].TimestampMs, "降采样结果必须按时间正序");
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Downsample_SmallRange_ReturnsEveryPointInOrder()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var start = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Local);
            await repo.InsertSamplesAsync(BuildSeries("T1", start, 10, 1, stepSeconds: 1));

            var result = await repo.QuerySamplesDownsampledAsync("T1", start, start.AddSeconds(9), maxPoints: 100);

            Assert.Equal(10, result.Count); // 数据量小于桶数时不得丢点
            Assert.Equal(UnixTime.ToMilliseconds(start), result[0].TimestampMs);
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 },
                result.Select(s => (int)((s.TimestampMs - UnixTime.ToMilliseconds(start)) / 1000)).ToArray());
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Downsample_IsolatesTagAndRange()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var start = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Local);
            await repo.InsertSamplesAsync(BuildSeries("T1", start, 20, 1));
            await repo.InsertSamplesAsync(BuildSeries("T2", start, 20, 2));

            // 只要 T1 的前半段
            var result = await repo.QuerySamplesDownsampledAsync("T1", start, start.AddSeconds(9), maxPoints: 100);

            Assert.Equal(10, result.Count);
            Assert.All(result, s => Assert.Equal(1, s.Value));
            Assert.All(result, s => Assert.InRange(s.TimestampMs,
                UnixTime.ToMilliseconds(start), UnixTime.ToMilliseconds(start.AddSeconds(9))));
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Downsample_EmptyOrInvalidInput_ReturnsEmpty()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var start = new DateTime(2026, 9, 23, 8, 0, 0, DateTimeKind.Local);

            Assert.Empty(await repo.QuerySamplesDownsampledAsync("None", start, start.AddMinutes(1), 100)); // 无数据
            Assert.Empty(await repo.QuerySamplesDownsampledAsync("None", start, start.AddMinutes(1), 0));   // maxPoints 非法
            Assert.Empty(await repo.QuerySamplesDownsampledAsync("None", start.AddMinutes(1), start, 100)); // from > to

            await repo.InsertSamplesAsync(BuildSeries("T1", start, 5, 1));
            // 退化区间 from==to：区间内只有起点那一个采样，且不得因 span 为 0 抛错
            var single = await repo.QuerySamplesDownsampledAsync("T1", start, start, 100);
            Assert.Single(single);
            Assert.Equal(UnixTime.ToMilliseconds(start), single[0].TimestampMs);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task DeleteSamplesBefore_RemovesOnlyOlderSamplesAndKeepsAlarms()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var day1 = new DateTime(2026, 9, 20, 8, 0, 0, DateTimeKind.Local);
            var day2 = day1.AddDays(1);
            var day3 = day1.AddDays(2);

            await repo.InsertSamplesAsync(BuildSeries("T1", day1, 5, 1, stepSeconds: 60));
            await repo.InsertSamplesAsync(BuildSeries("T1", day2, 5, 2, stepSeconds: 60));
            await repo.InsertSamplesAsync(BuildSeries("T1", day3, 5, 3, stepSeconds: 60));
            await repo.InsertAlarmRecordAsync(new AlarmRecord
            {
                AlarmId = "A1",
                Raised = day1,
                Message = "旧报警不应被采样清理带走"
            });

            var deleted = await repo.DeleteSamplesBeforeAsync(day3);

            Assert.Equal(10, deleted);

            var remaining = await repo.QuerySamplesAsync("T1", day1, day3.AddMinutes(5));
            Assert.Equal(5, remaining.Count);
            Assert.All(remaining, s => Assert.True(s.Ts >= UnixTime.ToSeconds(day3)));

            // 边界：cutoff 落在唯一一批数据之前时不应删除任何行
            Assert.Equal(0, await repo.DeleteSamplesBeforeAsync(day1));

            // 报警历史与采样清理无关
            Assert.Single(await repo.QueryAlarmsAsync(day1.AddHours(-1), day3.AddHours(1)));
        }
        finally { Cleanup(dbPath); }
    }
}
