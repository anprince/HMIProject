using System.IO;
using System.Text;
using Hmi.ProjectGeneration;

namespace Hmi.ProjectImporter;

/// <summary>
/// 命令行外壳：只做参数解析、调用生成服务和打印摘要。
/// 真正的生成逻辑在 <see cref="ProjectGenerationService"/>，Studio MCP 复用同一入口。
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            var configPath = GetOption(args, "--config")
                             ?? Path.Combine(AppContext.BaseDirectory, "Config", "vietnam-screw.json");
            configPath = Path.GetFullPath(configPath);
            if (!File.Exists(configPath))
            {
                Console.Error.WriteLine($"配置文件不存在：{configPath}");
                return 2;
            }

            var packagePath = GetOption(args, "--package");
            if (!string.IsNullOrWhiteSpace(packagePath))
            {
                packagePath = Path.GetFullPath(packagePath);
                if (!packagePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine($"--package 目标必须以 .hproj 结尾：{packagePath}");
                    return 2;
                }
            }

            var dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
            var extractText = args.Contains("--extract-text", StringComparer.OrdinalIgnoreCase);

            Console.WriteLine($"配置：{configPath}");
            if (!string.IsNullOrWhiteSpace(packagePath))
                Console.WriteLine($"分发包：{packagePath}");

            var result = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
            {
                ConfigPath = configPath,
                PackagePath = packagePath,
                DryRun = dryRun,
                ExtractText = extractText
            });

            PrintSummary(result);

            if (dryRun)
                return 0;

            if (!string.IsNullOrWhiteSpace(result.ProjectPath))
                Console.WriteLine($"工程已保存：{result.ProjectPath}");
            if (!string.IsNullOrWhiteSpace(result.PackagePath))
                Console.WriteLine($"分发包已保存：{result.PackagePath}");
            if (!string.IsNullOrWhiteSpace(result.ChecklistPath))
                Console.WriteLine($"校验清单：{result.ChecklistPath}");
            if (!string.IsNullOrWhiteSpace(result.ExtractedTextPath))
                Console.WriteLine($"已提取 HMI 可读串：{result.ExtractedTextPath}");

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void PrintSummary(GenerationResult result)
    {
        var summary = result.Summary;
        Console.WriteLine($"源变量行：{summary.SourceRows}");
        var sourceTagCount = summary.TagCount + summary.PrunedTagCount;
        Console.WriteLine(
            summary.PrunedTagCount > 0
                ? $"工程变量：{summary.TagCount} 个（源表解析 {sourceTagCount} 个，裁掉未被引用 {summary.PrunedTagCount} 个；" +
                  $"数组展开：位 {summary.ExpandedArrayGroups} 组 / 字 {summary.ExpandedWordArrayGroups} 组 / 打包位 {summary.ExpandedPackedBitGroups} 组）"
                : $"导入变量：{summary.TagCount}（数组展开：位 {summary.ExpandedArrayGroups} 组 / " +
                  $"字 {summary.ExpandedWordArrayGroups} 组 / 打包位 {summary.ExpandedPackedBitGroups} 组）");
        Console.WriteLine($"报警数组展开：{summary.AlarmTagCount} 位");
        Console.WriteLine($"跳过变量：{summary.SkippedCount}；无法解析的残片行：{summary.MalformedRows}");
        foreach (var pair in summary.SkippedByCategory.OrderByDescending(p => p.Value))
            Console.WriteLine($"  - {pair.Key}：{pair.Value}");

        Console.WriteLine(
            $"报警定义：{summary.AlarmCount} 条；配方组：{summary.RecipeGroupCount}；画面：{summary.ScreenCount}");
        Console.WriteLine(
            $"轮询：Normal={summary.NormalScanCount}, Slow={summary.SlowScanCount}, Event={summary.EventScanCount}");

        var prefixes = summary.AddressPrefixCounts.Select(p => $"{p.Key}={p.Value}");
        Console.WriteLine($"地址前缀分布：{string.Join(", ", prefixes)}");

        if (summary.MissingTagCount > 0)
        {
            Console.WriteLine($"画面缺失绑定：{summary.MissingTagCount}");
            foreach (var name in result.MissingTags.Take(20))
                Console.WriteLine($"  - {name}");
        }
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
