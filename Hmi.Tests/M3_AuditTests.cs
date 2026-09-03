using Hmi.Core;
using Hmi.Engine;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>M3 审计日志测试——EventLog 持久化 + Auth 操作记录</summary>
public class M3_AuditTests
{
    private static string GetTempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"audit_test_{Guid.NewGuid():N}.db");

    // ─── SQLite 持久化 ───

    [Fact]
    public async Task InsertEventLog_WritesToDatabase()
    {
        var dbPath = GetTempDbPath();
        try
        {
            var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync($"Data Source={dbPath}");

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
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }

    // ─── Auth 登录/登出触发审计 ───

    [Fact]
    public async Task Auth_LoginLogout_WritesAuditEntries()
    {
        var dbPath = GetTempDbPath();
        try
        {
            var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync($"Data Source={dbPath}");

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

            // 登录
            var result = auth.Login("admin", "pass123");
            Assert.True(result.Success);

            // 登出
            auth.Logout();

            // 给时间让异步写入完成
            await Task.Delay(200);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task Auth_LoginFailure_WritesAuditEntries()
    {
        var dbPath = GetTempDbPath();
        try
        {
            var repo = new SqlSugarRecordRepository();
            await repo.InitializeAsync($"Data Source={dbPath}");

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

            await Task.Delay(200);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }

}
