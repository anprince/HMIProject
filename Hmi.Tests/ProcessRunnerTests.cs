using Hmi.Automation;

namespace Hmi.Tests;

public class ProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_CapturesStdoutAndExitCode()
    {
        var result = await ProcessRunner.RunAsync("cmd.exe", "/c echo hello-build", timeoutMs: 20000);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello-build", result.StdOut);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task RunAsync_Timeout_SetsFlagInsteadOfThrowing()
    {
        var result = await ProcessRunner.RunAsync(
            "cmd.exe", "/c ping -n 10 127.0.0.1 > nul", timeoutMs: 1500);

        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
    }

    [Fact]
    public async Task RunAsync_CapturesStderr()
    {
        var result = await ProcessRunner.RunAsync(
            "cmd.exe", "/c echo oops 1>&2", timeoutMs: 20000);

        Assert.Contains("oops", result.StdErr);
    }
}
