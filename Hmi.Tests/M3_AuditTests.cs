using Hmi.Core;
using Hmi.Engine;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>M3 审计日志测试——EventLog 持久化 + Auth 操作记录</summary>
public class M3_AuditTests
{
    private static string GetTempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"audit_test_{Guid.NewGuid():N}.db");

    /// <summary>
    /// Pooling=False：Microsoft.Data.Sqlite 默认池化连接，池会一直持有数据库文件句柄，
    /// 用例结束 Delete 就删不掉，临时目录里会堆 audit_test_*.db（实测已积 100+ 个）。
    /// </summary>
    private static string ConnectionString(string dbPath) => $"Data Source={dbPath};Pooling=False";

    private static void Cleanup(string dbPath)
    {
        // WAL 模式下还有 -wal / -shm 两个伴生文件
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(dbPath + suffix); } catch { }
        }
    }

    // ─── SQLite 持久化 ───

    [Fact]
    public async Task InsertEventLog_WritesToDatabase()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync(ConnectionString(dbPath));

            var entry = new EventLogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = "Audit",
                Module = "Auth",
                Message = "User 'admin' logged in",
                Operator = "admin",
                Detail = "Login"
            };

            var count = await repo.InsertEventLogAsync(entry);
            Assert.Equal(1, count);

            var rows = await QueryEventLogAsync(dbPath);
            var row = Assert.Single(rows);
            Assert.Equal("Audit", row.Level);
            Assert.Equal("admin", row.Operator);
            Assert.Equal("Login", row.Detail);
        }
        finally
        {
            Cleanup(dbPath);
        }
    }

    // ─── Auth 登录/登出触发审计 ───

    [Fact]
    public async Task Auth_LoginLogout_WritesAuditEntries()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync(ConnectionString(dbPath));

            var users = new List<User>
            {
                new User
                {
                    Username = "admin",
                    PasswordHash = UserAuth.HashPassword("pass123"),
                    SecurityLevel = 10,
                    Permissions = Permission.ViewScreen | Permission.WriteTag
                }
            };

            using var auth = new AuthService();
            auth.Initialize(users, 30, repo);

            Assert.True(auth.Login("admin", "pass123").Success);
            auth.Logout();

            // 审计写入是 fire-and-forget：必须等 Drain 完成后再查库，只"睡一会儿"什么也证明不了
            Assert.True(await repo.DrainAsync(TimeSpan.FromSeconds(5)), "审计写入未在超时内落库");

            var rows = await QueryEventLogAsync(dbPath);

            var login = Assert.Single(rows.Where(r => r.Detail == "Login").ToList());
            Assert.Equal("Auth", login.Module);
            Assert.Equal("Audit", login.Level);
            Assert.Equal("admin", login.Operator);
            Assert.Contains("Login success", login.Message);

            var logout = Assert.Single(rows.Where(r => r.Detail == "Logout").ToList());
            Assert.Equal("admin", logout.Operator);
            Assert.True(logout.Id > login.Id, "登出记录应排在登录记录之后");
        }
        finally
        {
            Cleanup(dbPath);
        }
    }

    [Fact]
    public async Task Auth_LoginFailure_WritesAuditEntries()
    {
        var dbPath = GetTempDbPath();
        try
        {
            using var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync(ConnectionString(dbPath));

            var users = new List<User>
            {
                new User
                {
                    Username = "admin",
                    PasswordHash = UserAuth.HashPassword("right"),
                    SecurityLevel = 10,
                    Permissions = Permission.ViewScreen
                }
            };

            using var auth = new AuthService();
            auth.Initialize(users, 30, repo);

            // 错误密码
            var result = auth.Login("admin", "wrong");
            Assert.False(result.Success);

            Assert.True(await repo.DrainAsync(TimeSpan.FromSeconds(5)), "审计写入未在超时内落库");

            var rows = await QueryEventLogAsync(dbPath);
            var failed = Assert.Single(rows.Where(r => r.Detail == "Login").ToList());
            Assert.Equal("Auth", failed.Module);
            Assert.Equal("admin", failed.Operator);
            Assert.Contains("wrong password", failed.Message);
        }
        finally
        {
            Cleanup(dbPath);
        }
    }

    // ─── 查库（仓储只有写入接口，审计内容只能从表里读回来验） ───

    private sealed record EventLogRow(long Id, string Level, string Module, string Message, string? Operator, string? Detail);

    private static async Task<List<EventLogRow>> QueryEventLogAsync(string dbPath)
    {
        await using var conn = new Microsoft.Data.Sqlite.SqliteConnection(ConnectionString(dbPath));
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Level, Module, Message, Operator, Detail FROM EventLogEntry ORDER BY Id;";
        await using var reader = await cmd.ExecuteReaderAsync();

        var rows = new List<EventLogRow>();
        while (await reader.ReadAsync())
        {
            rows.Add(new EventLogRow(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return rows;
    }
}
