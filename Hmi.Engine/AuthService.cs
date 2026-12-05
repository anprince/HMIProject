using System.Collections.Concurrent;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>用户认证服务——PBKDF2 验证 + 会话超时 + 权限校验 + 审计日志</summary>
public sealed class AuthService : IAuthService
{
    private readonly ConcurrentDictionary<string, User> _users = new();
    private User? _currentUser;
    private UserInfo? _currentUserInfo;
    private int _sessionTimeoutMinutes;
    private int _idleMinutes;
    private IDataRecordRepository? _repository;
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private bool _locked;
    private int _failedAttempts;
    private DateTime _lastFailTime;

    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    public UserInfo? CurrentUser => _locked ? null : _currentUserInfo;
    public bool IsLoggedIn => _currentUserInfo != null && !_locked;

    public event Action<UserInfo?>? OnUserChanged;
    public event Action? OnSessionTimeout;

    /// <summary>
    /// 超时巡检周期。生产固定 1 分钟；单元测试注入更短的间隔以秒级验证超时逻辑。
    /// </summary>
    internal TimeSpan SessionTick { get; set; } = TimeSpan.FromMinutes(1);

    public void Initialize(IEnumerable<User> users, int sessionTimeoutMinutes, IDataRecordRepository? repository = null)
    {
        _users.Clear();
        foreach (var u in users)
            _users[u.Username] = u;
        _sessionTimeoutMinutes = sessionTimeoutMinutes;
        _repository = repository;

        // 先清理旧的定时器，防止重复调用泄漏
        _cts?.Cancel();
        _cts?.Dispose();
        _timer?.Dispose();

        // 启动会话超时巡检（<=0 = 不自动登出，循环空转）
        _cts = new CancellationTokenSource();
        _timer = new PeriodicTimer(SessionTick);
        _ = SessionLoopAsync(_cts.Token);
    }

    public LoginResult Login(string username, string password)
    {
        // 检查是否被锁定
        if (_failedAttempts >= MaxFailedAttempts &&
            (DateTime.UtcNow - _lastFailTime).TotalMinutes < LockoutMinutes)
        {
            LogAudit("Login", $"Login blocked: account locked ({_failedAttempts} failures)", username);
            return LoginResult.Fail($"账户已锁定，请 {LockoutMinutes} 分钟后重试");
        }

        // 查找用户
        if (!_users.TryGetValue(username, out var user))
        {
            RecordFailedAttempt();
            LogAudit("Login", "Login failed: user not found", username);
            return LoginResult.Fail("用户名或密码错误");
        }

        if (!user.Enabled)
        {
            LogAudit("Login", "Login failed: user disabled", username);
            return LoginResult.Fail("账户已被禁用");
        }

        // 验证密码
        if (!UserAuth.VerifyPassword(password, user.PasswordHash))
        {
            RecordFailedAttempt();
            LogAudit("Login", "Login failed: wrong password", username);
            return LoginResult.Fail("用户名或密码错误");
        }

        // 登录成功
        _failedAttempts = 0;
        _currentUser = user;
        _currentUserInfo = new UserInfo
        {
            Username = user.Username,
            DisplayName = user.DisplayName,
            SecurityLevel = user.SecurityLevel,
            Permissions = user.Permissions
        };
        _locked = false;
        _idleMinutes = 0;

        LogAudit("Login", $"Login success (Level={user.SecurityLevel})", username);
        OnUserChanged?.Invoke(_currentUserInfo);
        return LoginResult.Ok(_currentUserInfo);
    }

    public void Logout()
    {
        if (_currentUserInfo != null)
        {
            LogAudit("Logout", "User logged out", _currentUserInfo.Username);
        }
        ClearSession();
        OnUserChanged?.Invoke(null);
    }

    public void Lock()
    {
        if (_currentUserInfo == null) return;
        _locked = true;
        LogAudit("Lock", "Session locked", _currentUserInfo.Username);
        OnUserChanged?.Invoke(null);
    }

    public bool HasPermission(Permission permission) =>
        _currentUserInfo != null && !_locked && _currentUserInfo.HasPermission(permission);

    public bool HasSecurityLevel(int requiredLevel) =>
        _currentUserInfo != null && !_locked && _currentUserInfo.SecurityLevel >= requiredLevel;

    public bool VerifyCredentials(string username, string password, Permission required)
    {
        if (!_users.TryGetValue(username, out var user))
        {
            LogAudit("Verify", "Credential verify failed: user not found", username);
            return false;
        }
        if (!user.Enabled || (user.Permissions & required) != required)
        {
            LogAudit("Verify", $"Credential verify failed: disabled or missing {required}", username);
            return false;
        }
        var ok = UserAuth.VerifyPassword(password, user.PasswordHash);
        LogAudit("Verify", ok ? "Credential verify ok" : "Credential verify failed: wrong password", username);
        return ok;
    }

    public void Touch()
    {
        _idleMinutes = 0;
    }

    private async Task SessionLoopAsync(CancellationToken ct)
    {
        try
        {
            while (_timer != null && await _timer.WaitForNextTickAsync(ct))
            {
                // 超时分钟数 <=0：不自动登出（对齐威纶通 LW-9082 "0=禁用"的语义）
                if (_sessionTimeoutMinutes <= 0) continue;
                if (_currentUserInfo == null || _locked) continue;

                _idleMinutes++;
                if (_idleMinutes >= _sessionTimeoutMinutes)
                {
                    var username = _currentUserInfo.Username;
                    LogAudit("Session", $"Session timeout after {_idleMinutes}min", username);
                    ClearSession();
                    OnSessionTimeout?.Invoke();
                    OnUserChanged?.Invoke(null);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void ClearSession()
    {
        _currentUser = null;
        _currentUserInfo = null;
        _locked = false;
        _idleMinutes = 0;
    }

    public bool ChangePassword(string username, string currentPassword, string newPassword, out string? error)
    {
        error = null;
        if (!_users.TryGetValue(username, out var user))
        {
            error = "用户不存在";
            return false;
        }
        if (!UserAuth.VerifyPassword(currentPassword, user.PasswordHash))
        {
            LogAudit("ChangePassword", "Change password failed: wrong current password", username);
            error = "当前密码错误";
            return false;
        }
        if (string.IsNullOrEmpty(newPassword))
        {
            error = "新密码不能为空";
            return false;
        }

        user.PasswordHash = UserAuth.HashPassword(newPassword);
        LogAudit("ChangePassword", "Password changed", username);
        return true;
    }

    public IReadOnlyList<UserInfo> ListUsers()
        => _users.Values
            .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .Select(u => new UserInfo
            {
                Username = u.Username,
                DisplayName = u.DisplayName,
                SecurityLevel = u.SecurityLevel,
                Permissions = u.Permissions,
                Enabled = u.Enabled
            })
            .ToList();

    private void RecordFailedAttempt()
    {
        _failedAttempts++;
        _lastFailTime = DateTime.UtcNow;
    }

    private void LogAudit(string action, string message, string? username)
    {
        try
        {
            _ = _repository?.InsertEventLogAsync(new EventLogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = "Audit",
                Module = "Auth",
                Message = message,
                Operator = username,
                Detail = action
            });
        }
        catch { /* 审计日志失败不影响主流程 */ }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _timer?.Dispose();
        _currentUser = null;
        _currentUserInfo = null;
    }
}
