// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using System.Text;
using Hmi.Automation;

namespace Hmi.Cli;

/// <summary>
/// HMI 命令行入口（产物 <c>hmi.exe</c>）。
/// </summary>
/// <remarks>
/// <para>
/// **这里没有任何业务逻辑**：每条命令都把活交给 <see cref="Hmi.Automation"/> 里的纯函数，
/// 并把它们的返回值原样写到 stdout。因此 CLI 的输出与 MCP 工具的结果逐字节一致
/// （<c>Hmi.Tests/ProjectCliTests</c> 有 parity 用例锁住这一点）——两条通道不会各自漂移。
/// </para>
/// <para>
/// 入口刻意放在命名空间内、不用 top-level statements：后者会生成全局命名空间的
/// <c>Program</c>，与 <c>Hmi.Mcp</c> 的同名类在测试项目里同时被引用时会冲突。
/// 也不需要 <c>[STAThread]</c>：<see cref="ScreenImageRenderer"/> 自己起 STA 线程渲染。
/// </para>
/// </remarks>
internal static class Program
{
    // 退出码与 tools/Hmi.ProjectDoctor 同族，便于脚本统一判断
    internal const int ExitOk = 0;
    internal const int ExitUsage = 1;
    internal const int ExitContent = 2;
    internal const int ExitIo = 3;
    internal const int ExitTimeout = 4;

    private static async Task<int> Main(string[] argv)
    {
        Console.OutputEncoding = Encoding.UTF8;
        return await RunAsync(argv);
    }

    /// <summary>stdout 的写入目标。测试替换成 <see cref="StringWriter"/> 后即可逐字节断言输出。</summary>
    internal static TextWriter Output { get; set; } = Console.Out;

    /// <summary>命令入口（与 <c>Main</c> 分离，便于单测直接驱动而不必起进程）。</summary>
    internal static async Task<int> RunAsync(string[] argv)
    {
        var args = CliArgs.Parse(argv);

        if (args.Error != null) return Fail(ExitUsage, args.Error);
        if (args.Command is null or "help") { WriteHelp(); return ExitOk; }

        try
        {
            return args.Command switch
            {
                "info" => await ProjectCommands.InfoAsync(args),
                "screens" => await ProjectCommands.ScreensAsync(args),
                "screen" => await ProjectCommands.ScreenAsync(args),
                "tags" => await ProjectCommands.TagsAsync(args),
                "devices" => await ProjectCommands.DevicesAsync(args),
                "alarms" => await ProjectCommands.AlarmsAsync(args),
                "check" => await ProjectCommands.CheckAsync(args),
                "script-check" or "script_check" => await ProjectCommands.ScriptCheckAsync(args),
                "layout" => await ProjectCommands.LayoutAsync(args),
                "render" => await ProjectCommands.RenderAsync(args),
                "build" => await DevCommands.BuildAsync(args),
                "test" => await DevCommands.TestAsync(args),
                "status" => Launcher.Status(args),
                "studio" => Launcher.Run(args, AutomationRoles.Studio, "Hmi.Studio"),
                "runtime" => Launcher.Run(args, AutomationRoles.Runtime, "Hmi.Runtime"),
                _ => Fail(ExitUsage, $"未知命令 \"{args.Command}\"（运行 hmi help 查看命令清单）"),
            };
        }
        catch (Exception ex)
        {
            // CLI 对着的可能是别人的工程/别人的进程，任何意外都必须变成可读的结构化错误
            return Fail(ExitIo, $"{args.Command} 执行失败: {ex.Message}");
        }
    }

    /// <summary>把工具函数的原始 JSON 写到 stdout（唯一输出通道）。</summary>
    internal static void WriteJson(string json) => Output.WriteLine(json);

    /// <summary>结构化失败：stdout 仍是 JSON，退出码表达失败类别。</summary>
    internal static int Fail(int exit, string message, string? hint = null)
    {
        WriteJson(AutomationJson.Serialize(new { ok = false, error = message, hint }));
        return exit;
    }

    private static void WriteHelp()
    {
        // 唯一非 JSON 输出：帮助文本（它不是工具结果，给人和 agent 直接读）
        Output.WriteLine("""
            hmi — HMI Studio 工程命令行（离线只读 + 进程生命周期）

            工程命令（-p 指向 .hproj 文件或含 project.json 的开发模式目录）
              hmi info        -p <工程>                       工程概览
              hmi screens     -p <工程>                       画面清单
              hmi screen      -p <工程> <画面键>               画面详情（含控件全属性）
              hmi tags        -p <工程> [--group <分组>]       变量表
              hmi devices     -p <工程>                       设备清单（不含密钥值）
              hmi alarms      -p <工程>                       报警定义
              hmi check       -p <工程>                       静态检查（有 Error 时退出码 2）
              hmi script-check -p <工程>                      脚本 Roslyn 编译检查
              hmi layout      -p <工程> <画面键> | --all       布局分析（越界/零尺寸/负坐标/重叠）
              hmi render      -p <工程> <画面键> | --all      画面渲染成 PNG
                                [-o <文件或目录>] [--scale 2]

            开发命令（不依赖工程）
              hmi build       [--target <项目|slnx>] [-c Debug|Release]
              hmi test        [--filter <表达式>]

            进程命令（需要目标端启用自动化服务）
              hmi status      [--role studio|runtime]         打印连接信息（不含令牌）
              hmi studio      -p <工程> [--timeout 60] [--exe <Hmi.Studio.exe>]
              hmi runtime     -p <工程> [--timeout 60] [--exe <Hmi.Runtime.exe>]

            约定
              - stdout 只有 JSON（help 除外）；诊断信息走 stderr
              - studio/runtime 默认就等到 ready（--wait-ready 可显式写出）；
                前提是目标端自动化服务启用；无人值守时会为子进程设置
                HMI_AUTOMATION_FORCE=1 强制启用本次进程
              - 退出码：0 成功 / 1 用法错误 / 2 内容有问题 / 3 IO 失败 / 4 超时
            """);
    }
}
