namespace Hmi.Automation;

/// <summary>
/// <c>dotnet build</c> / <c>dotnet test</c> 的结构化结果（不含序列化形态，两条通道各自取字段）。
/// </summary>
/// <param name="Error">参数校验失败的原因（非 null 时表示命令根本没被执行）。</param>
public sealed record BuildResult(
    bool Ok, int ExitCode, bool TimedOut, long ElapsedMs,
    int Warnings, int Errors, string Tail, string? Summary, string? Error);

/// <summary>
/// 构建/测试命令的唯一实现：MCP 的 <c>build</c> / <c>run_tests</c> 与 CLI 的 <c>hmi build</c> /
/// <c>hmi test</c> 都走这里，保证两条通道的判定口径（<c>-m:1</c>、配置白名单、尾部截断）完全一致。
/// </summary>
/// <remarks>
/// <c>-m:1</c> 不是优化而是硬性要求：WPF 并行构建存在 <c>_wpftmp</c> 竞态，
/// 会产生「InitializeComponent 不存在」这类假错误（见项目根 <c>CODEBUDDY.md</c>）。
/// </remarks>
public static class BuildRunner
{
    private const int MaxTailChars = 6000;

    /// <summary>构建解决方案或单个项目。默认 <c>Hmi.slnx -c Debug -m:1</c>。</summary>
    public static async Task<BuildResult> BuildAsync(
        string? target = null, string configuration = "Debug", CancellationToken ct = default)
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

        return new BuildResult(
            Ok: result.ExitCode == 0,
            ExitCode: result.ExitCode,
            TimedOut: result.TimedOut,
            ElapsedMs: result.ElapsedMs,
            Warnings: CountLines(result.StdOut, "warning"),
            Errors: CountLines(result.StdOut, "error"),
            Tail: Tail(result.StdOut),
            Summary: null,
            Error: null);
    }

    /// <summary>运行 xUnit 测试（可带 filter）。</summary>
    public static async Task<BuildResult> TestAsync(string? filter = null, CancellationToken ct = default)
    {
        var args = "test Hmi.Tests/Hmi.Tests.csproj -m:1";
        if (!string.IsNullOrWhiteSpace(filter))
        {
            if (filter.Contains('"', StringComparison.Ordinal))
                return Fail($"filter 不能包含引号: {filter}");
            args += $" --filter \"{filter}\"";
        }

        var result = await ProcessRunner.RunAsync("dotnet", args, timeoutMs: 900_000, ct: ct);

        return new BuildResult(
            Ok: result.ExitCode == 0,
            ExitCode: result.ExitCode,
            TimedOut: result.TimedOut,
            ElapsedMs: result.ElapsedMs,
            Warnings: 0,
            Errors: 0,
            Tail: Tail(result.StdOut),
            Summary: ExtractLine(result.StdOut, "已通过")
                  ?? ExtractLine(result.StdOut, "失败")
                  ?? ExtractLine(result.StdOut, "Passed!")
                  ?? ExtractLine(result.StdOut, "Failed!"),
            Error: null);
    }

    /// <summary><c>build</c> 的返回 JSON（字段名与历史 MCP 契约一致，不可改名）。</summary>
    public static string ToJson(BuildResult r) => r.Error != null
        ? AutomationJson.Serialize(new { ok = false, error = r.Error })
        : AutomationJson.Serialize(new
        {
            ok = r.Ok,
            exitCode = r.ExitCode,
            timedOut = r.TimedOut,
            elapsedMs = r.ElapsedMs,
            warnings = r.Warnings,
            errors = r.Errors,
            tail = r.Tail,
        });

    /// <summary><c>run_tests</c> 的返回 JSON（同上，字段名固定）。</summary>
    public static string TestToJson(BuildResult r) => r.Error != null
        ? AutomationJson.Serialize(new { ok = false, error = r.Error })
        : AutomationJson.Serialize(new
        {
            ok = r.Ok,
            exitCode = r.ExitCode,
            timedOut = r.TimedOut,
            elapsedMs = r.ElapsedMs,
            summary = r.Summary,
            tail = r.Tail,
        });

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

    private static BuildResult Fail(string message)
        => new(false, 0, false, 0, 0, 0, "", null, message);

    private static int CountLines(string text, string token)
        => text.Split('\n').Count(line => line.Contains(token, StringComparison.OrdinalIgnoreCase));

    private static string? ExtractLine(string text, string marker)
        => text.Split('\n').FirstOrDefault(line => line.Contains(marker, StringComparison.OrdinalIgnoreCase))?.Trim();

    private static string Tail(string text) => text.Length <= MaxTailChars ? text : text[^MaxTailChars..];
}
