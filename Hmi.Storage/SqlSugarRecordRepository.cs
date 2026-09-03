using Hmi.Core;
using SqlSugar;

namespace Hmi.Storage;

/// <summary>数据记录仓库——SqlSugar 实现</summary>
public sealed class SqlSugarRecordRepository : IDataRecordRepository
{
    private SqlSugarClient? _db;

    public Task InitializeAsync(string connectionString, CancellationToken ct = default)
    {
        _db = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = connectionString,
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                EntityService = (propertyInfo, columnInfo) =>
                {
                    // B12: 为 Id 属性配置主键（SQLite INTEGER PRIMARY KEY 默认自增）
                    if (propertyInfo.Name == "Id" && (propertyInfo.PropertyType == typeof(long) || propertyInfo.PropertyType == typeof(int)))
                    {
                        columnInfo.IsPrimarykey = true;
                    }
                }
            }
        });

        // Ensure tables
        _db.CodeFirst.InitTables(typeof(SampleRecord), typeof(AlarmRecord), typeof(EventLogEntry));
        return Task.CompletedTask;
    }

    public async Task<int> InsertSamplesAsync(List<SampleRecord> records, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        return await _db.Insertable(records).ExecuteCommandAsync();
    }

    public async Task<List<SampleRecord>> QuerySamplesAsync(string tagName, DateTime from, DateTime to, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        var fromTs = new DateTimeOffset(from).ToUnixTimeSeconds();
        var toTs = new DateTimeOffset(to).ToUnixTimeSeconds();
        return await _db.Queryable<SampleRecord>()
            .Where(s => s.Tag == tagName && s.Ts >= fromTs && s.Ts <= toTs)
            .OrderBy(s => s.Ts).ToListAsync(ct);
    }

    public async Task<int> InsertAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        return await _db.Insertable(record).ExecuteCommandAsync();
    }

    public async Task<int> UpdateAlarmRecordAsync(AlarmRecord record, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        return await _db.Updateable(record)
            .WhereColumns(it => it.AlarmId)
            .ExecuteCommandAsync();
    }

    public async Task<List<AlarmRecord>> QueryAlarmsAsync(DateTime from, DateTime to, int? minPriority = null, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        var query = _db.Queryable<AlarmRecord>()
            .Where(a => a.Raised >= from && a.Raised <= to);
        if (minPriority.HasValue)
            query = query.Where(a => a.Priority >= minPriority.Value);
        return await query.OrderByDescending(a => a.Raised).ToListAsync(ct);
    }

    public async Task<int> InsertEventLogAsync(EventLogEntry entry, CancellationToken ct = default)
    {
        if (_db == null) throw new InvalidOperationException("Not initialized");
        return await _db.Insertable(entry).ExecuteCommandAsync();
    }
}
