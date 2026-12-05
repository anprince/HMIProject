namespace Hmi.Automation;

/// <summary>
/// 「该连哪一个自动化端点」的判定逻辑——纯函数（无 IO，存活探测由调用方注入），
/// 因此可以进 <c>Hmi.Tests</c> 的覆盖率；协议层（<c>Hmi.Mcp</c>）只负责把结果与原因翻译成 JSON-RPC。
/// </summary>
/// <remarks>
/// 成功时返回命中的连接信息并把 <paramref name="reason"/> 置 null；失败时返回 null 并给出
/// **可自救的中文原因**——MCP 宿主会把工具里的异常替换成通用文案，用户与 agent 只能靠这几句话定位问题，
/// 所以原因里必须写清「去哪个文件的哪个字段改、改完是否要重启」。
/// </remarks>
public static class AutomationEndpointResolver
{
    /// <param name="role">显式角色（<c>studio</c> / <c>runtime</c>）；null / 空白 = 自动选择唯一存活者。</param>
    /// <param name="entries">本机已落盘的连接信息（可含已退出进程的残留条目）。</param>
    /// <param name="isAlive">进程存活探测（生产传 <see cref="AutomationTokenFile.IsProcessAlive"/>）。</param>
    /// <param name="reason">无法解析时的中文原因（含自救指引）。</param>
    public static AutomationTokenFileDto? Resolve(
        string? role,
        IReadOnlyList<AutomationTokenFileDto> entries,
        Func<int, bool> isAlive,
        out string? reason)
    {
        if (!string.IsNullOrWhiteSpace(role))
        {
            var normalized = AutomationRoles.Normalize(role);
            if (normalized is null)
            {
                reason = $"未知角色「{role}」：只支持 --role {AutomationRoles.Studio} 或 --role {AutomationRoles.Runtime}。";
                return null;
            }

            var match = entries.FirstOrDefault(e =>
                string.Equals(AutomationRoles.Normalize(e.Role), normalized, StringComparison.Ordinal));

            if (match is null)
            {
                reason = $"未找到{AutomationRoles.DisplayName(normalized)}的连接信息文件"
                       + $"（{AutomationTokenFile.PathFor(normalized)}）。{EnableHint(normalized)}";
                return null;
            }

            if (!isAlive(match.Pid))
            {
                reason = $"连接信息指向的{AutomationRoles.DisplayName(normalized)}进程 {match.Pid} 已退出"
                       + $"（残留文件）。{EnableHint(normalized)}";
                return null;
            }

            reason = null;
            return match;
        }

        var alive = entries.Where(e => isAlive(e.Pid)).ToArray();

        switch (alive.Length)
        {
            case 1:
                reason = null;
                return alive[0];

            case 0:
                reason = entries.Count == 0
                    ? $"未找到任何自动化连接信息文件。{EnableHint(AutomationRoles.Studio)}{EnableHint(AutomationRoles.Runtime)}"
                    : $"找到 {entries.Count} 份连接信息，但对应进程都已退出（残留文件）：{Describe(entries)}；重启目标会覆盖它们。";
                return null;

            default:
                reason = $"Studio 与运行端的自动化服务都在运行（{Describe(alive)}），"
                       + $"请用 --role {AutomationRoles.Studio} 或 --role {AutomationRoles.Runtime} 指定要连哪一个。";
                return null;
        }
    }

    /// <summary>某角色「怎么才能跑起来」的自救指引（各自成句、以句号结尾，便于直接拼接）。</summary>
    /// <remarks>CLI 的 <c>hmi studio --wait-ready</c> 超时提示也复用它——同一句指引只写一处。</remarks>
    public static string EnableHint(string role) => role switch
    {
        AutomationRoles.Runtime =>
            $"请启动运行端：它的自动化默认开启且只读，配置文件 {AutomationSettingsStore.PathFor(AutomationRoles.Runtime)}"
            + " 会在首次启动时生成（要写运行时变量需在 permissions 里加上 WriteRuntime 后重启）。",
        _ =>
            "请在 Studio 的「参数配置 → 自动化服务(MCP)」中启用（默认关闭）。",
    };

    private static string Describe(IEnumerable<AutomationTokenFileDto> entries)
        => string.Join(", ", entries.Select(e =>
            $"{AutomationRoles.Normalize(e.Role) ?? e.Role}(pid {e.Pid}, {e.Url})"));
}
