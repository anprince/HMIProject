namespace Hmi.Core;

/// <summary>数据记录仓储接口——由 Hmi.Storage 用 SqlSugar 实现</summary>
public interface IDataRecordRepository
{
    /// <summary>初始化数据库连接</summary>
    Task InitializeAsync(string connectionString, CancellationToken ct = default);

    /// <summary>批量插入采样记录</summary>
    Task<int> InsertSamplesAsync(List<SampleRecord> records, CancellationToken ct = default);

    /// <summary>按时间区间查询采样记录</summary>
    Task<List<SampleRecord>> QuerySamplesAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default);

    /// <summary>插入报警历史</summary>
    Task<int> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default);

    /// <summary>更新报警记录（Clear/Ack 时用）</summary>
    Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default);

    /// <summary>查询报警历史</summary>
    Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default);

    /// <summary>插入事件/审计日志</summary>
    Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default);
}

/// <summary>采样记录（对应 DB 表）</summary>
public sealed class SampleRecord
{
    public long Id { get; set; }
    public double Ts { get; set; }           // Unix 时间戳秒
    public string Tag { get; set; } = "";
    public double Value { get; set; }
    public int Quality { get; set; }         // 对应 Quality 枚举值
}

/// <summary>报警历史记录</summary>
public sealed class AlarmRecord
{
    public long Id { get; set; }
    public string AlarmId { get; set; } = "";
    public DateTime Raised { get; set; }
    public DateTime? Cleared { get; set; }
    public DateTime? Acked { get; set; }
    public double Value { get; set; }
    public int Priority { get; set; }
    public string Message { get; set; } = "";
    public string? Operator { get; set; }
}

/// <summary>事件日志</summary>
public sealed class EventLogEntry
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string Level { get; set; } = "Info";  // Info/Warning/Error/Audit
    public string Module { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Operator { get; set; }
    public string? Detail { get; set; }
}
