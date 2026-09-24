using Hmi.Automation;

namespace Hmi.Tests;

/// <summary>
/// 目标解析纯函数：这是「桥连哪一个进程」的唯一判定点，失败时必须给出可自救的中文原因。
/// </summary>
[Collection(TestDirectoryFixture.Collection)]
public class AutomationEndpointResolverTests
{
    [Fact]
    public void Resolve_WithRole_ReturnsMatchingEntry()
    {
        var entries = new[] { Entry(AutomationRoles.Studio, 100), Entry(AutomationRoles.Runtime, 200) };

        var hit = AutomationEndpointResolver.Resolve(AutomationRoles.Runtime, entries, _ => true, out var reason);

        Assert.Null(reason);
        Assert.Equal(200, hit!.Pid);
    }

    [Fact]
    public void Resolve_WithRole_MissingFile_PointsAtThatRole()
    {
        var entries = new[] { Entry(AutomationRoles.Studio, 100) };

        var hit = AutomationEndpointResolver.Resolve(AutomationRoles.Runtime, entries, _ => true, out var reason);

        Assert.Null(hit);
        Assert.Contains("运行端", reason);
        Assert.Contains("automation-settings.runtime.json", reason);   // 运行端没有设置界面，只能指到 JSON
    }

    [Fact]
    public void Resolve_WithRole_DeadProcess_ReportsResidual()
    {
        var entries = new[] { Entry(AutomationRoles.Runtime, 999) };

        var hit = AutomationEndpointResolver.Resolve(AutomationRoles.Runtime, entries, _ => false, out var reason);

        Assert.Null(hit);
        Assert.Contains("已退出", reason);
        Assert.Contains("999", reason);
    }

    [Fact]
    public void Resolve_UnknownRole_Fails()
    {
        var hit = AutomationEndpointResolver.Resolve("worker", [], _ => true, out var reason);

        Assert.Null(hit);
        Assert.Contains("未知角色", reason);
    }

    [Fact]
    public void Resolve_Auto_SingleAlive_ReturnsIt()
    {
        var entries = new[] { Entry(AutomationRoles.Studio, 100), Entry(AutomationRoles.Runtime, 200) };

        var hit = AutomationEndpointResolver.Resolve(null, entries, pid => pid == 200, out var reason);

        Assert.Null(reason);
        Assert.Equal(200, hit!.Pid);
    }

    [Fact]
    public void Resolve_Auto_BothAlive_AsksForRole()
    {
        var entries = new[] { Entry(AutomationRoles.Studio, 100), Entry(AutomationRoles.Runtime, 200) };

        var hit = AutomationEndpointResolver.Resolve(null, entries, _ => true, out var reason);

        Assert.Null(hit);
        Assert.Contains("--role", reason);
        Assert.Contains(AutomationRoles.Studio, reason);
        Assert.Contains(AutomationRoles.Runtime, reason);
    }

    [Fact]
    public void Resolve_Auto_BothResidual_ReportsAllExited()
    {
        var entries = new[] { Entry(AutomationRoles.Studio, 100), Entry(AutomationRoles.Runtime, 200) };

        var hit = AutomationEndpointResolver.Resolve(null, entries, _ => false, out var reason);

        Assert.Null(hit);
        Assert.Contains("都已退出", reason);
        Assert.Contains("100", reason);
        Assert.Contains("200", reason);
    }

    [Fact]
    public void Resolve_Auto_NoEntry_ExplainsBothRemedies()
    {
        var hit = AutomationEndpointResolver.Resolve(null, [], _ => true, out var reason);

        Assert.Null(hit);
        Assert.Contains("Studio", reason);                       // 设计端：去设置页开启
        Assert.Contains("automation-settings.runtime.json", reason);   // 运行端：手改 JSON
    }

    private static AutomationTokenFileDto Entry(string role, int pid)
        => new(pid, role, 5000, $"http://127.0.0.1:{pid}/mcp", "t", null, "2026-09-23 00:00:00");
}
