using Hmi.Automation;

namespace Hmi.Tests;

/// <summary>
/// 按角色分文件的连接信息：双角色并存、PID 归属校验（只删自己那份）、残留识别、旧文件清理。
/// </summary>
[Collection(TestDirectoryFixture.Collection)]
public class AutomationTokenFileTests
{
    [Fact]
    public void Write_CreatesSeparateFilePerRole()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            AutomationTokenFile.Write(
                new AutomationOptions { Role = AutomationRoles.Studio, Token = "tok-studio" },
                "http://127.0.0.1:5001/mcp");
            AutomationTokenFile.Write(
                new AutomationOptions { Role = AutomationRoles.Runtime, Token = "tok-runtime", ProjectPath = "p.hproj" },
                "http://127.0.0.1:5002/mcp");

            var studio = AutomationTokenFile.TryRead(AutomationRoles.Studio);
            var runtime = AutomationTokenFile.TryRead(AutomationRoles.Runtime);

            Assert.NotNull(studio);
            Assert.NotNull(runtime);
            Assert.NotEqual(AutomationTokenFile.PathFor(AutomationRoles.Studio),
                            AutomationTokenFile.PathFor(AutomationRoles.Runtime));
            Assert.Equal("tok-studio", studio!.Token);
            Assert.Equal("tok-runtime", runtime!.Token);
            Assert.Equal(AutomationRoles.Runtime, runtime.Role);
            Assert.Equal(Environment.ProcessId, studio.Pid);       // 写的是当前进程
        });
    }

    [Fact]
    public void Delete_OnlyRemovesOwnEntry()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            AutomationTokenFile.Write(
                new AutomationOptions { Role = AutomationRoles.Studio, Token = "t" },
                "http://127.0.0.1:5001/mcp");

            // 别的进程 pid：绝不能删（拆分前的缺陷是「关掉运行端把 Studio 的连接信息一起删掉」）
            AutomationTokenFile.Delete(AutomationRoles.Studio, Environment.ProcessId + 1);
            Assert.NotNull(AutomationTokenFile.TryRead(AutomationRoles.Studio));

            AutomationTokenFile.Delete(AutomationRoles.Studio, Environment.ProcessId);
            Assert.Null(AutomationTokenFile.TryRead(AutomationRoles.Studio));
        });
    }

    [Fact]
    public void ReadAlive_FiltersResidualEntries()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            WriteRaw(AutomationRoles.Studio, pid: Environment.ProcessId);
            WriteRaw(AutomationRoles.Runtime, pid: int.MaxValue);   // 必然不存在 → 残留

            var all = AutomationTokenFile.ReadAll();
            var alive = AutomationTokenFile.ReadAlive();

            Assert.Equal(2, all.Length);
            Assert.Single(alive);
            Assert.Equal(AutomationRoles.Studio, AutomationRoles.Normalize(alive[0].Role));
            Assert.False(AutomationTokenFile.IsProcessAlive(int.MaxValue));
            Assert.True(AutomationTokenFile.IsProcessAlive(Environment.ProcessId));
        });
    }

    [Fact]
    public void DeleteObsoleteFiles_RemovesOldSingleFile()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            File.WriteAllText(AutomationTokenFile.ObsoletePath, "{}");
            Assert.True(File.Exists(AutomationTokenFile.ObsoletePath));

            AutomationTokenFile.DeleteObsoleteFiles();

            Assert.False(File.Exists(AutomationTokenFile.ObsoletePath));
        });
    }

    [Fact]
    public void PathFor_UnknownRole_Throws()
    {
        Assert.Throws<ArgumentException>(() => AutomationTokenFile.PathFor("worker"));
    }

    // ─── 就绪标记（CLI 的 --wait-ready 依赖它；端点启动 ≠ 工程已打开） ───

    [Fact]
    public void MarkReady_SetsFlagAndKeepsProcessIdentity()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            AutomationTokenFile.Write(
                new AutomationOptions { Role = AutomationRoles.Studio, Token = "tok", Port = 5001 },
                "http://127.0.0.1:5001/mcp");

            AutomationTokenFile.MarkReady(AutomationRoles.Studio, @"C:\HMI\工程.hproj");

            var dto = AutomationTokenFile.TryRead(AutomationRoles.Studio);

            Assert.NotNull(dto);
            Assert.True(dto!.Ready);
            Assert.Equal("tok", dto.Token);            // 令牌绝不重算
            Assert.Equal(5001, dto.Port);
            Assert.Equal(Environment.ProcessId, dto.Pid);
            Assert.Equal(@"C:\HMI\工程.hproj", dto.ProjectPath);
            Assert.False(File.Exists(AutomationTokenFile.PathFor(AutomationRoles.Studio) + ".tmp"));
        });
    }

    [Fact]
    public void MarkReady_LegacyFileWithoutReadyField_StartsFalse()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            WriteRaw(AutomationRoles.Studio, pid: Environment.ProcessId);

            // 旧版本文件没有 ready 字段：解析成 false（"不确定是否就绪"），不能默认当成已就绪
            Assert.False(AutomationTokenFile.TryRead(AutomationRoles.Studio)!.Ready);

            AutomationTokenFile.MarkReady(AutomationRoles.Studio, null);

            Assert.True(AutomationTokenFile.TryRead(AutomationRoles.Studio)!.Ready);
        });
    }

    [Fact]
    public void MarkReady_ForeignProcessFile_IsLeftAlone()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            // 上一个实例的残留文件（pid 不是自己）：绝不能替它标记就绪
            WriteRaw(AutomationRoles.Studio, pid: int.MaxValue);

            AutomationTokenFile.MarkReady(AutomationRoles.Studio, "p.hproj");

            Assert.False(AutomationTokenFile.TryRead(AutomationRoles.Studio)!.Ready);
        });
    }

    [Fact]
    public void MarkReady_NoTokenFile_DoesNotCreateOne()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            // 自动化未启用时不会有连接信息文件；此时不该凭空造一份"可连通"的假信号
            AutomationTokenFile.MarkReady(AutomationRoles.Studio, "p.hproj");

            Assert.False(File.Exists(AutomationTokenFile.PathFor(AutomationRoles.Studio)));
        });
    }

    private static void WriteRaw(string role, int pid)
        => File.WriteAllText(AutomationTokenFile.PathFor(role),
            $$"""
              {"pid":{{pid}},"role":"{{role}}","port":5000,"url":"http://127.0.0.1:5000/mcp",
               "token":"t","projectPath":null,"startedAt":"2026-09-23 00:00:00"}
              """);
}
