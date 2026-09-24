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

    /// <summary>
    /// 按时间桶聚合的**降采样**查询：每个桶取「最小值点 + 最大值点」，整体按时间正序。
    /// 供历史趋势在长时间跨度下绘制——返回行数不超过 <paramref name="maxPoints"/> 量级（约 2×桶数），
    /// 同时保留区间内的毛刺形态（纯等间隔抽稀会把尖峰整段抹掉）。
    /// </summary>
    /// <param name="maxPoints">期望的最大返回点数（≤0 返回空）。内部按 maxPoints/2 分桶，每桶最多回 2 点。</param>
    Task<IReadOnlyList<TrendSample>> QuerySamplesDownsampledAsync(
        string tagName, DateTime from, DateTime to, int maxPoints, CancellationToken ct = default);

    /// <summary>
    /// 删除 <paramref name="cutoff"/> 之前的采样记录（**只**作用于采样表，不动报警历史与事件日志），
    /// 返回删除行数。历史采样按保留期清理时使用。
    /// </summary>
    Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct = default);

    /// <summary>
    /// 插入报警历史，返回自增行 Id 并回填到 <paramref name="record"/>.Id。
    /// <para>
    /// 返回行 Id 是必需的：同一条报警会多次触发产生多行历史，后续 CLEAR/ACK 的 UPDATE
    /// 只有按行 Id 定位才不会误改同一条报警的其它历史行。
    /// </para>
    /// </summary>
    Task<long> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default);

    /// <summary>
    /// 更新报警记录（Clear/Ack 时用）——按行 <see cref="AlarmRecord.Id"/> 定位；
    /// Id 为 0 时退化为 AlarmId + Raised 组合匹配（兼容拿不到行 Id 的旧调用方）。
    /// </summary>
    Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default);

    /// <summary>查询报警历史（全量，按时间区间 + 最低优先级；历史报警控件请用分页版）</summary>
    Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default);

    /// <summary>
    /// 分页 + 过滤查询报警历史（「历史报警」控件用）。过滤与分页全部在 SQL 侧完成，
    /// 并返回过滤后的总行数供页码显示；<see cref="AlarmQuery.Take"/> ≤ 0 表示不分页（CSV 导出用）。
    /// </summary>
    Task<AlarmQueryResult> QueryAlarmsPagedAsync(AlarmQuery query, CancellationToken ct = default);

    /// <summary>插入事件/审计日志</summary>
    Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default);

    /// <summary>
    /// 等待所有在途写入落库（退出流程收尾用）。返回 false 表示超过 <paramref name="timeout"/> 仍未写完。
    /// 报警/审计写入都是 fire-and-forget，不做这一步进程退出时最后几条记录会被直接掐断。
    /// </summary>
    Task<bool> DrainAsync(TimeSpan timeout, CancellationToken ct = default);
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

    /// <summary>报警类别（取自 <see cref="AlarmDef.Group"/>，可空；历史报警控件按此过滤）</summary>
    public string? GroupName { get; set; }
}

/// <summary>报警历史的确认状态过滤</summary>
public enum AckFilter
{
    /// <summary>不过滤（全部）</summary>
    All = 0,

    /// <summary>仅已确认</summary>
    Acked = 1,

    /// <summary>仅未确认</summary>
    Unacked = 2,
}

/// <summary>报警历史查询条件（分页 + 过滤，全部在 SQL 侧生效）</summary>
/// <remarks>
/// 时间口径：<see cref="From"/>/<see cref="To"/> 与 <see cref="AlarmRecord.Raised"/> 同为 **UTC**——
/// 驱动与报警评估器写入的都是 <c>DateTime.UtcNow</c>（SQLite 不保存 Kind，读回后由仓储显式标注为 UTC）。
/// UI 侧的"今天/近 24 小时"是本地时间，构造查询前请用 <c>UnixTime.AsUtc</c> 换算。
/// </remarks>
public sealed class AlarmQuery
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }

    /// <summary>报警类别（对应 <see cref="AlarmDef.Group"/>）；null/空白 = 全部类别</summary>
    public string? GroupName { get; set; }

    /// <summary>最低优先级（null = 全部）</summary>
    public int? MinPriority { get; set; }

    /// <summary>确认状态过滤</summary>
    public AckFilter AckFilter { get; set; } = AckFilter.All;

    /// <summary>消息关键字（包含匹配）；null/空白 = 全部</summary>
    public string? Keyword { get; set; }

    /// <summary>跳过的行数（页码 × 每页条数）</summary>
    public int Skip { get; set; }

    /// <summary>每页行数；≤ 0 表示不分页——返回过滤后的全部记录（CSV 导出路径）</summary>
    public int Take { get; set; } = 20;
}

/// <summary>报警历史查询结果：当前页行 + 过滤后的总行数（供页码显示与"共 N 条"）</summary>
public sealed class AlarmQueryResult
{
    public IReadOnlyList<AlarmRecord> Rows { get; init; } = Array.Empty<AlarmRecord>();
    public int Total { get; init; }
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
