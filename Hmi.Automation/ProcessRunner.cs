using System.Diagnostics;
using System.Text;

namespace Hmi.Automation;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, long ElapsedMs);

/// <summary>
/// 外部命令执行封装：并行收集 stdout/stderr、带超时、**不抛异常**（超时以标志位返回）。
/// </summary>
/// <remarks>
/// 供 build / run_tests 这类长耗时工具使用——它们动辄几十秒，超时是常态而非异常，
/// 因此以 <see cref="ProcessResult.TimedOut"/> 表达，让工具层能返回结构化结果而不是错误。
/// </remarks>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        string arguments,
        int timeoutMs,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi };

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch { /* 已退出，忽略 */ }

            return new ProcessResult(-1, stdout.ToString(), stderr.ToString(), true, stopwatch.ElapsedMilliseconds);
        }

        return new ProcessResult(
            process.ExitCode, stdout.ToString(), stderr.ToString(), false, stopwatch.ElapsedMilliseconds);
    }
}
