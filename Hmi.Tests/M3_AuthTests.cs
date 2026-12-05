using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>M3 用户认证测试——IAuthService/AuthService 登录/登出/权限/超时</summary>
public class M3_AuthTests
{
    private static List<User> CreateTestUsers() => new()
    {
        new User
        {
            Username = "admin", DisplayName = "Admin", PasswordHash = UserAuth.HashPassword("admin123"),
            SecurityLevel = 10,
            Permissions = Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm
                | Permission.ManageRecipe | Permission.SystemConfig | Permission.ExitKiosk
        },
        new User
        {
            Username = "operator", DisplayName = "Operator", PasswordHash = UserAuth.HashPassword("op123"),
            SecurityLevel = 1,
            Permissions = Permission.ViewScreen
        },
        new User
        {
            Username = "disabled", DisplayName = "Disabled", PasswordHash = UserAuth.HashPassword("123"),
            SecurityLevel = 5, Enabled = false,
            Permissions = Permission.ViewScreen
        }
    };

    // ─── 基础登录/登出 ───

    [Fact]
    public void Login_Success_ReturnsUserInfo()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var result = auth.Login("admin", "admin123");

        Assert.True(result.Success);
        Assert.NotNull(result.User);
        Assert.Equal("admin", result.User!.Username);
        Assert.Equal(10, result.User.SecurityLevel);
        Assert.True(auth.IsLoggedIn);
        Assert.NotNull(auth.CurrentUser);
    }

    [Fact]
    public void Login_WrongPassword_ReturnsError()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var result = auth.Login("admin", "wrong");

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.False(auth.IsLoggedIn);
    }

    [Fact]
    public void Login_NonExistentUser_ReturnsError()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var result = auth.Login("ghost", "123");

        Assert.False(result.Success);
        Assert.Contains("用户名或密码错误", result.Error);
    }

    [Fact]
    public void Login_DisabledUser_ReturnsError()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var result = auth.Login("disabled", "123");

        Assert.False(result.Success);
        Assert.Contains("禁用", result.Error);
    }

    [Fact]
    public void Logout_ClearsSession()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("admin", "admin123");
        Assert.True(auth.IsLoggedIn);

        auth.Logout();

        Assert.False(auth.IsLoggedIn);
        Assert.Null(auth.CurrentUser);
    }

    // ─── 权限校验 ───

    [Fact]
    public void HasPermission_AdminHasAllFlags()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("admin", "admin123");

        Assert.True(auth.HasPermission(Permission.ViewScreen));
        Assert.True(auth.HasPermission(Permission.WriteTag));
        Assert.True(auth.HasPermission(Permission.AckAlarm));
        Assert.True(auth.HasPermission(Permission.ManageRecipe));
        Assert.True(auth.HasPermission(Permission.SystemConfig));
        Assert.True(auth.HasPermission(Permission.ExitKiosk));
    }

    [Fact]
    public void HasPermission_OperatorOnlyView()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("operator", "op123");

        Assert.True(auth.HasPermission(Permission.ViewScreen));
        Assert.False(auth.HasPermission(Permission.WriteTag));
        Assert.False(auth.HasPermission(Permission.ExitKiosk));
    }

    [Fact]
    public void HasPermission_NotLoggedIn_Fails()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        Assert.False(auth.HasPermission(Permission.ViewScreen));
        Assert.False(auth.HasPermission(Permission.WriteTag));
    }

    // ─── 安全级别 ───

    [Fact]
    public void HasSecurityLevel_ChecksAgainstCurrentUser()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("admin", "admin123");

        Assert.True(auth.HasSecurityLevel(10));   // exactly
        Assert.True(auth.HasSecurityLevel(5));     // below
        Assert.False(auth.HasSecurityLevel(11));   // above
    }

    [Fact]
    public void HasSecurityLevel_NotLoggedIn_Fails()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        Assert.False(auth.HasSecurityLevel(1));
        Assert.False(auth.HasSecurityLevel(0));
    }

    // ─── 会话超时 ───

    [Fact]
    public void Initialize_WithShortTimeout_DoesNotThrow()
    {
        using var auth = new AuthService();
        // 初始化时不应抛出异常（含较短超时配置）
        auth.Initialize(CreateTestUsers(), 5);
        auth.Login("admin", "admin123");
        Assert.True(auth.IsLoggedIn);
    }

    [Fact]
    public void Touch_ResetsSessionTimer()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("admin", "admin123");
        Assert.True(auth.IsLoggedIn);

        auth.Touch(); // 应不抛出异常且当前状态不变
        Assert.True(auth.IsLoggedIn);
    }

    // ─── Lock ───

    [Fact]
    public void Lock_HidesCurrentUser()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);
        auth.Login("admin", "admin123");

        auth.Lock();

        Assert.Null(auth.CurrentUser);
        Assert.False(auth.IsLoggedIn);
        // 权限应全部失效
        Assert.False(auth.HasPermission(Permission.ViewScreen));
    }

    // ─── 账户锁定（多次失败尝试） ───

    [Fact]
    public void Login_AccountLocked_AfterMaxFailedAttempts()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        // 连续 5 次失败
        for (int i = 0; i < 5; i++)
        {
            var r = auth.Login("admin", "wrong");
            Assert.False(r.Success);
        }

        // 第 6 次应该被锁定
        var result = auth.Login("admin", "admin123");
        Assert.False(result.Success);
        Assert.Contains("锁定", result.Error);
    }

    // ─── UserInfo 快照 ───

    [Fact]
    public void UserInfo_HasPermission_WorksCorrectly()
    {
        var ui = new UserInfo
        {
            Username = "test",
            Permissions = Permission.ViewScreen | Permission.AckAlarm
        };

        Assert.True(ui.HasPermission(Permission.ViewScreen));
        Assert.True(ui.HasPermission(Permission.AckAlarm));
        Assert.False(ui.HasPermission(Permission.WriteTag));
    }

    // ─── PBKDF2 验证 ───

    [Fact]
    public void UserAuth_HashAndVerify_Works()
    {
        var hash = UserAuth.HashPassword("test123");
        Assert.NotEmpty(hash);
        Assert.Contains(".", hash);

        Assert.True(UserAuth.VerifyPassword("test123", hash));
        Assert.False(UserAuth.VerifyPassword("wrong", hash));
    }

    // ─── 修改密码（运行端会话内生效，不回写工程） ───

    [Fact]
    public void ChangePassword_CorrectOldPassword_UpdatesHash()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var ok = auth.ChangePassword("operator", "op123", "new456", out var error);

        Assert.True(ok);
        Assert.Null(error);
        // 同一会话内验证：旧密码失效、新密码可登录（AuthService 持有同一批 User 实例）
        Assert.False(auth.Login("operator", "op123").Success);
        Assert.True(auth.Login("operator", "new456").Success);
    }

    [Fact]
    public void ChangePassword_WrongOldPassword_Rejected()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var ok = auth.ChangePassword("operator", "wrong-old", "new456", out var error);

        Assert.False(ok);
        Assert.Equal("当前密码错误", error);
        // 原密码仍可登录
        Assert.True(auth.Login("operator", "op123").Success);
    }

    [Fact]
    public void ChangePassword_EmptyNewPassword_Rejected()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var ok = auth.ChangePassword("operator", "op123", "", out var error);

        Assert.False(ok);
        Assert.Equal("新密码不能为空", error);
    }

    [Fact]
    public void ChangePassword_UnknownUser_Rejected()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var ok = auth.ChangePassword("ghost", "x", "y", out var error);

        Assert.False(ok);
        Assert.Equal("用户不存在", error);
    }

    // ─── 一次性凭证核验（退出系统等场景，不改变登录状态） ───

    [Fact]
    public void VerifyCredentials_ValidAdmin_Succeeds()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        Assert.True(auth.VerifyCredentials("admin", "admin123", Permission.SystemConfig));
        // 不改变登录状态
        Assert.False(auth.IsLoggedIn);
    }

    [Fact]
    public void VerifyCredentials_MissingPermission_Fails()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        // operator 没有 SystemConfig 权限
        Assert.False(auth.VerifyCredentials("operator", "op123", Permission.SystemConfig));
        // 但对 ViewScreen 权限核验通过
        Assert.True(auth.VerifyCredentials("operator", "op123", Permission.ViewScreen));
    }

    [Fact]
    public void VerifyCredentials_DisabledUser_Fails()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        Assert.False(auth.VerifyCredentials("disabled", "123", Permission.ViewScreen));
    }

    [Fact]
    public void VerifyCredentials_WrongPassword_Fails()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        Assert.False(auth.VerifyCredentials("admin", "wrong", Permission.SystemConfig));
    }

    // ─── 用户清单快照 ───

    [Fact]
    public void ListUsers_IncludesDisabled_ReflectsLevels()
    {
        using var auth = new AuthService();
        auth.Initialize(CreateTestUsers(), 30);

        var users = auth.ListUsers();

        Assert.Equal(3, users.Count);
        Assert.Contains(users, u => u.Username == "disabled" && !u.Enabled);
        Assert.Equal(10, users.First(u => u.Username == "admin").SecurityLevel);
        // 快照类型本身没有密码字段，这里确认不误带哈希文本
        Assert.All(users, u => Assert.IsType<UserInfo>(u));
    }

    // ─── 闲置自动登出（会话超时；tick 可注入以便秒级验证） ───

    [Fact]
    public async Task SessionTimeout_Expired_LogsOutAndFiresEvent()
    {
        using var auth = new AuthService { SessionTick = TimeSpan.FromMilliseconds(30) };
        var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        auth.OnSessionTimeout += () => fired.TrySetResult(true);
        auth.Initialize(CreateTestUsers(), 1); // 1 分钟超时 + 30ms tick ≈ 30ms 触发
        Assert.True(auth.Login("admin", "admin123").Success);

        var done = await Task.WhenAny(fired.Task, Task.Delay(3000)) == fired.Task;
        Assert.True(done, "会话超时事件未触发");
        Assert.False(auth.IsLoggedIn);
        Assert.Null(auth.CurrentUser);
    }

    [Fact]
    public async Task SessionTimeout_NonPositiveMinutes_Disables()
    {
        using var auth = new AuthService { SessionTick = TimeSpan.FromMilliseconds(20) };
        var fired = false;
        auth.OnSessionTimeout += () => fired = true;
        auth.Initialize(CreateTestUsers(), 0); // 0 = 不自动登出
        Assert.True(auth.Login("admin", "admin123").Success);

        await Task.Delay(200);
        Assert.False(fired);
        Assert.True(auth.IsLoggedIn);
    }

    [Fact]
    public async Task SessionTimeout_TouchPreventsLogout()
    {
        using var auth = new AuthService { SessionTick = TimeSpan.FromMilliseconds(40) };
        var fired = false;
        auth.OnSessionTimeout += () => fired = true;
        auth.Initialize(CreateTestUsers(), 3); // 3 个巡检周期不操作才超时
        Assert.True(auth.Login("admin", "admin123").Success);

        // 每 10ms Touch 一次（比 20ms 的 tick 更频繁，模拟持续操作）——
        // 闲置计数在两次 touch 之间最多 +1，永远到不了 3，不应超时
        for (var i = 0; i < 50; i++)
        {
            auth.Touch();
            await Task.Delay(10);
        }
        Assert.False(fired);
        Assert.True(auth.IsLoggedIn);
    }

    // ─── UserManager 公共校验（Studio 对话框与 MCP 工具共用） ───

    [Fact]
    public void UserManagerValidate_NoAdmin_Rejected()
    {
        var users = new List<User>
        {
            new() { Username = "op", Permissions = Permission.ViewScreen, Enabled = true },
        };

        Assert.NotNull(UserManager.Validate(users));
    }

    [Fact]
    public void UserManagerValidate_EnabledAdminAccepted()
    {
        var users = new List<User>
        {
            new() { Username = "admin", Permissions = Permission.SystemConfig, Enabled = true },
            new() { Username = "op", Permissions = Permission.ViewScreen, Enabled = true },
        };

        Assert.Null(UserManager.Validate(users));
    }

    [Fact]
    public void UserManagerValidate_DuplicateUsername_Rejected_IgnoringCase()
    {
        var users = new List<User>
        {
            new() { Username = "admin", Permissions = Permission.SystemConfig, Enabled = true },
            new() { Username = "ADMIN", Permissions = Permission.ViewScreen, Enabled = true },
        };

        var error = UserManager.Validate(users);
        Assert.NotNull(error);
        Assert.Contains("重复", error);
    }

    [Fact]
    public void UserManagerValidate_EmptyUsername_Rejected()
    {
        var users = new List<User>
        {
            new() { Username = "  ", Permissions = Permission.SystemConfig, Enabled = true },
        };

        Assert.NotNull(UserManager.Validate(users));
    }

    [Fact]
    public void UserManagerIsAdmin_RequiresEnabledAndSystemConfig()
    {
        Assert.True(UserManager.IsAdmin(new User { Enabled = true, Permissions = Permission.SystemConfig }));
        // 禁用的管理员不算数——会直接卡死退出/解锁
        Assert.False(UserManager.IsAdmin(new User { Enabled = false, Permissions = Permission.SystemConfig }));
        Assert.False(UserManager.IsAdmin(new User { Enabled = true, Permissions = Permission.ViewScreen }));
    }
}
