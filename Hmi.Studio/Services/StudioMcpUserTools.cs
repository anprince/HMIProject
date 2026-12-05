using System.ComponentModel;
using Hmi.Automation;
using Hmi.Core;
using ModelContextProtocol.Server;

namespace Hmi.Studio.Services;

/// <summary>
/// 面向 MCP 的用户管理工具。读取走 <see cref="AutomationPermissions.Read"/>，
/// 增删改走 <see cref="AutomationPermissions.WriteProject"/>；与 Studio「用户管理」对话框
/// 共用 <see cref="UserManager.Validate"/> 同一套校验规则（用户名唯一 + 至少一个启用管理员）。
/// 用户变更与配方一致：整体替换 Project.Users + MarkDirty，不进撤销栈。
/// </summary>
[McpServerToolType]
public sealed class StudioMcpUserTools
{
    private readonly StudioAutomationHost _host;

    public StudioMcpUserTools(StudioAutomationHost host) => _host = host;

    private string Guard(string tool, AutomationPermissions required, object? args, Func<string> body)
    {
        var summary = AutomationAudit.Summarize(args);

        // 权限不足返回结构化拒绝：抛异常会被 MCP 宿主换成通用文案，Remedy 指引到不了 agent
        if (AutomationContext.Check(required) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            // 可预期的输入错误（没有打开工程等）结构化返回；其余异常照旧上抛
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }

    private static string PermissionNames(Permission p)
        => string.Join(", ", Enum.GetValues<Permission>().Where(v => (p & v) == v).Select(v => v.ToString()));

    private static bool TryParsePermissions(string? text, out Permission parsed, out string? error)
    {
        parsed = 0;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var raw in text.Split(',', ';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Enum.TryParse<Permission>(raw, true, out var flag) || flag == 0)
            {
                error = $"未知权限名 '{raw}'，可用：{string.Join(", ", Enum.GetNames<Permission>())}";
                return false;
            }
            parsed |= flag;
        }
        return true;
    }

    private static object ToDto(User u) => new
    {
        username = u.Username,
        displayName = u.DisplayName,
        securityLevel = u.SecurityLevel,
        permissions = PermissionNames(u.Permissions),
        enabled = u.Enabled,
        hasPassword = !string.IsNullOrEmpty(u.PasswordHash),
    };

    [McpServerTool, Description("列出工程用户（不含密码哈希）。Studio 用户管理对话框与 add/update/delete_user 共用同一份数据")]
    public string list_users()
        => Guard("list_users", AutomationPermissions.Read, null, () => _host.OnUi(() =>
        {
            var users = _host.CurrentProject?.Users
                ?? throw new InvalidOperationException("没有已打开的工程");
            return AutomationJson.Serialize(new { users = users.Select(ToDto).ToList(), total = users.Count });
        }));

    [McpServerTool, Description("新增用户。permissions 形如 \"ViewScreen, WriteTag, AckAlarm\"；securityLevel 0~10（0=匿名 1=操作员 5=工程师 10=管理员）。写工程但不进撤销栈，保存工程后生效")]
    public string add_user(
        [Description("用户名（非空、唯一，忽略大小写）")] string username,
        [Description("初始密码（明文入参，立即落 PBKDF2 哈希）")] string password,
        [Description("可选：显示名")] string? displayName = null,
        [Description("可选：安全级别 0~10，默认 1")] int securityLevel = 1,
        [Description("可选：权限位名称，逗号分隔，默认 ViewScreen")] string? permissions = null,
        [Description("可选：是否启用，默认 true")] bool enabled = true)
        // password 不进审计摘要（凭据字段由调用方直接剔除，不靠正则脱敏）
        => Guard("add_user", AutomationPermissions.WriteProject,
            new { username, displayName, securityLevel, permissions, enabled }, () => _host.OnUi(() =>
        {
            var project = _host.CurrentProject
                ?? throw new InvalidOperationException("没有已打开的工程");
            if (string.IsNullOrWhiteSpace(username))
                return Failure("用户名不能为空");
            if (string.IsNullOrEmpty(password))
                return Failure("必须提供初始密码");
            if (project.Users.Any(u => string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase)))
                return Failure($"用户名已存在: {username.Trim()}");
            if (!TryParsePermissions(permissions, out var perms, out var parseError))
                return Failure(parseError!);

            var user = new User
            {
                Username = username.Trim(),
                DisplayName = (displayName ?? username).Trim(),
                PasswordHash = UserAuth.HashPassword(password),
                SecurityLevel = Math.Clamp(securityLevel, 0, 10),
                Permissions = perms == 0 ? Permission.ViewScreen : perms,
                Enabled = enabled,
            };
            project.Users.Add(user);

            var invalid = UserManager.Validate(project.Users);
            if (invalid != null)
            {
                project.Users.Remove(user); // 不留半成品
                return Failure(invalid);
            }

            _host.ViewModel.MarkDirty();
            return AutomationJson.Serialize(new
            {
                ok = true,
                username = user.Username,
                securityLevel = user.SecurityLevel,
                permissions = PermissionNames(user.Permissions),
                message = $"用户 {user.Username} 已新增",
            });
        }));

