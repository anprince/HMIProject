using System.ComponentModel;
using Hmi.Automation;
using ModelContextProtocol.Server;

namespace Hmi.Mcp.Tools;

/// <summary>
/// 进程外开发工具：构建与测试。放在离线 Server 里——不需要 Studio/Runtime 运行，
/// 也不需要 PLC。
/// </summary>
[McpServerToolType]
public static class DevTools
{
    private const int MaxTailChars = 6000;

    [McpServerTool, Description("构建解决方案或单个项目（默认 dotnet build Hmi.slnx -c Debug -m:1）。注意必须 -m:1：WPF 并行构建存在 _wpftmp 竞态")]
    public static async Task<string> build(
        [Description("可选：项目/解决方案路径，缺省 Hmi.slnx")] string? target = null,
        [Description("可选：配置，缺省 Debug")] string configuration = "Debug",
        CancellationToken ct = default)
    {
        var path = string.IsNullOrWhiteSpace(target) ? "Hmi.slnx" : target;

        // 参数直接拼命令行：内嵌引号会破坏引号包参（ProcessStartInfo 的 argv 解析），
        // 配置收白名单——两者都以结构化错误返回，而不是拼出一条语义不明的 dotnet 命令
        if (path.Contains('"', StringComparison.Ordinal))
            return Fail($"target 不能包含引号: {path}");
        if (!TryNormalizeConfiguration(configuration, out var config, out var configError))
            return Fail(configError!);

        var result = await ProcessRunner.RunAsync(
            "dotnet", $"build \"{path}\" -c {config} -m:1", timeoutMs: 600_000, ct: ct);

        return AutomationJson.Serialize(new
        {
            ok = result.ExitCode == 0,
            exitCode = result.ExitCode,
            timedOut = result.TimedOut,
            elapsedMs = result.ElapsedMs,
            warnings = CountLines(result.StdOut, "warning"),
            errors = CountLines(result.StdOut, "error"),
            tail = Tail(result.StdOut),
        });
    }

    [McpServerTool, Description("运行 xUnit 测试（可带 filter），返回通过/失败数与输出尾部")]
    public static async Task<string> run_tests(
        [Description("可选过滤器，如 FullyQualifiedName~AlarmTests")] string? filter = null,
        CancellationToken ct = default)
    {
        var args = "test Hmi.Tests/Hmi.Tests.csproj -m:1";
        if (!string.IsNullOrWhiteSpace(filter))
        {
            if (filter.Contains('"', StringComparison.Ordinal))
                return Fail($"filter 不能包含引号: {filter}");
            args += $" --filter \"{filter}\"";
        }

        var result = await ProcessRunner.RunAsync("dotnet", args, timeoutMs: 900_000, ct: ct);

        return AutomationJson.Serialize(new
        {
            ok = result.ExitCode == 0,
            exitCode = result.ExitCode,
            timedOut = result.TimedOut,
            elapsedMs = result.ElapsedMs,
            summary = ExtractLine(result.StdOut, "已通过")
                   ?? ExtractLine(result.StdOut, "失败")
                   ?? ExtractLine(result.StdOut, "Passed!")
                   ?? ExtractLine(result.StdOut, "Failed!"),
            tail = Tail(result.StdOut),
        });
    }

    /// <summary>配置收敛为 Debug/Release（大小写不敏感），防止拼进多余的 dotnet CLI 参数。</summary>
    private static bool TryNormalizeConfiguration(string configuration, out string normalized, out string? error)
    {
        normalized = "";
        error = null;

        if (string.Equals(configuration, "Debug", StringComparison.OrdinalIgnoreCase)) { normalized = "Debug"; return true; }
        if (string.Equals(configuration, "Release", StringComparison.OrdinalIgnoreCase)) { normalized = "Release"; return true; }

        error = $"不支持的配置 \"{configuration}\"（只接受 Debug / Release）";
        return false;
    }

    private static string Fail(string message)
        => AutomationJson.Serialize(new { ok = false, error = message });

    private static int CountLines(string text, string token)
        => text.Split('\n').Count(line => line.Contains(token, StringComparison.OrdinalIgnoreCase));

    private static string? ExtractLine(string text, string marker)
        => text.Split('\n').FirstOrDefault(line => line.Contains(marker, StringComparison.OrdinalIgnoreCase))?.Trim();

    private static string Tail(string text) => text.Length <= MaxTailChars ? text : text[^MaxTailChars..];
}
