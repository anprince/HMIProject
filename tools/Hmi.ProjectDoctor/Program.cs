using System.IO;
using System.Text;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.ProjectDoctor;

/// <summary>
/// 工程诊断与升级工具。运行时不再为旧格式保留兼容分支，所有"旧 → 新"的知识集中在这个工具里。
/// </summary>
internal static class Program
{
    private const int ExitOk = 0;
    private const int ExitUsage = 1;
    private const int ExitIncompatible = 2;
    private const int ExitWriteFailed = 3;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // 必须触发控件类型注册，否则所有 $type 都会被判成"未知"
        WidgetTypeRegistration.EnsureRegistered();

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            return PrintUsage();

        var command = args[0].TrimStart('-').ToLowerInvariant();
        var options = CliOptions.Parse(args.Skip(1).ToArray());
        var target = options.Positional;

        try
        {
            return command switch
            {
                "inspect" or "verify" => await InspectAsync(command, target, options),
                "fix" => await FixAsync(target, options),
                "prompt" or "ai-prompt" => await PromptAsync(target, options),
                "report" or "export-report" => await ReportAsync(target, options),
                "schema" => await SchemaAsync(options),
                _ => Unknown(command),
            };
        }
        catch (FileNotFoundException ex)
        {
            Console.Error.WriteLine($"[错误] 工程或文件不存在：{ex.FileName ?? ex.Message}");
            return ExitUsage;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[错误] {ex.GetType().Name}: {ex.Message}");
            return ExitUsage;
        }
    }

    // ─── 命令 ───

    private static async Task<int> InspectAsync(string command, string? target, CliOptions options)
    {
        if (string.IsNullOrEmpty(target)) return MissingTarget(command);

        var result = await ProjectDiagnoser.InspectAsync(target);
        var report = result.Report;

        if (report != null) PrintReport(report, options.Json);

        if (!result.Success)
        {
            Console.WriteLine();
            Console.WriteLine("结论：结构与当前程序不兼容，需要先升级（可用 --fix 或 --prompt）。");
            return ExitIncompatible;
        }

        Console.WriteLine();
        Console.WriteLine(DescribeContent(result.Project!));

        if (report is { WarningCount: > 0 })
            Console.WriteLine("结论：可打开（有警告，保存时会自动升级版本号）。");
        else
            Console.WriteLine("结论：格式与当前程序一致。");

        return ExitOk;
    }

    /// <summary>
    /// 输出工程"内容规模"。升级前后对比这几个数字，能立刻发现"打开成功但少了东西"的假成功。
    /// </summary>
    internal static string DescribeContent(Project project)
    {
        var widgetCount = project.Screens.Sum(s => CountWidgets(s.Widgets));
        return $"内容：画面 {project.Screens.Count}，控件 {widgetCount}，变量 {project.AllTags.Count()}，" +
               $"报警 {project.AllAlarms.Count()}，设备 {project.Devices.Count}，配方 {project.Recipes.Count}";
    }

    private static int CountWidgets(IEnumerable<Widget> widgets)
    {
        var count = 0;
        foreach (var widget in widgets)
        {
            count++;
            // 组容器内的子控件也算（用反射取 Children，避免为统计引入控件类型依赖）
            if (widget.GetType().GetProperty("Children")?.GetValue(widget) is IEnumerable<Widget> children)
                count += CountWidgets(children);
        }
        return count;
    }

    private static async Task<int> FixAsync(string? target, CliOptions options)
    {
        if (string.IsNullOrEmpty(target)) return MissingTarget("fix");

        var outcome = await ProjectDiagnoser.FixAsync(target, options.Out, options.InPlace);

        Console.WriteLine($"源工程：{outcome.SourcePath}");

        if (outcome.Changes.Count == 0)
            Console.WriteLine("改动：无（未命中任何确定性规则）");
        else
        {
            Console.WriteLine($"改动 {outcome.Changes.Count} 项：");
            foreach (var change in outcome.Changes) Console.WriteLine("  - " + change);
        }

        Console.WriteLine();
        PrintReport(outcome.Report, json: false, includeIssues: !outcome.Written);

        if (!outcome.Written)
        {
            Console.Error.WriteLine($"[失败] {outcome.Error}");
            return ExitWriteFailed;
        }

        Console.WriteLine();
        Console.WriteLine($"已写出：{outcome.OutputPath}");
        return ExitOk;
    }

    private static async Task<int> PromptAsync(string? target, CliOptions options)
    {
        if (string.IsNullOrEmpty(target)) return MissingTarget("prompt");

        var result = await ProjectDiagnoser.InspectAsync(target);
        if (result.Success && result.Report is not { WarningCount: > 0 })
        {
            Console.WriteLine("工程已与当前格式兼容，无需生成改写 prompt。");
            return ExitOk;
        }

        // 提示词模板住在 Hmi.Core：CLI 与 Studio 诊断对话框必须给出同一份说法。
        // 这里只负责"读包 → 解析"，读不出来时降级为只有问题清单的材料。
        var report = result.Report!;
        var root = await ProjectPackage.TryReadProjectRootAsync(target);
        var prompt = ProjectUpgradePrompt.Build(root, report, options.MaxSnippets);

        if (!string.IsNullOrEmpty(options.Out))
        {
            await File.WriteAllTextAsync(options.Out, prompt, new UTF8Encoding(false));
            Console.WriteLine($"已写出 prompt：{options.Out}（{prompt.Length} 字符）");
        }
        else
        {
            Console.WriteLine(prompt);
        }

        return result.Success ? ExitOk : ExitIncompatible;
    }

    private static async Task<int> ReportAsync(string? target, CliOptions options)
    {
        if (string.IsNullOrEmpty(target)) return MissingTarget("report");

        var result = await ProjectDiagnoser.InspectAsync(target);
        var json = (result.Report ?? new ProjectFormatReport()).Redacted().ToJson();

        if (!string.IsNullOrEmpty(options.Out))
        {
            await File.WriteAllTextAsync(options.Out, json, new UTF8Encoding(false));
            Console.WriteLine($"已写出诊断报告：{options.Out}");
        }
        else
        {
            Console.WriteLine(json);
        }

        return result.Success ? ExitOk : ExitIncompatible;
    }

    private static async Task<int> SchemaAsync(CliOptions options)
    {
        var schema = WidgetSchemaDump.BuildFull();

        if (!string.IsNullOrEmpty(options.Out))
        {
            await File.WriteAllTextAsync(options.Out, schema, new UTF8Encoding(false));
            Console.WriteLine($"已写出格式契约：{options.Out}");
        }
        else
        {
            Console.WriteLine(schema);
        }

        return ExitOk;
    }

    // ─── 输出 ───

    private static void PrintReport(ProjectFormatReport report, bool json, bool includeIssues = true)
    {
        if (json)
        {
            Console.WriteLine(report.Redacted().ToJson());
            return;
        }

        Console.WriteLine(report.ToSummaryText(maxIssues: includeIssues ? 50 : 5));
    }

    private static int PrintUsage()
    {
        Console.WriteLine("""
            Hmi.ProjectDoctor — HMI 工程格式诊断与升级工具

            用法：
              Hmi.ProjectDoctor inspect <工程路径> [--json] [--out <文件>]
                  校验工程是否符合当前格式；退出码 0=兼容，2=不兼容。

              Hmi.ProjectDoctor verify  <工程路径>
                  同 inspect（升级后复核用），只输出结论。

              Hmi.ProjectDoctor fix     <工程路径> [--out <文件>] [--in-place]
                  应用确定性修复规则（改名/旧字段搬迁/版本号），校验通过后写出新工程。
                  默认输出 <原名>.upgraded.hproj，不改动原件；--in-place 覆盖前留 .bak。

              Hmi.ProjectDoctor prompt  <工程路径> [--out <文件>] [--max <片段数>]
                  生成交给 AI 的升级材料（格式契约 + 问题清单 + 脱敏片段 + 输出约定）。

              Hmi.ProjectDoctor report  <工程路径> [--out <文件>]
                  导出脱敏后的结构化诊断 JSON（可回传分析）。

              Hmi.ProjectDoctor schema  [--out <文件>]
                  导出当前全部控件类型的字段契约。

            退出码：0=成功/兼容  1=用法或文件错误  2=格式不兼容  3=修复后仍不通过
            工程路径可以是 .hproj 单文件，也可以是含 project.json 的开发模式目录。
            """);
        return ExitOk;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"[错误] 未知命令：{command}");
        PrintUsage();
        return ExitUsage;
    }

    private static int MissingTarget(string command)
    {
        Console.Error.WriteLine($"[错误] {command} 需要一个工程路径参数");
        return ExitUsage;
    }

    // ─── 参数解析 ───

    private sealed class CliOptions
    {
        public string? Positional { get; private set; }
        public string? Out { get; private set; }
        public bool InPlace { get; private set; }
        public bool Json { get; private set; }
        public int MaxSnippets { get; private set; } = 20;

        public static CliOptions Parse(string[] args)
        {
            var options = new CliOptions();

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--out":
                        if (i + 1 < args.Length) options.Out = args[++i];
                        break;
                    case "--in-place":
                        options.InPlace = true;
                        break;
                    case "--json":
                        options.Json = true;
                        break;
                    case "--max":
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], out var max))
                        {
                            options.MaxSnippets = Math.Clamp(max, 1, 200);
                            i++;
                        }
                        break;
                    default:
                        if (!args[i].StartsWith("--", StringComparison.Ordinal) && options.Positional == null)
                            options.Positional = args[i];
                        break;
                }
            }

            return options;
        }
    }
}
