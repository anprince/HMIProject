namespace Hmi.Core;

/// <summary>
/// 用户列表的公共规则——Studio 用户管理对话框与 MCP 用户工具共用，
/// 保证「界面上存不进去的」和「工具里写不进去的」是同一套约束；
/// 同时提供新建工程的默认账号工厂（见 <see cref="CreateDefaultUsers"/>）。
/// </summary>
public static class UserManager
{
    /// <summary>是否为有效管理员：启用且拥有 SystemConfig 权限。</summary>
    public static bool IsAdmin(User u)
        => u.Enabled && (u.Permissions & Permission.SystemConfig) != 0;

    /// <summary>
    /// 新建工程的默认账号：admin（管理员）/ eng（工程师）/ operator（操作员）三级权限。
    /// 初始密码为账号名，经 PBKDF2 哈希后写入；上线前应提示用户改密。
    /// 顺序固定为 admin、eng、operator，便于界面展示与测试断言。
    /// admin 的权限位与运行端「空用户表兜底管理员」逐位一致：不含 EditScreen，
    /// 该位是设计端概念，用户管理界面也不展示。
    /// </summary>
    public static List<User> CreateDefaultUsers() => new()
    {
        new User
        {
            Username = "admin",
            DisplayName = "管理员",
            PasswordHash = UserAuth.HashPassword("admin"),
            SecurityLevel = 10,
            Permissions = Permission.ViewScreen | Permission.WriteTag
                | Permission.AckAlarm | Permission.ManageRecipe
                | Permission.SystemConfig | Permission.ExitKiosk,
            Enabled = true,
        },
        new User
        {
            Username = "eng",
            DisplayName = "工程师",
            PasswordHash = UserAuth.HashPassword("eng"),
            SecurityLevel = 5,
            Permissions = Permission.ViewScreen | Permission.WriteTag
                | Permission.AckAlarm | Permission.ManageRecipe,
            Enabled = true,
        },
        new User
        {
            Username = "operator",
            DisplayName = "操作员",
            PasswordHash = UserAuth.HashPassword("operator"),
            SecurityLevel = 1,
            Permissions = Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm,
            Enabled = true,
        },
    };

    /// <summary>
    /// 校验整份用户列表。返回 null 表示合法；否则返回可直接展示给调用方的错误信息。
    /// 规则：用户名非空且唯一（忽略大小写）；非空列表至少保留一个启用的管理员——
    /// 否则可能出现「删光了能进系统配置的人」，运行端退出/解锁全部被卡死。
    /// 空列表合法：运行端对空用户表会启用内置默认管理员（admin/admin），这是既有的兜底约定。
    /// </summary>
    public static string? Validate(IEnumerable<User> users)
    {
        var list = users.ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in list)
        {
            if (string.IsNullOrWhiteSpace(u.Username))
                return "用户名不能为空";
            if (!seen.Add(u.Username.Trim()))
                return $"用户名重复: {u.Username.Trim()}";
        }
        if (list.Count == 0) return null;
        return list.Any(IsAdmin) ? null : "至少保留一个启用的管理员（拥有系统配置权限）";
    }
}
