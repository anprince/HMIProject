using System.Threading.Channels;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 报警落库的时序与内容契约（「历史报警」控件显示的确认信息必须真实）：
/// 1) 确认动作要落库真实的确认时间与操作人 —— 旧实现里 <c>GetActiveAlarms</c> 拿触发时间冒充确认时间，
///    且 <c>AckAll</c> 一条都不落库（它绕过了 AlarmService.Ack 的写库分支）；
/// 2) 升警时要把报警类别（AlarmDef.Group）写进历史，供历史控件按类别过滤；
/// 3) UPDATE 必须排在 INSERT 之后 —— 更新按行 Id 定位，而行 Id 由插入回填；
///    旧实现是两条 fire-and-forget 并发写，清除的 UPDATE 有可能先于 INSERT 执行而丢失。
/// </summary>
public class AlarmPersistenceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.True(condition(), $"等待超时：{what}");
    }

    private static AlarmDef Def(string id, string tag, string message, string? group = null) => new()
    {
        Id = id,
        TagName = tag,
        Condition = CompareOp.Greater,
        Threshold = 10,
        Priority = 5,
        Message = message,
        Group = group
    };

    /// <summary>记录型仓储：给插入分配递增行 Id 并回填，可选地把插入卡在闸门上（暴露插入/更新乱序）</summary>
    private sealed class RecordingRepository : IDataRecordRepository
    {
        private readonly object _gate = new();
        private long _nextId;

        public List<AlarmRecord> Inserts { get; } = new();
        public List<AlarmRecord> Updates { get; } = new();

        /// <summary>非 null 时插入会被阻塞，直到测试放行（用于验证"更新必须等插入"）</summary>
        public TaskCompletionSource<bool>? InsertGate { get; set; }

        private static AlarmRecord Clone(AlarmRecord r) => new()
        {
            Id = r.Id, AlarmId = r.AlarmId, Raised = r.Raised, Cleared = r.Cleared, Acked = r.Acked,
            Value = r.Value, Priority = r.Priority, Message = r.Message, Operator = r.Operator,
            GroupName = r.GroupName
        };

        public async Task<long> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
        {
            var gate = InsertGate;
            if (gate != null) await gate.Task.ConfigureAwait(false);

            lock (_gate)
            {
                var id = ++_nextId;
                record.Id = id;
                Inserts.Add(Clone(record));
                return id;
            }
        }

        public Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
        {
            lock (_gate) Updates.Add(Clone(record));
            return Task.FromResult(1);
        }

        public Task InitializeAsync(string connectionString, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> InsertSamplesAsync(List<SampleRecord> records, CancellationToken ct = default) => Task.FromResult(0);
        public Task<List<SampleRecord>> QuerySamplesAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
            => Task.FromResult(new List<SampleRecord>());
        public Task<IReadOnlyList<TrendSample>> QuerySamplesDownsampledAsync(string tagName, DateTime from, DateTime to, int maxPoints, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TrendSample>>(Array.Empty<TrendSample>());
        public Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct = default) => Task.FromResult(0);
        public Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default)
            => Task.FromResult(new List<AlarmRecord>());
        public Task<AlarmQueryResult> QueryAlarmsPagedAsync(AlarmQuery query, CancellationToken ct = default)
            => Task.FromResult(new AlarmQueryResult());
        public Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default) => Task.FromResult(0);
        public Task<bool> DrainAsync(TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(true);
    }

    // ─── 评估器：事件与活跃快照里的确认信息 ───

    [Fact]
    public void RaisedEvent_CarriesAlarmGroup()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = Def("A1", "Temp", "温度偏高", group: "温度");
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });

        evaluator.EvaluateSingle(def, 55.0, Quality.Good);

        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal("温度", evt!.Group);
    }

    [Fact]
    public void GetActiveAlarms_ReportsRealAckTimeAndOperator()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = Def("A1", "Temp", "温度偏高", group: "温度");
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });

        var triggeredAt = DateTime.UtcNow.AddMinutes(-5); // 触发在过去，确认时刻必然晚于它
        evaluator.EvaluateSingle(def, 55.0, Quality.Good, triggeredAt);
        evaluator.Dequeue();

        Assert.True(evaluator.Ack("A1", "operator-1"));

        var active = Assert.Single(evaluator.GetActiveAlarms());
        Assert.Equal("operator-1", active.Operator);
        Assert.NotNull(active.AckedAt);
        // 确认时间必须是真实确认时刻，而不是触发时间
        Assert.True(active.AckedAt > triggeredAt, $"确认时间 {active.AckedAt:O} 不应等于/早于触发时间 {triggeredAt:O}");
        Assert.Equal("温度", active.Group);
    }

    // ─── AlarmService：落库内容与时序 ───

    [Fact]
    public async Task Ack_PersistsRealAckTimeOperatorAndGroup()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var repo = new RecordingRepository();
        var defs = new[] { Def("A1", "Temp", "温度偏高", group: "温度") };
        var service = new AlarmService(channel.Reader, defs, repo);
        service.Start();
        try
        {
            channel.Writer.TryWrite(new BatchUpdate("Temp", DataType.Double, 55, 55, Quality.Good, DateTime.UtcNow));
            await WaitUntilAsync(() => service.GetStats().UnackedCount == 1, "报警触发");

            Assert.True(service.Ack("A1", "tester"));
            await WaitUntilAsync(() => repo.Updates.Count == 1, "确认落库");

            var insert = Assert.Single(repo.Inserts);
            Assert.Equal("温度", insert.GroupName);

            var update = repo.Updates[0];
            Assert.Equal(insert.Id, update.Id);          // 更新必须落在插入出来的那一行
            Assert.Equal("tester", update.Operator);
            Assert.NotNull(update.Acked);
            Assert.True(update.Acked > update.Raised, "确认时间必须晚于触发时间");
        }
        finally { service.Stop(); }
    }

    [Fact]
    public async Task AckAll_PersistsOperatorForEveryAlarm()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var repo = new RecordingRepository();
        var defs = new[] { Def("A1", "Temp", "温度偏高"), Def("A2", "Pressure", "压力超限") };
        var service = new AlarmService(channel.Reader, defs, repo);
        service.Start();
        try
        {
            channel.Writer.TryWrite(new BatchUpdate("Temp", DataType.Double, 55, 55, Quality.Good, DateTime.UtcNow));
            channel.Writer.TryWrite(new BatchUpdate("Pressure", DataType.Double, 55, 55, Quality.Good, DateTime.UtcNow));
            await WaitUntilAsync(() => service.GetStats().UnackedCount == 2, "两条报警触发");

            Assert.Equal(2, service.AckAll("op2"));
            await WaitUntilAsync(() => repo.Updates.Count == 2, "批量确认落库");

            Assert.All(repo.Updates, u =>
            {
                Assert.Equal("op2", u.Operator);
                Assert.NotNull(u.Acked);
            });
        }
        finally { service.Stop(); }
    }

    [Fact]
    public async Task Update_IsChainedAfterInsert_SoRowIdIsAlreadyFilledBack()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var repo = new RecordingRepository
        {
            InsertGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var defs = new[] { Def("A1", "Temp", "温度偏高") };
        var service = new AlarmService(channel.Reader, defs, repo);
        service.Start();
        try
        {
            channel.Writer.TryWrite(new BatchUpdate("Temp", DataType.Double, 55, 55, Quality.Good, DateTime.UtcNow));
            await WaitUntilAsync(() => service.GetStats().UnackedCount == 1, "报警触发");

            // 插入被卡住时清除：更新必须排队等待，不能先于插入执行
            channel.Writer.TryWrite(new BatchUpdate("Temp", DataType.Double, 0, 0, Quality.Good, DateTime.UtcNow));
            await WaitUntilAsync(() => service.GetStats().ActiveCount == 0, "报警清除");
            await Task.Delay(100);
            Assert.Empty(repo.Updates);

            repo.InsertGate.SetResult(true);
            await WaitUntilAsync(() => repo.Updates.Count == 1, "清除落库");

            Assert.Equal(Assert.Single(repo.Inserts).Id, repo.Updates[0].Id);
            Assert.NotNull(repo.Updates[0].Cleared);
        }
        finally { service.Stop(); }
    }
}
