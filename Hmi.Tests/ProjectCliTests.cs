using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Cli;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 命令行入口（<c>tools/Hmi.Cli</c>）的契约测试。
/// </summary>
/// <remarks>
/// <para>
/// 最要紧的一条是 **parity**：同一工程下 CLI 的 stdout 必须与对应的 MCP 工具函数逐字节一致。
/// CLI 里一旦出现自己的业务逻辑，这条用例就会失败——这是两条通道不漂移的唯一保障。
/// </para>
/// <para>
/// 退出码是 CLI 相对 MCP 的核心增量（CI/脚本靠它分支），因此按类别各锁一条用例：
/// 0 成功 / 1 用法错误 / 2 内容有问题 / 3 IO 失败。
/// </para>
/// </remarks>
public class ProjectCliTests
{
    // ─── parity：CLI 输出 == MCP 工具输出 ───

    [Fact]
    public async Task Info_OutputMatchesMcpProjection()
    {
        await WithProjectAsync(NewProject(), async path =>
        {
            var (exit, stdout) = await RunAsync("info", "-p", path);

            Assert.Equal(Program.ExitOk, exit);
            Assert.Equal(
                StudioReadTools.get_project_info(await ProjectFileLoader.LoadAsync(path)),
                Trim(stdout));
        });
    }

    [Fact]
    public async Task Screens_And_Tags_MatchMcpProjection()
    {
        await WithProjectAsync(NewProject(), async path =>
        {
            var project = await ProjectFileLoader.LoadAsync(path);

            var (screensExit, screens) = await RunAsync("screens", "-p", path);
            Assert.Equal(Program.ExitOk, screensExit);
            Assert.Equal(StudioReadTools.list_screens(project), Trim(screens));

            var (tagsExit, tags) = await RunAsync("tags", "-p", path);
            Assert.Equal(Program.ExitOk, tagsExit);
            Assert.Equal(StudioReadTools.list_tags(project, null), Trim(tags));
        });
    }

    [Fact]
    public async Task Check_OutputMatchesMcpProjection()
    {
        await WithProjectAsync(NewProject(), async path =>
        {
            var (exit, stdout) = await RunAsync("check", "-p", path);

            Assert.Equal(Program.ExitOk, exit);
            Assert.Equal(
                StudioReadTools.check_project(await ProjectFileLoader.LoadAsync(path)),
                Trim(stdout));
        });
    }

    [Fact]
    public async Task Layout_SingleScreen_OutputMatchesMcpProjection()
    {
        await WithProjectAsync(NewProject(), async path =>
        {
            var (exit, stdout) = await RunAsync("layout", "-p", path, "主画面");

            Assert.Equal(Program.ExitOk, exit);
            Assert.Equal(
                StudioReadTools.analyze_layout(await ProjectFileLoader.LoadAsync(path), "主画面"),
                Trim(stdout));
        });
    }

    // ─── 退出码 ───

    [Fact]
    public async Task Check_WithHardError_ExitsWithContentCode()
    {
        var project = NewProject();
        project.StartScreenId = "screen-that-does-not-exist";   // ProjectChecker 认作 Error

        await WithProjectAsync(project, async path =>
        {
            var (exit, stdout) = await RunAsync("check", "-p", path);

            Assert.Equal(Program.ExitContent, exit);
            Assert.Contains("errorCount", stdout);
        });
    }

    [Fact]
    public async Task Layout_All_WithZeroSizeWidget_ExitsWithContentCode()
    {
        var project = NewProject();
        project.Screens[0].Widgets.Add(new TextLabelWidget
        {
            Name = "坏控件", X = 0, Y = 0, Width = 0, Height = 0,
        });

        await WithProjectAsync(project, async path =>
        {
            var (exit, stdout) = await RunAsync("layout", "-p", path, "--all");

            Assert.Equal(Program.ExitContent, exit);
            Assert.Contains("zero-size", stdout);
        });
    }

    [Fact]
    public async Task ScriptCheck_WithBrokenScript_ExitsWithContentCode()
    {
        var project = NewProject();
        project.Scripts.Add(new ScriptDef
        {
            Name = "坏脚本",
            ScriptBody = "这不是 C# 代码",
            Enabled = true,
        });

        await WithProjectAsync(project, async path =>
        {
            var (exit, stdout) = await RunAsync("script-check", "-p", path);

            // 该命令的返回形状没有顶层 ok，退出码必须由 scripts[].ok 得出，
            // 否则 CI 对"脚本编译失败"完全无感
            Assert.Equal(Program.ExitContent, exit);
            Assert.Contains("\"ok\": false", stdout);
        });
    }

    [Fact]
    public async Task Screen_UnknownKey_ExitsWithContentCode()    {
        await WithProjectAsync(NewProject(), async path =>
        {
            var (exit, stdout) = await RunAsync("screen", "-p", path, "不存在的画面");

            Assert.Equal(Program.ExitContent, exit);
            Assert.Contains("\"ok\": false", stdout);
        });
    }

    [Fact]
    public async Task MissingProjectArgument_ExitsWithUsageCode()
    {
        var (exit, stdout) = await RunAsync("info");

        Assert.Equal(Program.ExitUsage, exit);
        Assert.Contains("--project", stdout);
    }

    [Fact]
    public async Task UnknownCommand_ExitsWithUsageCode()
    {
        var (exit, stdout) = await RunAsync("fly");

        Assert.Equal(Program.ExitUsage, exit);
        Assert.Contains("未知命令", stdout);
    }

