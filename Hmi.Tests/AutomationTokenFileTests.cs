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

    private static void WriteRaw(string role, int pid)
        => File.WriteAllText(AutomationTokenFile.PathFor(role),
            $$"""
              {"pid":{{pid}},"role":"{{role}}","port":5000,"url":"http://127.0.0.1:5000/mcp",
               "token":"t","projectPath":null,"startedAt":"2026-09-23 00:00:00"}
              """);
}
