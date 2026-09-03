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
}
