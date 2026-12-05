namespace Hmi.Engine;

/// <summary>登录结果</summary>
public sealed class LoginResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }       // 失败原因
    public UserInfo? User { get; set; }       // 成功时返回用户信息

    public static LoginResult Ok(UserInfo u) => new() { Success = true, User = u };
    public static LoginResult Fail(string reason) => new() { Success = false, Error = reason };
}

/// <summary>用户信息快照——不含密码，用于 UI 展示和权限判断</summary>
public sealed class UserInfo
{
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int SecurityLevel { get; set; }
    public Core.Permission Permissions { get; set; }
    public bool Enabled { get; set; } = true;

    public bool HasPermission(Core.Permission p) => (Permissions & p) == p;
}

/// <summary>用户认证服务接口——管理登录/登出/会话超时/权限校验</summary>
public interface IAuthService : IDisposable
{
    /// <summary>当前已登录用户（null = 未登录/匿名）</summary>
    UserInfo? CurrentUser { get; }

    /// <summary>是否有用户已登录</summary>
    bool IsLoggedIn { get; }

    /// <summary>用户状态变更事件（登录/登出/超时）</summary>
    event Action<UserInfo?>? OnUserChanged;

    /// <summary>会话超时事件——UI 应显示登录画面</summary>
    event Action? OnSessionTimeout;

    /// <summary>初始化用户列表并启动会话超时定时器</summary>
    void Initialize(IEnumerable<Core.User> users, int sessionTimeoutMinutes, Core.IDataRecordRepository? repository = null);

    /// <summary>登录——验证用户名密码</summary>
    LoginResult Login(string username, string password);

    /// <summary>登出当前用户</summary>
    void Logout();

    /// <summary>检查当前用户是否拥有指定权限</summary>
    bool HasPermission(Core.Permission permission);

    /// <summary>检查当前用户安全级别是否满足要求</summary>
    bool HasSecurityLevel(int requiredLevel);

    /// <summary>
    /// 一次性凭证核验（不改变当前登录状态）——退出系统确认等场景：
    /// 要求输入的账号启用且持有指定权限、密码正确。失败写审计。
    /// </summary>
    bool VerifyCredentials(string username, string password, Core.Permission required);

    /// <summary>重置会话超时计时器（用户交互时调用）</summary>
    void Touch();

    /// <summary>强制锁定会话（屏保/手动锁定）</summary>
    void Lock();

    /// <summary>
    /// 修改用户密码（验证旧密码后更新内存中的哈希并写审计）。
    /// 只改当前进程内存——不回写工程文件，Studio 端修改密码才是持久修改。
    /// </summary>
    bool ChangePassword(string username, string currentPassword, string newPassword, out string? error);

    /// <summary>用户数据库快照（仅展示字段，不含密码哈希）。含禁用用户。</summary>
    IReadOnlyList<UserInfo> ListUsers();
}