    [McpServerTool, Description("修改已有用户：显示名/安全级别/权限/启用状态/密码均可选，只更新显式给出的字段。写工程但不进撤销栈")]
    public string update_user(
        [Description("要修改的用户名")] string username,
        [Description("可选：新显示名")] string? displayName = null,
        [Description("可选：新安全级别 0~10")] int? securityLevel = null,
        [Description("可选：新权限位名称，逗号分隔（整体替换）")] string? permissions = null,
        [Description("可选：启用/禁用")] bool? enabled = null,
        [Description("可选：新密码（明文入参，立即落 PBKDF2 哈希）")] string? password = null)
        // password 不进审计摘要
        => Guard("update_user", AutomationPermissions.WriteProject,
            new { username, displayName, securityLevel, permissions, enabled }, () => _host.OnUi(() =>
        {
            var project = _host.CurrentProject
                ?? throw new InvalidOperationException("没有已打开的工程");
            var user = project.Users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
            if (user == null)
                return Failure($"找不到用户: {username}");
            if (!TryParsePermissions(permissions, out var perms, out var parseError))
                return Failure(parseError!);

            // 先快照再落值：校验失败必须整体还原——否则「拒绝」了的改动会留在内存里，
            // 用户之后因别的原因保存工程时，非法状态（如最后一个启用管理员被降级）跟着落盘
            var snapshot = (user.DisplayName, user.SecurityLevel, user.Permissions, user.Enabled, user.PasswordHash);

            if (displayName != null) user.DisplayName = displayName.Trim();
            if (securityLevel.HasValue) user.SecurityLevel = Math.Clamp(securityLevel.Value, 0, 10);
            if (perms != 0) user.Permissions = perms;
            if (enabled.HasValue) user.Enabled = enabled.Value;
            if (!string.IsNullOrEmpty(password)) user.PasswordHash = UserAuth.HashPassword(password);

            var invalid = UserManager.Validate(project.Users);
            if (invalid != null)
            {
                user.DisplayName = snapshot.DisplayName;
                user.SecurityLevel = snapshot.SecurityLevel;
                user.Permissions = snapshot.Permissions;
                user.Enabled = snapshot.Enabled;
                user.PasswordHash = snapshot.PasswordHash;
                return Failure($"{invalid}（本次修改未应用，工程保持原样）");
            }

            _host.ViewModel.MarkDirty();
            return AutomationJson.Serialize(new { ok = true, username = user.Username, message = "用户已更新" });
        }));

    [McpServerTool, Description("删除用户。至少保留一个启用的管理员（拥有系统配置权限），否则拒绝")]
    public string delete_user(
        [Description("要删除的用户名")] string username)
        => Guard("delete_user", AutomationPermissions.WriteProject, new { username }, () => _host.OnUi(() =>
        {
            var project = _host.CurrentProject
                ?? throw new InvalidOperationException("没有已打开的工程");
            var user = project.Users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
            if (user == null)
                return Failure($"找不到用户: {username}");

            if (UserManager.IsAdmin(user) && !project.Users.Where(u => u != user).Any(UserManager.IsAdmin))
                return Failure("不能删除最后一个管理员（启用且拥有系统配置权限）");

            project.Users.Remove(user);
            _host.ViewModel.MarkDirty();
            return AutomationJson.Serialize(new { ok = true, username = user.Username, message = "用户已删除" });
        }));

    private static string Failure(string message)
        => AutomationJson.Serialize(new { ok = false, error = message });
}
