using Hmi.Core;
using SqlSugar;

namespace Hmi.Storage;

/// <summary>
/// 数据记录仓库——SqlSugar 实现。
/// <para>
/// <b>线程模型</b>：报警评估线程（报警落库）、趋势刷盘线程（采样落库）、UI 线程（审计日志）
/// 会并发读写同一个仓储实例。因此用 <see cref="SqlSugarScope"/>（SqlSugar 的线程安全作用域实现）
/// 承载数据库访问，并用写入信号量把 INSERT/UPDATE 串行化——SQLite 是单写者模型，
/// 并发写互相撞锁只会得到 <c>database is locked</c>。
/// </para>
/// <para>
/// <b>初始化</b>：首次数据操作时惰性建表，并顺带设置 WAL 与 busy_timeout；
/// 不再要求在 DI 解析期同步建表，避免启动阶段阻塞 UI 线程。
/// </para>
/// <para>
/// <b>退出收尾</b>：每次写入都在 <see cref="PendingWritesTracker"/> 登记，
/// 退出流程可调用 <see cref="DrainAsync"/> 等待在途写入落库，避免最后几条审计/报警记录被 Shutdown 掐断。
/// </para>
/// </summary>
public sealed class SqlSugarRecordRepository : IDataRecordRepository, IDisposable
{
    /// <summary>写操作串行化闸门（SQLite 单写者）</summary>
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>在途写入登记（退出前收尾用）</summary>
    private readonly PendingWritesTracker _pendingWrites = new();

    private readonly object _initLock = new();

    private SqlSugarScope? _db;
    private Task? _initTask;
    private string? _connectionString;
    private bool _disposed;

    public SqlSugarRecordRepository() { }

    /// <summary>带连接串构造：首次数据操作时自动完成初始化（建表 + PRAGMA），无需显式调用。</summary>
    public SqlSugarRecordRepository(string connectionString) => _connectionString = connectionString;

    /// <summary>显式初始化（幂等：重复调用复用同一个初始化任务）。</summary>
    public Task InitializeAsync(string connectionString, CancellationToken ct = default)
    {
        lock (_initLock)
        {
            _connectionString = connectionString;
            _initTask ??= InitializeCoreAsync(connectionString);
            return _initTask;
        }
    }

    /// <summary>等待所有在途写入落库（退出流程收尾用）；超时返回 false。</summary>
    public Task<bool> DrainAsync(TimeSpan timeout, CancellationToken ct = default)
        => _pendingWrites.DrainAsync(timeout, ct);

    /// <summary>确保已初始化：首次数据操作时才建表，避免 DI 解析期同步阻塞。</summary>
    private Task EnsureInitializedAsync()
    {
        lock (_initLock)
        {
            if (_initTask != null) return _initTask;

            var cs = _connectionString
                ?? throw new InvalidOperationException(
                    "仓储未配置连接串：请调用 InitializeAsync 或使用带连接串的构造函数");
            return _initTask = InitializeCoreAsync(cs);
        }
    }

