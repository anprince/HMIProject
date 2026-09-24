using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 存储层治理回归测试：
/// 1) 首次数据操作才惰性初始化（不在 DI 解析期同步建表，不阻塞 UI 线程）；
/// 2) 多线程并发首次使用只初始化一次，不抛异常；
/// 3) 多线程并发写入全部成功（写入串行化 + WAL + busy_timeout）；
/// 4) 数据库启用 WAL，读写不互相阻塞。
/// </summary>
public class StorageConcurrencyTests
{
    private static string GetTempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"hmi_repo_{Guid.NewGuid():N}.db");

    private static void Cleanup(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(dbPath + suffix); } catch { }
        }
    }

    [Fact]
    public async Task Repository_LazilyInitializes_OnFirstOperation()
    {
        var dbPath = GetTempDbPath();
        try
        {
            // 只给连接串，不调用 InitializeAsync —— 首次写入应自行完成建表
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");

            var count = await repo.InsertEventLogAsync(new EventLogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = "Audit",
                Module = "Test",
                Message = "lazy init"
            });

            Assert.Equal(1, count);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Repository_ConcurrentFirstUse_InitializesOnceAndSucceeds()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");

            // 8 个线程同时首次访问同一仓储：建表只能发生一次，且都不得抛异常
            var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
                repo.InsertEventLogAsync(new EventLogEntry
                {
                    Timestamp = DateTime.UtcNow.AddMilliseconds(i),
                    Level = "Audit",
                    Module = "Test",
                    Message = $"concurrent init {i}"
                }))).ToArray();

            var results = await Task.WhenAll(tasks);

            Assert.All(results, r => Assert.Equal(1, r));
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Repository_ConcurrentWrites_AllSucceed()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await repo.InitializeAsync($"Data Source={dbPath}");

            const int writers = 6;
            const int perWriter = 10;
            var now = DateTime.UtcNow;

            // 三个写入线程（审计/报警/趋势落盘）并发写入是最容易撞 database is locked 的场景
            var tasks = Enumerable.Range(0, writers).Select(w => Task.Run(async () =>
            {
                var samples = new List<SampleRecord>();
                for (int i = 0; i < perWriter; i++)
                {
                    samples.Add(new SampleRecord
                    {
                        Ts = new DateTimeOffset(now).ToUnixTimeSeconds() + i,
                        Tag = "T1",
                        Value = w * 100 + i,
                        Quality = 0
                    });
                }

                await repo.InsertAlarmRecordAsync(new AlarmRecord
                {
                    AlarmId = $"A{w}",
                    Raised = now,
                    Value = w,
                    Priority = 5,
                    Message = "concurrent"
                });

                await repo.InsertEventLogAsync(new EventLogEntry
                {
                    Timestamp = now,
                    Level = "Warning",
                    Module = "Test",
                    Message = $"writer {w}"
                });

                return await repo.InsertSamplesAsync(samples);
            })).ToArray();

            var inserted = await Task.WhenAll(tasks);

            Assert.All(inserted, n => Assert.Equal(perWriter, n));

            var stored = await repo.QuerySamplesAsync("T1", now.AddMinutes(-1), now.AddMinutes(1));
            Assert.Equal(writers * perWriter, stored.Count);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Repository_DrainAsync_WaitsForInFlightWrites()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await repo.InitializeAsync($"Data Source={dbPath}");

            var now = DateTime.UtcNow;
            const int writers = 8;
            for (int i = 0; i < writers; i++)
            {
                // 与报警/审计调用点一样：不 await，fire-and-forget
                _ = repo.InsertAlarmRecordAsync(new AlarmRecord
                {
                    AlarmId = $"A{i}",
                    Raised = now,
                    Value = i,
                    Priority = 3,
                    Message = "in flight"
                });
            }

            // 退出前收尾：DrainAsync 返回时必须已经全部落库（无需额外等待）
            var drained = await repo.DrainAsync(TimeSpan.FromSeconds(10));

            Assert.True(drained);
            var stored = await repo.QueryAlarmsAsync(now.AddMinutes(-1), now.AddMinutes(1));
            Assert.Equal(writers, stored.Count);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Repository_LargeBatchInsert_Succeeds()
    {
        // 大批量采样落盘（趋势刷盘积压场景）：行数×列数会撞上 SQLite 的绑定变量上限，
        // 必须分块插入而不是拼一条巨型 INSERT。
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await repo.InitializeAsync($"Data Source={dbPath}");

            const int rows = 40_000;
            var now = DateTime.UtcNow;
            var baseTs = new DateTimeOffset(now).ToUnixTimeSeconds();
            var samples = new List<SampleRecord>(rows);
            for (int i = 0; i < rows; i++)
                samples.Add(new SampleRecord { Ts = baseTs + i / 1000.0, Tag = "T1", Value = i, Quality = 0 });

            var inserted = await repo.InsertSamplesAsync(samples);

            Assert.Equal(rows, inserted);
            var stored = await repo.QuerySamplesAsync("T1", now.AddMinutes(-1), now.AddMinutes(5));
            Assert.Equal(rows, stored.Count);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Repository_EnablesWal()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await repo.InitializeAsync($"Data Source={dbPath}");

            // 直接开一条独立连接查库级日志模式（WAL 是持久属性，写在数据库文件里）
            await using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode;";
            var mode = (await cmd.ExecuteScalarAsync())?.ToString();

            Assert.Equal("wal", mode?.ToLowerInvariant());
        }
        finally { Cleanup(dbPath); }
    }
}
