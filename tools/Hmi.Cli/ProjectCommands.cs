// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using System.Text.Json.Nodes;
using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Core;

namespace Hmi.Cli;

/// <summary>
/// 工程类命令：加载一次工程，调一个 <see cref="StudioReadTools"/> 纯函数，把结果原样打到 stdout。
/// </summary>
/// <remarks>
/// 判定（退出码）只读 JSON 结构里的字段，不匹配中文文案——文案会随人改，字段名不会。
/// 需要多画面聚合的 <c>--all</c> 是 CLI 独有的形态（MCP 侧一次只处理一个画面），
/// 但它仍然逐个调用同一个函数，聚合只发生在最外层。
/// </remarks>
internal static class ProjectCommands
{
    public static Task<int> InfoAsync(CliArgs a)
        => WithProjectAsync(a, p => Echo(StudioReadTools.get_project_info(p)));

    public static Task<int> ScreensAsync(CliArgs a)
        => WithProjectAsync(a, p => Echo(StudioReadTools.list_screens(p)));

    public static Task<int> DevicesAsync(CliArgs a)
        => WithProjectAsync(a, p => Echo(StudioReadTools.list_devices(p)));

    public static Task<int> AlarmsAsync(CliArgs a)
        => WithProjectAsync(a, p => Echo(StudioReadTools.list_alarms(p)));

    public static Task<int> TagsAsync(CliArgs a)
        => WithProjectAsync(a, p => Echo(StudioReadTools.list_tags(p, a.Group)));

    public static Task<int> ScriptCheckAsync(CliArgs a)
        => WithProjectAsync(a, p =>
        {
            var json = StudioReadTools.script_check(p, ProjectPathHelper.DirectoryOf(a.Project));

            // 该函数的返回形状是 { scripts: [ { ok, errors[] } ] }，没有顶层 ok 字段——
            // 若照搬 Echo 会永远 exit 0，CI 就发现不了脚本编译失败
            var failed = JsonNode.Parse(json)?["scripts"] is JsonArray scripts
                         && scripts.Any(s => s?["ok"]?.GetValue<bool>() == false);

            return (json, failed ? Program.ExitContent : Program.ExitOk);
        });

    public static Task<int> ScreenAsync(CliArgs a)
    {
        var key = a.ScreenKey;
        if (string.IsNullOrWhiteSpace(key))
            return Task.FromResult(Program.Fail(Program.ExitUsage,
                "缺少画面键：hmi screen -p <工程> <画面键>（键可以是 Id / 名称 / 编号）"));

        return WithProjectAsync(a, p => Echo(StudioReadTools.get_screen(p, key)));
    }

    public static Task<int> CheckAsync(CliArgs a) => WithProjectAsync(a, p =>
    {
        var json = StudioReadTools.check_project(p);
        var errorCount = JsonNode.Parse(json)?["errorCount"]?.GetValue<int>() ?? 0;
        return (json, errorCount > 0 ? Program.ExitContent : Program.ExitOk);
    });

    public static Task<int> LayoutAsync(CliArgs a)
    {
        if (!a.All)
        {
            var key = a.ScreenKey;
            if (string.IsNullOrWhiteSpace(key))
                return Task.FromResult(Program.Fail(Program.ExitUsage,
                    "缺少画面键：hmi layout -p <工程> <画面键>，或用 --all 检查全部画面"));

            return WithProjectAsync(a, p =>
            {
                var json = StudioReadTools.analyze_layout(p, key);
                var hasError = IsFailure(json) || HasLayoutError(json);
                return (json, hasError ? Program.ExitContent : Program.ExitOk);
            });
        }

        return WithProjectAsync(a, p =>
        {
            var screens = new JsonArray();
            var errorCount = 0;
            var warningCount = 0;

            foreach (var summary in ProjectProjection.ToScreenList(p))
            {
                var json = StudioReadTools.analyze_layout(p, summary.Id);
                var node = JsonNode.Parse(json);
                screens.Add(node);

                if (node is not JsonArray issues) continue;

                foreach (var issue in issues)
                {
                    var severity = issue?["severity"]?.GetValue<string>();
                    if (severity == "error") errorCount++;
                    else if (severity == "warning") warningCount++;
                }
            }

            var output = AutomationJson.Serialize(new
            {
                ok = errorCount == 0,
                errorCount,
                warningCount,
                screens,
            });

            return (output, errorCount > 0 ? Program.ExitContent : Program.ExitOk);
        });
    }