    private async Task InitializeCoreAsync(string connectionString)
    {
        var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = NormalizeConnectionString(connectionString),
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                EntityService = (propertyInfo, columnInfo) =>
                {
                    var type = propertyInfo.PropertyType;

                    // B12: 为 Id 属性配置主键。必须同时声明自增（SQLite: INTEGER PRIMARY KEY AUTOINCREMENT）：
                    // 只标主键时插入会把实体默认值 Id=0 一并写入，第二行起即 UNIQUE constraint failed，
                    // 报警历史/审计日志/采样记录从第二行开始全部插不进去。
                    if (propertyInfo.Name == "Id" && (type == typeof(long) || type == typeof(int)))
                    {
                        columnInfo.IsPrimarykey = true;
                        columnInfo.IsIdentity = true;
                        // SQLite 的 AUTOINCREMENT 只允许出现在 "INTEGER PRIMARY KEY" 上：
                        // long 默认映射成 BIGINT，会直接建表失败（AUTOINCREMENT is only allowed on an INTEGER PRIMARY KEY）
                        columnInfo.DataType = "INTEGER";
                    }

                    // 可空属性必须显式建成可空列：SqlSugar 对 SQLite 默认把 DateTime?/string? 生成为 NOT NULL，
                    // 而 AlarmRecord.Cleared/Acked（升警时必为 null）、EventLogEntry.Operator/Detail 都可能为空，
                    // 结果是插入直接抛 NOT NULL constraint failed —— 报警历史/审计日志静默丢失。
                    if (!type.IsValueType || Nullable.GetUnderlyingType(type) != null)
                    {
                        columnInfo.IsNullable = true;
                    }
                }
            }
        });

        // SqlSugar 的 CodeFirst 只提供同步 API：放到线程池执行，避免占用调用方线程（启动期即 UI 线程）
        await Task.Run(() => db.CodeFirst.InitTables(typeof(SampleRecord), typeof(AlarmRecord), typeof(EventLogEntry)))
            .ConfigureAwait(false);

        // 旧库补列：AlarmRecord.GroupName（报警类别）是后加的字段，CodeFirst 对已有表的新增列
        // 依赖版本行为，这里做一次幂等兜底——列已存在时 SQLite 会直接报错，忽略即可。
        try
        {
            await db.Ado.ExecuteCommandAsync("ALTER TABLE AlarmRecord ADD COLUMN GroupName TEXT NULL;")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"AlarmRecord.GroupName 补列跳过（列已存在或表未建）: {ex.Message}");
        }

        // WAL：读操作不再阻塞写操作（journal_mode 是持久属性，写在数据库文件里）。
        // 单写者约束仍由 _writeGate 保证；busy_timeout 见 NormalizeConnectionString。
        try
        {
            await db.Ado.ExecuteCommandAsync("PRAGMA journal_mode=WAL;").ConfigureAwait(false);
            await db.Ado.ExecuteCommandAsync("PRAGMA synchronous=NORMAL;").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // PRAGMA 失败不应阻断仓储可用性：退回默认日志模式仍可正常读写
            System.Diagnostics.Debug.WriteLine($"设置 SQLite PRAGMA 失败: {ex.Message}");
        }

        _db = db;
    }

    /// <summary>
    /// 补默认连接参数：<c>Default Timeout</c> 由 Microsoft.Data.Sqlite 映射为
    /// <c>sqlite3_busy_timeout</c>，并发写时等待而非立即抛 database is locked。
    /// </summary>
    private static string NormalizeConnectionString(string connectionString)
    {
        if (connectionString.Contains("Default Timeout", StringComparison.OrdinalIgnoreCase))
            return connectionString;

        var trimmed = connectionString.TrimEnd();
        return (trimmed.EndsWith(';') ? trimmed : trimmed + ";") + "Default Timeout=30";
    }

    private async Task<SqlSugarScope> GetDbAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureInitializedAsync().WaitAsync(ct).ConfigureAwait(false);
        return _db ?? throw new InvalidOperationException("仓储初始化失败");
    }

    /// <summary>
    /// 写操作统一入口：登记在途写入（供 DrainAsync 收尾）→ 串行化 → 执行 → 出账。
    /// 登记发生在第一个 await 之前，因此调用方 fire-and-forget（不 await）也能被 DrainAsync 等到。
    /// </summary>
    private async Task<TResult> ExecuteWriteAsync<TResult>(Func<SqlSugarScope, Task<TResult>> write, CancellationToken ct)
    {
        using var pending = _pendingWrites.BeginScope();
        var db = await GetDbAsync(ct).ConfigureAwait(false);

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await write(db).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    public Task<int> InsertSamplesAsync(List<SampleRecord> records, CancellationToken ct = default)
        => records.Count == 0
            ? Task.FromResult(0)
            : ExecuteWriteAsync(db => db.Insertable(records).ExecuteCommandAsync(ct), ct);

    public async Task<List<SampleRecord>> QuerySamplesAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
    {
        var db = await GetDbAsync(ct).ConfigureAwait(false);
        var fromTs = UnixTime.ToSeconds(from);
        var toTs = UnixTime.ToSeconds(to);
        return await db.Queryable<SampleRecord>()
            .Where(s => s.Tag == tagName && s.Ts >= fromTs && s.Ts <= toTs)
            .OrderBy(s => s.Ts).ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 分桶降采样：每桶取最小/最大两个点（保留毛刺形态），整体时间正序。
    /// <para>
    /// 聚合在 SQLite 侧用窗口函数完成——历史趋势的跨度可能是数小时到数天，把整区间读进内存再抽稀会
    /// 白白搬回几万行；这里只回传受控行数（≤ 桶数×2）。无 (Tag,Ts) 索引时仍是全表扫描，
    /// 所以调用方（运行端）必须自行节制查询频率，并把耗时记进日志。
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<TrendSample>> QuerySamplesDownsampledAsync(
        string tagName, DateTime from, DateTime to, int maxPoints, CancellationToken ct = default)
    {
        if (maxPoints <= 0) return Array.Empty<TrendSample>();

        var fromTs = UnixTime.ToSeconds(from);
        var toTs = UnixTime.ToSeconds(to);
        if (toTs < fromTs) return Array.Empty<TrendSample>();

        var db = await GetDbAsync(ct).ConfigureAwait(false);

        // 每桶最多 2 点（min + max）→ 桶数取 maxPoints/2，保证总行数不超过 maxPoints 量级
        var buckets = Math.Max(1, maxPoints / 2);
        var span = Math.Max(toTs - fromTs, 1); // 单点区间（from==to）也要能查，避免除零

        // 桶号 = (Ts - from) * buckets / span（整数语义，向零截断）；窗口函数每个桶各挑 min/max 各一行
        const string sql = """
            WITH B AS (
                SELECT Ts, Value,
                       CAST((Ts - @fromTs) * @buckets / @span AS INTEGER) AS Bucket
                FROM SampleRecord
                WHERE Tag = @tag AND Ts >= @fromTs AND Ts <= @toTs
            ),
            R AS (
                SELECT Ts, Value,
                       ROW_NUMBER() OVER (PARTITION BY Bucket ORDER BY Value ASC,  Ts ASC) AS MinRank,
                       ROW_NUMBER() OVER (PARTITION BY Bucket ORDER BY Value DESC, Ts ASC) AS MaxRank
                FROM B
            )
            SELECT Ts, Value FROM R WHERE MinRank = 1 OR MaxRank = 1 ORDER BY Ts
            """;

        var rows = await db.Ado
            .SqlQueryAsync<SampleRecord>(sql, new { tag = tagName, fromTs, toTs, buckets, span })
            .WaitAsync(ct).ConfigureAwait(false);

        if (rows.Count == 0) return Array.Empty<TrendSample>();

        var result = new List<TrendSample>(rows.Count);
        foreach (var row in rows)
            result.Add(new TrendSample(row.Value, (long)Math.Round(row.Ts * 1000.0, MidpointRounding.AwayFromZero)));
        return result;
    }

    /// <summary>删除保留期之外的采样记录（只删采样表；报警历史/事件日志不受影响），返回删除行数。</summary>
    public Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct = default)
    {
        var cutoffTs = UnixTime.ToSeconds(cutoff);
        return ExecuteWriteAsync(db => db.Deleteable<SampleRecord>()
            .Where(s => s.Ts < cutoffTs)
            .ExecuteCommandAsync(ct), ct);
    }

    /// <summary>
    /// 插入报警历史并回填自增行 Id（<c>last_insert_rowid</c>）。
    /// 行 Id 是后续 CLEAR/ACK 精确定位的唯一依据——同一条报警会多次触发产生多行历史。
    /// </summary>
    public async Task<long> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
    {
        var id = await ExecuteWriteAsync(
            db => db.Insertable(record).ExecuteReturnBigIdentityAsync(), ct).ConfigureAwait(false);
        record.Id = id;
        return id;
    }

    /// <summary>
    /// 按行 Id 更新（Clear/Ack）。
    /// <para>
    /// 旧实现是 <c>WhereColumns(it =&gt; it.AlarmId)</c>：同一条报警多次触发的多行历史会被一起改写
    /// （确认时间/清除时间/操作员互相覆盖），历史报警显示出来的确认信息因此不可信。
    /// 行 Id 为 0 时（拿不到 Id 的旧调用方）退化为 AlarmId + Raised 组合匹配。
    /// </para>
    /// </summary>
    public Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
    {
        if (record.Id > 0)
        {
            return ExecuteWriteAsync(db => db.Updateable(record)
                .WhereColumns(it => it.Id)
                .ExecuteCommandAsync(ct), ct);
        }

        System.Diagnostics.Debug.WriteLine(
            $"[报警历史] 更新记录缺少行 Id，退化为 AlarmId+Raised 匹配：{record.AlarmId}@{record.Raised:O}");
        return ExecuteWriteAsync(db => db.Updateable(record)
            .WhereColumns(it => new { it.AlarmId, it.Raised })
            .ExecuteCommandAsync(ct), ct);
    }

    public async Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default)
    {
        var db = await GetDbAsync(ct).ConfigureAwait(false);
        var query = db.Queryable<AlarmRecord>()
            .Where(a => a.Raised >= from && a.Raised <= to);
        if (minPriority.HasValue)
            query = query.Where(a => a.Priority >= minPriority.Value);
        var rows = await query.OrderByDescending(a => a.Raised).ToListAsync(ct).ConfigureAwait(false);
        foreach (var row in rows) MarkTimesAsUtc(row);
        return rows;
    }

    /// <summary>
    /// SQLite 的 DateTime 列不保存 <see cref="DateTimeKind"/>（读回来是 Unspecified），
    /// 而写入方（驱动/报警评估器）用的都是 <c>DateTime.UtcNow</c>：
    /// 不显式标注 UTC，消费端 <c>ToLocalTime()</c> 会把它当本地时间再次换算，静默偏移一个时区差。
    /// </summary>
    private static void MarkTimesAsUtc(AlarmRecord record)
    {
        record.Raised = DateTime.SpecifyKind(record.Raised, DateTimeKind.Utc);
        if (record.Cleared.HasValue)
            record.Cleared = DateTime.SpecifyKind(record.Cleared.Value, DateTimeKind.Utc);
        if (record.Acked.HasValue)
            record.Acked = DateTime.SpecifyKind(record.Acked.Value, DateTimeKind.Utc);
    }

    /// <summary>
    /// 分页 + 过滤查询报警历史：过滤与分页全部下推到 SQLite（COUNT + ORDER BY Raised DESC + SKIP/TAKE），
    /// 长历史下不会把整表读进内存；<see cref="AlarmQuery.Take"/> ≤ 0 走导出路径（全量过滤结果）。
    /// </summary>
    public async Task<AlarmQueryResult> QueryAlarmsPagedAsync(AlarmQuery query, CancellationToken ct = default)
    {
        var db = await GetDbAsync(ct).ConfigureAwait(false);

        var q = db.Queryable<AlarmRecord>()
            .Where(a => a.Raised >= query.From && a.Raised <= query.To);

        if (!string.IsNullOrWhiteSpace(query.GroupName))
        {
            var group = query.GroupName.Trim();
            q = q.Where(a => a.GroupName == group);
        }

        if (query.MinPriority.HasValue)
            q = q.Where(a => a.Priority >= query.MinPriority.Value);

        q = query.AckFilter switch
        {
            AckFilter.Acked => q.Where(a => a.Acked != null),
            AckFilter.Unacked => q.Where(a => a.Acked == null),
            _ => q
        };

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            q = q.Where(a => a.Message.Contains(keyword));
        }

        // 总数要在分页之前取（分页后 Count 只会得到当前页行数）
        var total = await q.CountAsync(ct).ConfigureAwait(false);

        q = q.OrderByDescending(a => a.Raised);
        if (query.Skip > 0) q = q.Skip(query.Skip);
        if (query.Take > 0) q = q.Take(query.Take);

        var rows = await q.ToListAsync(ct).ConfigureAwait(false);
        foreach (var row in rows) MarkTimesAsUtc(row);
        return new AlarmQueryResult { Rows = rows, Total = total };
    }

    public Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default)
        => ExecuteWriteAsync(db => db.Insertable(entry).ExecuteCommandAsync(ct), ct);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_db is IDisposable disposable)
            disposable.Dispose();
        _writeGate.Dispose();
    }
}
