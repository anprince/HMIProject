using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.ProjectDoctor;

/// <summary><c>--fix</c> 的执行结果。</summary>
internal sealed class FixOutcome
{
    public required string SourcePath { get; init; }
    public required IReadOnlyList<string> Changes { get; init; }
    public required ProjectFormatReport Report { get; init; }
    public string? OutputPath { get; set; }
    public bool Written { get; set; }
    public string? Error { get; set; }
}

/// <summary>诊断/升级的核心流程：解包 → 校验 → 修 → 再校验 → 打包。</summary>
internal static class ProjectDiagnoser
{
    /// <summary>写回 project.json 的序列化选项：保持与程序保存一致（缩进 + 默认转义）。</summary>
    internal static readonly JsonSerializerOptions FileJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>按当前格式校验工程，不做任何修改。</summary>
    public static Task<ProjectLoadResult> InspectAsync(string path)
        => new ProjectService().TryLoadAsync(path);

    /// <summary>
    /// 应用确定性修复规则，校验通过后写出新文件。**绝不原地改坏原件**：
    /// 默认输出到 <c>&lt;原名&gt;.upgraded.hproj</c>，只有显式 <c>--in-place</c> 才覆盖且先写 <c>.bak</c>。
    /// </summary>
    public static async Task<FixOutcome> FixAsync(string source, string? outputPath, bool inPlace)
    {
        var workDirectory = await CreateWorkingCopyAsync(source);

        try
        {
            var jsonPath = Path.Combine(workDirectory, ProjectPackage.ProjectEntry);
            if (!File.Exists(jsonPath))
                throw new FileNotFoundException("工程目录内没有 project.json", jsonPath);

            var original = await File.ReadAllTextAsync(jsonPath);
            if (JsonNode.Parse(original) is not JsonObject root)
                throw new InvalidDataException("project.json 根节点不是 JSON 对象");

            var changes = FixRules.Apply(root);

            await File.WriteAllTextAsync(
                jsonPath,
                root.ToJsonString(FileJsonOptions),
                new UTF8Encoding(false));

            // 修完必须能通过严格校验，否则一个字节都不写出去
            var verification = await new ProjectService().TryLoadAsync(workDirectory);
            if (verification.Report != null) verification.Report.ProjectPath = source;

            if (!verification.Success)
            {
                return new FixOutcome
                {
                    SourcePath = source,
                    Changes = changes,
                    Report = verification.Report!,
                    Error = "确定性规则修完后仍存在阻断问题，未写出任何文件（剩余问题需 AI 或人工改写）",
                };
            }

            var target = outputPath ?? DefaultOutputPath(source, inPlace);
            if (inPlace) BackupSource(source);

            if (ProjectPackage.IsPackage(target))
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(target));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                await ProjectPackage.PackDirectoryAsync(workDirectory, target);
            }
            else
            {
                ProjectPackage.CopyDirectory(workDirectory, target);
            }

            return new FixOutcome
            {
                SourcePath = source,
                Changes = changes,
                Report = verification.Report!,
                OutputPath = target,
                Written = true,
            };
        }
        finally
        {
            TryDeleteDirectory(workDirectory);
        }
    }

    /// <summary>把工程（包或目录）复制到临时工作目录，后续所有改动只发生在副本上。</summary>
    public static Task<string> CreateWorkingCopyAsync(string source)
    {
        if (!File.Exists(source) && !Directory.Exists(source))
            throw new FileNotFoundException("工程路径不存在", source);

        return Task.FromResult(ProjectPackage.CreateWorkingCopy(source, "HmiProj_Doctor"));
    }

    /// <summary>默认输出路径：原文件旁的 <c>.upgraded.hproj</c>（目录工程也一样产出单文件包）。</summary>
    internal static string DefaultOutputPath(string source, bool inPlace)
    {
        if (inPlace) return source;

        var full = Path.GetFullPath(source);
        if (ProjectPackage.IsPackage(full))
        {
            var directory = Path.GetDirectoryName(full) ?? ".";
            var name = Path.GetFileNameWithoutExtension(full);
            return Path.Combine(directory, name + ".upgraded" + ProjectPackage.Extension);
        }

        var parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar)) ?? ".";
        var dirName = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
        return Path.Combine(parent, dirName + ".upgraded" + ProjectPackage.Extension);
    }

    /// <summary>原地覆盖前先留一份备份（包 → <c>.bak</c> 文件；目录 → project.json.bak）。</summary>
    private static void BackupSource(string source)
    {
        var full = Path.GetFullPath(source);
        if (ProjectPackage.IsPackage(full))
        {
            File.Copy(full, full + ".bak", overwrite: true);
            return;
        }

        var jsonPath = Path.Combine(full, ProjectPackage.ProjectEntry);
        if (File.Exists(jsonPath))
            File.Copy(jsonPath, jsonPath + ".bak", overwrite: true);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, true); } catch { /* best effort */ }
    }
}
