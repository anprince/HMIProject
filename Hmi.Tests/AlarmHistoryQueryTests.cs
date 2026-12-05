using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 报警历史仓储的可靠性契约（「历史报警」控件的数据底座）：
/// 1) 插入必须回填自增行 Id —— 后续 CLEAR/ACK 的 UPDATE 才能定位到**这一行**；
/// 2) 同一条报警多次触发时各行历史互不干扰（旧实现按 AlarmId 更新，会把同一条报警的整列历史行一起改写）；
/// 3) 分页 + 过滤（时间区间/类别/最低优先级/确认状态/关键字）由 SQL 侧完成，并返回过滤后的总数；
/// 4) Take ≤ 0 表示全量 —— CSV 导出「当前过滤条件下的全部记录」复用同一条查询。
/// 全部走真实 SQLite（临时库）：分页与 COUNT 的语义只有真库能证明。
/// </summary>
public class AlarmHistoryQueryTests
{
    private static string GetTempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"hmi_alarmhist_{Guid.NewGuid():N}.db");

    private static void Cleanup(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(dbPath + suffix); } catch { }
        }
    }

    /// <summary>
    /// 固定基准时刻。仓储的时间口径是 UTC（写入方用 UtcNow，SQLite 不存 Kind，读回时由仓储显式标 UTC），
    /// 所以这里也按 UTC 造数据，避免用例自己引入本地时区语义。
    /// </summary>
    private static readonly DateTime Base = new(2026, 9, 24, 8, 0, 0, DateTimeKind.Utc);

    private static AlarmRecord NewRecord(string alarmId, DateTime raised, int priority = 5,
        string message = "报警消息", string? group = null, double value = 1.0) => new()
        {
            AlarmId = alarmId,
            Raised = raised,
            Priority = priority,
            Message = message,
            GroupName = group,
            Value = value
        };

    /// <summary>种子：5 行历史，含 2 个类别、优先级 1..5、2 行已确认，Raised 逐分钟递增</summary>
    private static async Task<List<AlarmRecord>> SeedAsync(SqlSugarRecordRepository repo)
    {
        var rows = new List<AlarmRecord>
        {
            NewRecord("A1", Base.AddMinutes(0), priority: 1, message: "温度偏高", group: "温度"),
            NewRecord("A2", Base.AddMinutes(1), priority: 5, message: "压力超限", group: "压力"),
            NewRecord("A3", Base.AddMinutes(2), priority: 3, message: "液位偏低", group: "温度"),
            NewRecord("A4", Base.AddMinutes(3), priority: 9, message: "急停触发", group: "安全"),
            NewRecord("A5", Base.AddMinutes(4), priority: 7, message: "door open", group: "安全"),
        };
        foreach (var row in rows)
            await repo.InsertAlarmRecordAsync(row);
        return rows;
    }

    private static AlarmQuery Query(int skip = 0, int take = 20) => new()
    {
        From = Base.AddHours(-1),
        To = Base.AddHours(1),
        Skip = skip,
        Take = take
    };

    [Fact]
    public async Task Insert_FillsAutoIncrementRowIdOnRecord()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var record = NewRecord("A1", Base);

            var id = await repo.InsertAlarmRecordAsync(record);

            Assert.True(id > 0, "插入必须返回自增行 Id");
            Assert.Equal(id, record.Id);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Update_ByRowId_LeavesOtherRowsOfSameAlarmUntouched()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");

            // 同一条报警触发两次 → 两行历史
            var first = NewRecord("A1", Base, message: "第一次");
            var second = NewRecord("A1", Base.AddMinutes(1), message: "第二次");
            await repo.InsertAlarmRecordAsync(first);
            await repo.InsertAlarmRecordAsync(second);
            Assert.NotEqual(first.Id, second.Id);

            // 只清除第二次
            second.Cleared = Base.AddMinutes(2);
            await repo.UpdateAlarmRecordAsync(second);

            var stored = await repo.QueryAlarmsAsync(Base.AddHours(-1), Base.AddHours(1));
            Assert.Equal(2, stored.Count);
            Assert.Null(stored.Single(r => r.Id == first.Id).Cleared);
            Assert.NotNull(stored.Single(r => r.Id == second.Id).Cleared);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Update_WithoutRowId_FallsBackToAlarmIdAndRaised()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var record = NewRecord("A1", Base);
            await repo.InsertAlarmRecordAsync(record);

            // 模拟拿不到行 Id 的调用方（Id 归零）——退化匹配 AlarmId + Raised，仍能落到正确行
            record.Id = 0;
            record.Acked = Base.AddMinutes(5);
            record.Operator = "op";
            await repo.UpdateAlarmRecordAsync(record);

            var stored = Assert.Single(await repo.QueryAlarmsAsync(Base.AddHours(-1), Base.AddHours(1)));
            Assert.NotNull(stored.Acked);
            Assert.Equal("op", stored.Operator);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task PagedQuery_ReturnsFilteredTotalAndPageNewestFirst()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await SeedAsync(repo);

            var page = await repo.QueryAlarmsPagedAsync(Query(skip: 0, take: 2));

            Assert.Equal(5, page.Total);
            Assert.Equal(2, page.Rows.Count);
            Assert.Equal("A5", page.Rows[0].AlarmId); // 最新在前
            Assert.Equal("A4", page.Rows[1].AlarmId);

            var page2 = await repo.QueryAlarmsPagedAsync(Query(skip: 2, take: 2));
            Assert.Equal(5, page2.Total);
            Assert.Equal(2, page2.Rows.Count);
            Assert.Equal("A3", page2.Rows[0].AlarmId);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task PagedQuery_FiltersByGroup()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await SeedAsync(repo);

            var q = Query();
            q.GroupName = "安全";
            var page = await repo.QueryAlarmsPagedAsync(q);

            Assert.Equal(2, page.Total);
            Assert.All(page.Rows, r => Assert.Equal("安全", r.GroupName));
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task PagedQuery_FiltersByAckStateAndMinPriority()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            var rows = await SeedAsync(repo);

            // 确认其中两行（A2、A5）
            foreach (var id in new[] { "A2", "A5" })
            {
                var row = rows.Single(r => r.AlarmId == id);
                row.Acked = Base.AddMinutes(10);
                row.Operator = "op";
                await repo.UpdateAlarmRecordAsync(row);
            }

            var acked = Query();
            acked.AckFilter = AckFilter.Acked;
            var ackedPage = await repo.QueryAlarmsPagedAsync(acked);
            Assert.Equal(2, ackedPage.Total);
            Assert.All(ackedPage.Rows, r => Assert.NotNull(r.Acked));

            var unacked = Query();
            unacked.AckFilter = AckFilter.Unacked;
            var unackedPage = await repo.QueryAlarmsPagedAsync(unacked);
            Assert.Equal(3, unackedPage.Total);
            Assert.All(unackedPage.Rows, r => Assert.Null(r.Acked));

            var high = Query();
            high.MinPriority = 7;
            var highPage = await repo.QueryAlarmsPagedAsync(high);
            Assert.Equal(2, highPage.Total);
            Assert.All(highPage.Rows, r => Assert.True(r.Priority >= 7));
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task PagedQuery_FiltersByKeywordInMessage()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await SeedAsync(repo);

            var q = Query();
            q.Keyword = "液位";
            var page = await repo.QueryAlarmsPagedAsync(q);

            Assert.Equal(1, page.Total);
            Assert.Equal("A3", page.Rows[0].AlarmId);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task PagedQuery_TakeZeroOrNegative_ReturnsAllFilteredRows()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await SeedAsync(repo);

            var all = await repo.QueryAlarmsPagedAsync(Query(skip: 0, take: 0));

            Assert.Equal(5, all.Total);
            Assert.Equal(5, all.Rows.Count); // 导出用：不受分页限制
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Queries_MarkStoredTimesAsUtc()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");

            // 驱动/报警评估器写入的都是 DateTime.UtcNow（见 HslDeviceDriver、AlarmEvaluator），
            // 而 SQLite 不保存 DateTimeKind —— 读回来若是 Unspecified，消费端 ToLocalTime()
            // 与时间范围比较都会静默偏移一个时区差。
            var record = NewRecord("A1", DateTime.UtcNow);
            record.Cleared = DateTime.UtcNow;
            record.Acked = DateTime.UtcNow;
            await repo.InsertAlarmRecordAsync(record);

            var legacy = Assert.Single(await repo.QueryAlarmsAsync(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1)));
            Assert.Equal(DateTimeKind.Utc, legacy.Raised.Kind);
            Assert.Equal(DateTimeKind.Utc, legacy.Cleared!.Value.Kind);
            Assert.Equal(DateTimeKind.Utc, legacy.Acked!.Value.Kind);

            var paged = await repo.QueryAlarmsPagedAsync(new AlarmQuery
            {
                From = DateTime.UtcNow.AddHours(-1),
                To = DateTime.UtcNow.AddHours(1),
                Take = 10
            });
            var row = Assert.Single(paged.Rows);
            Assert.Equal(DateTimeKind.Utc, row.Raised.Kind);
            Assert.Equal(DateTimeKind.Utc, row.Cleared!.Value.Kind);
            Assert.Equal(DateTimeKind.Utc, row.Acked!.Value.Kind);
        }
        finally { Cleanup(dbPath); }
    }

    [Fact]
    public async Task Insert_PersistsGroupNameForCategoryFilter()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository($"Data Source={dbPath}");
            await repo.InsertAlarmRecordAsync(NewRecord("A1", Base, group: "温度"));

            var stored = Assert.Single(await repo.QueryAlarmsAsync(Base.AddHours(-1), Base.AddHours(1)));
            Assert.Equal("温度", stored.GroupName);
        }
        finally { Cleanup(dbPath); }
    }
}
