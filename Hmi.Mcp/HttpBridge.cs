// UseWPF 项目的隐式 using 不含 System.IO / System.Net.Http / System.Text
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Hmi.Automation;

namespace Hmi.Mcp;

/// <summary>
/// stdio → HTTP 转发模式（<c>Hmi.Mcp.exe --http-bridge [--role studio|runtime]</c>）：
/// 把只支持 stdio 的 MCP 客户端接到运行中的 Studio / Runtime 内嵌端点上。
/// </summary>
/// <remarks>
/// <para>
/// 为什么不写成 PowerShell 脚本：让客户端去 spawn 脚本要额外押注「PowerShell 版本 / 执行策略 /
/// 文件编码 / curl 存在」四件事，任何一环不满足都表现为"工具连不上"且现场极难定位
/// （实测：PS 5.1 按 ANSI 读 UTF-8 无 BOM 的脚本会把中文注释解码成乱码并直接语法报错；
/// 本机 <c>pwsh</c> 还解析到 WindowsApps 的 MSIX 别名）。做成 exe 的参数后，
/// 客户端只需 spawn 一个已构建好的可执行文件。
/// </para>
/// <para>
/// 目标定位交给 <see cref="AutomationEndpointResolver"/>（可单测）：带 <c>--role</c> 时连该角色，
/// 不带时要求「唯一存活」——两端同时在跑必须显式指定，而不是随机挑一个让调用方误判。
/// </para>
/// <para>
/// 目标不可达时的降级策略：<c>initialize</c> 与 <c>tools/list</c> 仍返回**合法响应**
/// （空工具表），只有真正调用工具才报带原因的错误。否则客户端在 Studio 未启动时会把整个
/// server 标成失败（红色），用户会误以为配置写错了。
/// </para>
/// </remarks>
internal static class HttpBridge
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private const string ReloadHint = "启用（或重启）目标后需重载本 MCP server，才能列出它的工具。";

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryParseRole(args, out var role, out var error))
        {
            // 参数错误快速失败：静默回落到「自动选择」会连到与用户预期不同的目标
            Console.Error.WriteLine($"[hmi-bridge] {error}");
            return 2;
        }

        Console.Error.WriteLine(role is null
            ? $"[hmi-bridge] ready (stdio -> http, auto). 连接信息目录: {AutomationTokenFile.DirectoryPath}"
            : $"[hmi-bridge] ready (stdio -> http, role={role}). 连接信息: {AutomationTokenFile.PathFor(role)}");

        using var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        var stdout = Console.Out;

        while (true)
        {
            var line = await reader.ReadLineAsync();
            if (line is null) break;                                   // 客户端关闭 stdin → 正常退出
            if (string.IsNullOrWhiteSpace(line)) continue;

            var idToken = ExtractId(line);

            try
            {
                var connection = TryGetLiveConnection(role, out var unavailableReason);

                if (connection is null)
                {
                    HandleUnreachable(stdout, role, ExtractMethod(line), idToken, unavailableReason!);
                    continue;
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, connection.Url);
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {connection.Token}");
                request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
                request.Content = new StringContent(line, Encoding.UTF8, "application/json");

                using var response = await Http.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();

                var messages = ExtractSseMessages(body);

                if (messages.Count > 0)
                {
                    // 一响应多事件（如进度通知 + 最终结果）时逐条输出，每条占一行——
                    // stdio 传输是按行分帧的 JSON-RPC，合并输出会把两条消息粘成非法的一行
                    foreach (var message in messages)
                    {
                        await stdout.WriteLineAsync(message);
                    }
                    await stdout.FlushAsync();
                }
                else if (idToken is not null)
                {
                    // 通知类请求服务端本就不回内容（HTTP 202）；有 id 却拿不到数据才是异常
                    ReplyError(stdout, idToken, response.IsSuccessStatusCode
                        ? "服务端返回空响应"
                        : $"端点返回 HTTP {(int)response.StatusCode}: {Truncate(body, 200)}");
                }
            }
            catch (Exception ex)
            {
                ReplyError(stdout, idToken, ex.Message);
            }
        }

        return 0;
    }

    /// <summary>解析 <c>--role X</c> / <c>--role=X</c>；非法值直接判失败（不静默回落）。</summary>
    private static bool TryParseRole(string[] args, out string? role, out string? error)
    {
        role = null;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string value;

            if (arg == "--role")
            {
                if (i + 1 >= args.Length)
                {
                    error = $"--role 缺少取值（应为 --role {AutomationRoles.Studio} 或 --role {AutomationRoles.Runtime}）。";
                    return false;
                }

                value = args[++i];
            }
            else if (arg.StartsWith("--role=", StringComparison.Ordinal))
            {
                value = arg["--role=".Length..];
            }
            else
            {
                continue;
            }

            if (!AutomationRoles.IsKnown(value))
            {
                error = $"未知角色「{value}」：只支持 --role {AutomationRoles.Studio} 或 --role {AutomationRoles.Runtime}。";
                return false;
            }

            role = AutomationRoles.Normalize(value);
        }

        return true;
    }

    /// <summary>按角色发现存活的目标（判定逻辑在 Hmi.Automation，可单测）。</summary>
    private static AutomationTokenFileDto? TryGetLiveConnection(string? role, out string? reason)
        => AutomationEndpointResolver.Resolve(
            role, AutomationTokenFile.ReadAll(), AutomationTokenFile.IsProcessAlive, out reason);

    /// <summary>目标不可达：握手类请求仍给合法响应，其余给带原因的 JSON-RPC 错误。</summary>
    private static void HandleUnreachable(TextWriter stdout, string? role, string? method, string? idToken, string reason)
    {
        Console.Error.WriteLine($"[hmi-bridge] {reason}（method={method ?? "?"}）");

        switch (method)
        {
            case "initialize":
                ReplyResult(stdout, idToken,
                    "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}}," +
                    $"\"serverInfo\":{{\"name\":\"{ServerName(role)}\",\"version\":\"1.0.0\"}}}}");
                break;

            case "tools/list":
                ReplyResult(stdout, idToken, "{\"tools\":[]}");
                break;

            case null:
                break;   // 无法识别方法名（畸形请求）：不回带，只记 stderr
            default:
                // reason 自带句末标点，这里先削掉再拼，避免出现「。。」
                ReplyError(stdout, idToken, $"{reason.TrimEnd('。')}。{ReloadHint}");
                break;
        }
    }

    /// <summary>
    /// 客户端里显示的 server 名：指了角色就带上角色（便于对症排错）；自动模式沿用旧条目名并标注 auto，
    /// 这样仍配着单条目 `hmi-automation` 的老配置能一眼看出自己处在自动模式。
    /// </summary>
    private static string ServerName(string? role)
        => role is null ? "hmi-automation (bridge, auto)" : $"hmi-{role} (bridge)";

    /// <summary>
    /// 取请求 id 的**原始 JSON 文本**（数字 / 字符串都保持原样，字符串带引号）——
    /// 回带时直接拼进 JSON，所以不能用 <c>ToString()</c>（那会丢掉字符串的引号，拼出非法 JSON）。
    /// 没有 id（通知类消息）返回 null。
    /// </summary>
    private static string? ExtractId(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.TryGetProperty("id", out var id) ? id.GetRawText() : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractMethod(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.TryGetProperty("method", out var method)
                   && method.ValueKind == JsonValueKind.String
                ? method.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从 Streamable HTTP 的 SSE 响应体里抽出各事件的 data 载荷（`event: message` + `data: {...}`）。
    /// </summary>
    /// <remarks>
    /// 按 SSE 规范处理：空行分隔事件；事件内多个 data 行以换行拼接。
    /// 拼接后去掉换行再输出——JSON 字符串里不允许裸换行，载荷里的换行只可能出现在
    /// token 之间的排版位置（紧凑 JSON 没有），去掉不会改变语义，但能保证单行分帧。
    /// </remarks>
    private static List<string> ExtractSseMessages(string body)
    {
        var messages = new List<string>();
        var dataLines = new List<string>();

        void Flush()
        {
            if (dataLines.Count == 0) return;
            var joined = string.Join("\n", dataLines)
                .Replace("\r", "", StringComparison.Ordinal)
                .Replace("\n", "", StringComparison.Ordinal);
            if (joined.Length > 0) messages.Add(joined);
            dataLines.Clear();
        }

        foreach (var raw in body.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            if (text.StartsWith("data:", StringComparison.Ordinal))
                dataLines.Add(text.AsSpan("data:".Length).TrimStart().ToString());
            else if (text.Length == 0)
                Flush();   // 空行 = 事件边界
        }

        Flush();   // 结尾无空行的事件也要收
        return messages;
    }

    private static void ReplyResult(TextWriter stdout, string? idToken, string resultJson)
    {
        if (idToken is null) return;

        stdout.WriteLine($"{{\"jsonrpc\":\"2.0\",\"id\":{idToken},\"result\":{resultJson}}}");
        stdout.Flush();
    }

    private static void ReplyError(TextWriter stdout, string? idToken, string message)
    {
        if (idToken is null)
        {
            Console.Error.WriteLine($"[hmi-bridge] {message}");   // 通知类消息出错只记 stderr
            return;
        }

        var escaped = JsonSerializer.Serialize($"hmi bridge: {message}");
        stdout.WriteLine($"{{\"jsonrpc\":\"2.0\",\"id\":{idToken},\"error\":{{\"code\":-32000,\"message\":{escaped}}}}}");
        stdout.Flush();
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";
}
