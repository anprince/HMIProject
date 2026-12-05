using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hmi.Agent.Services;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Studio.Services;

/// <summary>一次 AI 升级的结果。</summary>
public sealed class ProjectUpgradeOutcome
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string? OutputPath { get; init; }
    public IReadOnlyList<string> Applied { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Skipped { get; init; } = Array.Empty<string>();
    public ProjectFormatReport? Report { get; init; }
}

/// <summary>
/// 内置 AI 升级向导的执行体：把"诊断 → 片段补丁 → 副本校验 → 写出"串起来。
/// <para>
/// 三条安全边界：<br/>
/// 1. **只接受片段补丁**（<see cref="ProjectUpgradePatch"/>），拒绝整包重写；<br/>
/// 2. **改动只发生在临时副本上**，只有严格校验通过才写出新工程；<br/>
/// 3. **默认输出 <c>.upgraded.hproj</c>**，替换原件需用户显式确认，且先写 <c>.bak</c>。
/// </para>
/// </summary>
public sealed class ProjectUpgradeAiService
{
    private static readonly JsonSerializerOptions FileJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonSerializerOptions SettingsJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly IProjectUpgradeAssistant _assistant;

    public ProjectUpgradeAiService(IProjectUpgradeAssistant assistant)
        => _assistant = assistant;

    /// <summary>执行一次 AI 升级；成功后返回新工程路径。</summary>
    public async Task<ProjectUpgradeOutcome> UpgradeAsync(
        string projectPath, ProjectFormatReport report, CancellationToken ct = default)
    {
        JsonObject root;
        try
        {
            var json = await ProjectPackage.ReadProjectJsonAsync(projectPath, ct);
            root = JsonNode.Parse(json) as JsonObject
                   ?? throw new InvalidDataException("工程根节点不是 JSON 对象");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail($"读取工程失败：{ex.Message}");
        }

        var settings = TryReadAgentSettings(root);
        if (settings == null || string.IsNullOrWhiteSpace(settings.Endpoint))
        {
            return Fail(
                "该工程里没有可用的 AI Agent 配置（runtime.agentSettings）。\n" +
                "请先在一个能正常打开的工程里配置好端点与模型，或改用命令行工具 Hmi.ProjectDoctor。");
        }

        // 材料里已内联了脱敏后的契约与片段，模型看不到原始密钥
        var prompt = ProjectUpgradePrompt.Build(root, report);

        ProjectUpgradeProposal proposal;
        try
        {
            proposal = await _assistant.ProposePatchesAsync(prompt, settings, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail("调用 AI 失败：" + ex.Message);
        }

        if (proposal.Patches.Count == 0)
            return Fail("AI 没有返回任何可应用的补丁。可先用 Hmi.ProjectDoctor 的 --fix 做确定性修复。");

        var patchResult = ProjectPatchApplier.Apply(root, proposal.Patches);
        if (!patchResult.AnyApplied)
        {
            return new ProjectUpgradeOutcome
            {
                Success = false,
                Message = "AI 给出的补丁路径全部无法匹配原工程，未做任何改动。",
                Skipped = patchResult.Skipped,
            };
        }

        var workDirectory = ProjectPackage.CreateWorkingCopy(projectPath, "HmiProj_AiUpgrade");
        try
        {
            var jsonPath = Path.Combine(workDirectory, ProjectPackage.ProjectEntry);
            await File.WriteAllTextAsync(
                jsonPath, root.ToJsonString(FileJsonOptions), new UTF8Encoding(false), ct);

            // 校验不通过就什么都不写——"改坏了还替你覆盖"是最不可接受的失败方式
            var verification = await new ProjectService().TryLoadAsync(workDirectory, ct);
            if (!verification.Success)
            {
                return new ProjectUpgradeOutcome
                {
                    Success = false,
                    Message = "AI 改动后仍未通过严格校验，已放弃写出（原工程未改动）。",
                    Applied = patchResult.Applied,
                    Skipped = patchResult.Skipped,
                    Report = verification.Report,
                };
            }

            var outputPath = DefaultOutputPath(projectPath);
            await ProjectPackage.PackDirectoryAsync(workDirectory, outputPath, ct);

            return new ProjectUpgradeOutcome
            {
                Success = true,
                Message = $"升级完成，已写出 {Path.GetFileName(outputPath)}（{patchResult.Applied.Count} 处改动）。",
                OutputPath = outputPath,
                Applied = patchResult.Applied,
                Skipped = patchResult.Skipped,
                Report = verification.Report,
            };
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// 用升级后的包替换原工程：先写 <c>.bak</c>，再原子替换。
    /// 只支持 <c>.hproj</c> 单文件（目录形态请用户自行选择升级后的包）。
    /// </summary>
    /// <returns>备份文件路径。</returns>
    public static string PromoteUpgraded(string originalPath, string upgradedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(upgradedPath);

        if (!ProjectPackage.IsPackage(originalPath))
            throw new InvalidOperationException("只能替换 .hproj 单文件工程；目录形态请另存为新包。");

        var backup = originalPath + ".bak";
        if (File.Exists(originalPath)) File.Copy(originalPath, backup, overwrite: true);

        // File.Move 覆盖是同一卷内的原子替换
        File.Move(upgradedPath, originalPath, overwrite: true);
        return backup;
    }

    /// <summary>默认输出：原工程旁的 <c>&lt;名字&gt;.upgraded.hproj</c>。</summary>
    public static string DefaultOutputPath(string projectPath)
    {
        var full = Path.GetFullPath(projectPath);

        if (ProjectPackage.IsPackage(full))
        {
            var directory = Path.GetDirectoryName(full) ?? ".";
            return Path.Combine(
                directory,
                Path.GetFileNameWithoutExtension(full) + ".upgraded" + ProjectPackage.Extension);
        }

        var parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar)) ?? ".";
        var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
        return Path.Combine(parent, name + ".upgraded" + ProjectPackage.Extension);
    }

    private static AgentSettings? TryReadAgentSettings(JsonObject root)
    {
        if (root["runtime"] is not JsonObject runtime) return null;
        if (runtime["agentSettings"] is not JsonObject settings) return null;

        try
        {
            return settings.Deserialize<AgentSettings>(SettingsJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static ProjectUpgradeOutcome Fail(string message)
        => new() { Success = false, Message = message };
}