    public static Task<int> RenderAsync(CliArgs a)
    {
        if (!a.All)
        {
            var key = a.ScreenKey;
            if (string.IsNullOrWhiteSpace(key))
                return Task.FromResult(Program.Fail(Program.ExitUsage,
                    "缺少画面键：hmi render -p <工程> <画面键>，或用 --all 渲染全部画面"));

            return WithProjectAsync(a, p =>
            {
                var json = StudioReadTools.render_screen(p, key, a.Out, a.Scale);

                // 画面键写错 → 内容问题（2）；写文件失败会抛异常，由外层统一转成 IO 失败（3）
                if (IsFailure(json)) return (json, Program.ExitContent);
                return (json, HasRenderOutput(json) ? Program.ExitOk : Program.ExitIo);
            });
        }

        var outputDirectory = string.IsNullOrWhiteSpace(a.Out)
            ? Path.Combine(Path.GetTempPath(), "hmi-render")
            : Path.GetFullPath(a.Out);

        try
        {
            Directory.CreateDirectory(outputDirectory);
        }
        catch (Exception ex)
        {
            return Task.FromResult(Program.Fail(Program.ExitIo,
                $"无法创建输出目录 {outputDirectory}: {ex.Message}"));
        }

        return WithProjectAsync(a, p =>
        {
            var renders = new JsonArray();
            var failed = 0;
            var index = 0;

            foreach (var summary in ProjectProjection.ToScreenList(p))
            {
                // 序号前缀保证即使两张画面同名也不会互相覆盖
                var fileName = $"{++index:D2}_{SafeFileName(summary.Name)}.png";
                var target = Path.Combine(outputDirectory, fileName);

                var json = StudioReadTools.render_screen(p, summary.Id, target, a.Scale);
                renders.Add(JsonNode.Parse(json));

                if (!HasRenderOutput(json)) failed++;
            }

            var output = AutomationJson.Serialize(new
            {
                ok = failed == 0,
                outputDirectory,
                failed,
                renders,
            });

            return (output, failed > 0 ? Program.ExitIo : Program.ExitOk);
        });
    }

    /// <summary>取工程快照并执行；加载类错误转成结构化 JSON + 对应退出码。</summary>
    private static async Task<int> WithProjectAsync(CliArgs a, Func<Project, (string Json, int Exit)> body)
    {
        if (string.IsNullOrWhiteSpace(a.Project))
            return Program.Fail(Program.ExitUsage,
                "缺少 -p/--project：工程路径（.hproj 文件，或含 project.json 的开发模式目录）");

        Project project;
        try
        {
            project = await ProjectFileLoader.LoadAsync(a.Project);
        }
        catch (FileNotFoundException ex)
        {
            return Program.Fail(Program.ExitIo, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return Program.Fail(Program.ExitIo, ex.Message);
        }
        catch (ProjectFormatException ex)
        {
            // 格式不兼容属于「工程内容有问题」，与 check 失败同一档退出码
            return Program.Fail(Program.ExitContent, ex.Message);
        }

        var (json, exit) = body(project);
        Program.WriteJson(json);
        return exit;
    }

    private static (string, int) Echo(string json)
        => (json, IsFailure(json) ? Program.ExitContent : Program.ExitOk);

    /// <summary>工具函数自行判定失败时返回 <c>{ ok:false, error }</c>（如画面键不存在）。</summary>
    private static bool IsFailure(string json)
        => JsonNode.Parse(json) is JsonObject obj
           && obj["ok"] is JsonValue value
           && value.TryGetValue<bool>(out var ok)
           && !ok;

    private static bool HasLayoutError(string json)
    {
        if (JsonNode.Parse(json) is not JsonArray issues) return false;
        return issues.Any(issue => issue?["severity"]?.GetValue<string>() == "error");
    }

    private static bool HasRenderOutput(string json)
        => JsonNode.Parse(json)?["path"]?.GetValue<string>() is { Length: > 0 };

    /// <summary>画面名 → 安全文件名（画面名可能含 / : * 等非法字符）。</summary>
    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "screen" : cleaned;
    }
}
