using Hmi.Core;

namespace Hmi.Tests;

/// <summary>新建工程默认用户——账号配置、三级权限位与初始密码哈希</summary>
public class DefaultUsersTests
{
    [Fact]
    public void CreateDefaultUsers_ReturnsThreeUsersInFixedOrder()
    {
        var users = UserManager.CreateDefaultUsers();

        Assert.Equal(3, users.Count);
        Assert.Equal(new[] { "admin", "eng", "operator" }, users.Select(u => u.Username));
        Assert.Equal(new[] { "管理员", "工程师", "操作员" }, users.Select(u => u.DisplayName));
        Assert.Equal(new[] { 10, 5, 1 }, users.Select(u => u.SecurityLevel));
        Assert.All(users, u => Assert.True(u.Enabled));
    }

    [Fact]
    public void CreateDefaultUsers_PermissionsMatchThreeLevelModel()
    {
        var users = UserManager.CreateDefaultUsers();
        var admin = users[0];
        var eng = users[1];
        var op = users[2];

        // admin 与运行端「空用户表兜底管理员」逐位一致（不含 EditScreen）
        Assert.Equal(
            Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm
                | Permission.ManageRecipe | Permission.SystemConfig | Permission.ExitKiosk,
            admin.Permissions);
        Assert.Equal(
            Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm | Permission.ManageRecipe,
            eng.Permissions);
        Assert.Equal(
            Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm,
            op.Permissions);

        Assert.True(UserManager.IsAdmin(admin));
        Assert.False(UserManager.IsAdmin(eng));
        Assert.False(UserManager.IsAdmin(op));
    }

    [Fact]
    public void CreateDefaultUsers_PasswordsAreHashedAndVerifiable()
    {
        var users = UserManager.CreateDefaultUsers();

        // 哈希格式：Base64(salt).Base64(hash)
        Assert.All(users, u =>
        {
            var parts = u.PasswordHash.Split('.');
            Assert.Equal(2, parts.Length);
            Assert.False(string.IsNullOrWhiteSpace(parts[0]));
            Assert.False(string.IsNullOrWhiteSpace(parts[1]));
        });

        Assert.True(UserAuth.VerifyPassword("admin", users[0].PasswordHash));
        Assert.True(UserAuth.VerifyPassword("eng", users[1].PasswordHash));
        Assert.True(UserAuth.VerifyPassword("operator", users[2].PasswordHash));

        Assert.False(UserAuth.VerifyPassword("wrong", users[0].PasswordHash));
        Assert.False(UserAuth.VerifyPassword("wrong", users[1].PasswordHash));
        Assert.False(UserAuth.VerifyPassword("wrong", users[2].PasswordHash));
    }

    [Fact]
    public void CreateDefaultUsers_PassUserManagerValidation()
    {
        var users = UserManager.CreateDefaultUsers();

        Assert.Null(UserManager.Validate(users));
    }

    [Fact]
    public void CreateDefaultUsers_ReturnsFreshInstancesEachCall()
    {
        var first = UserManager.CreateDefaultUsers();
        var second = UserManager.CreateDefaultUsers();

        Assert.NotSame(first, second);
        Assert.NotSame(first[0], second[0]);
        // 每次调用重新加盐，同一个密码的哈希不应相同
        Assert.NotEqual(first[0].PasswordHash, second[0].PasswordHash);
    }
}