    [Fact]
    public async Task NonexistentProject_ExitsWithIoCode()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"hmi_missing_{Guid.NewGuid():N}.hproj");

        var (exit, stdout) = await RunAsync("info", "-p", missing);

        Assert.Equal(Program.ExitIo, exit);
        Assert.Contains("\"ok\": false", stdout);
    }

    // ─── 多画面聚合（CLI 独有形态） ───

    [Fact]
    public async Task Render_All_WritesOnePngPerScreen()
    {
        var project = NewProject();
        project.Screens.Add(new Screen
        {
            Id = "scr-second", Name = "第二画面", ScreenNumber = 2, Width = 800, Height = 600,
        });

        var directory = NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "probe.hproj");
            await new ProjectService().SaveAsync(project, path);

            var outputDirectory = Path.Combine(directory, "renders");
            var (exit, stdout) = await RunAsync("render", "-p", path, "--all", "-o", outputDirectory);

            Assert.Equal(Program.ExitOk, exit);
            Assert.Contains("outputDirectory", stdout);
            Assert.Equal(2, Directory.GetFiles(outputDirectory, "*.png").Length);
        }
        finally { TryDelete(directory); }
    }

    // ─── 参数解析 ───

    [Fact]
    public void Args_RejectsNonPositiveScale()
    {
        var args = CliArgs.Parse(new[] { "render", "-p", "x", "主画面", "--scale", "0" });

        Assert.NotNull(args.Error);
        Assert.Contains("--scale", args.Error);
    }

    [Fact]
    public void Args_RejectsAllCombinedWithScreen()
    {
        var args = CliArgs.Parse(new[] { "layout", "-p", "x", "--all", "--screen", "主画面" });

        Assert.NotNull(args.Error);
    }

    [Fact]
    public void Args_MissingOptionValue_IsReported()
    {
        var args = CliArgs.Parse(new[] { "info", "--project" });

        Assert.NotNull(args.Error);
        Assert.Contains("缺少取值", args.Error);
    }

    [Fact]
    public void Args_HelpSwitch_IsNotTreatedAsUnknownOption()
    {
        // `hmi --help` 曾被当成"未知选项 --help"直接报用法错误
        Assert.Equal("help", CliArgs.Parse(new[] { "--help" }).Command);
        Assert.Equal("help", CliArgs.Parse(new[] { "-h" }).Command);
        Assert.Equal("help", CliArgs.Parse(new[] { "help" }).Command);
    }

    [Fact]
    public async Task Help_PrintsCommandListWithZeroExit()
    {
        var (exit, stdout) = await RunAsync("--help");

        Assert.Equal(Program.ExitOk, exit);
        Assert.Contains("hmi render", stdout);
    }

    [Fact]
    public void Args_ScreenKey_FallsBackToPositional()
    {
        var args = CliArgs.Parse(new[] { "screen", "-p", "x", "主画面" });

        Assert.Null(args.Error);
        Assert.Equal("screen", args.Command);
        Assert.Equal("x", args.Project);
        Assert.Equal("主画面", args.ScreenKey);
    }

    // ─── 目标 exe 定位（--wait-ready 的前置：找错或找不到就永远起不来） ───

    [Fact]
    public void ResolveExecutable_FindsBothAppsInRepositoryOutput()
    {
        // 运行端把 OutputPath 重定向到了 Hmi.Studio\bin\…，两个 exe 同目录——
        // 这里锁住"两个角色都能定位到"，避免以后只改了 Studio 的路径
        foreach (var exeName in new[] { "Hmi.Studio", "Hmi.Runtime" })
        {
            var path = Launcher.ResolveExecutable(null, exeName);

            Assert.NotNull(path);
            Assert.True(File.Exists(path), $"{exeName}.exe 未在预期位置找到: {path}");
        }
    }

    [Fact]
    public void ResolveExecutable_ExplicitPathThatDoesNotExist_ReturnsNull()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"nope_{Guid.NewGuid():N}.exe");

        Assert.Null(Launcher.ResolveExecutable(missing, "Hmi.Studio"));
    }

    // ─── 辅助 ───

    private static Project NewProject()
    {
        var project = new Project { Name = "CliProbe" };
        var screen = new Screen
        {
            Id = "scr-main", Name = "主画面", ScreenNumber = 1, Width = 800, Height = 600,
        };
        screen.Widgets.Add(new TextLabelWidget
        {
            Name = "标题", Text = "Hello", X = 10, Y = 20, Width = 120, Height = 30,
        });
        project.Screens.Add(screen);
        return project;
    }

    /// <summary>把工程落盘成 .hproj 后执行测试体；无论成败都清理临时目录。</summary>
    private static async Task WithProjectAsync(Project project, Func<string, Task> body)
    {
        var directory = NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "probe.hproj");
            await new ProjectService().SaveAsync(project, path);
            await body(path);
        }
        finally { TryDelete(directory); }
    }

    /// <summary>驱动 CLI 并捕获 stdout（替换 <see cref="Program.Output"/>，测试类内顺序执行不会互相干扰）。</summary>
    private static async Task<(int Exit, string Stdout)> RunAsync(params string[] argv)
    {
        var previous = Program.Output;
        var writer = new StringWriter();
        Program.Output = writer;
        try
        {
            var exit = await Program.RunAsync(argv);
            return (exit, writer.ToString());
        }
        finally { Program.Output = previous; }
    }

    private static string Trim(string text) => text.TrimEnd('\r', '\n');

    private static string NewTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"hmi_cli_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void TryDelete(string directory)
    {
        try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        catch { /* best effort：句柄未释放时留给系统临时目录清理 */ }
    }
}
