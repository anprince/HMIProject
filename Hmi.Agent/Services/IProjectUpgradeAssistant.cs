using Hmi.Core;

namespace Hmi.Agent.Services;

/// <summary>一次 AI 升级提案。</summary>
public sealed class ProjectUpgradeProposal
{
    public IReadOnlyList<ProjectUpgradePatch> Patches { get; init; } = Array.Empty<ProjectUpgradePatch>();

    /// <summary>模型原始响应（诊断/审计用；可能很长）。</summary>
    public string RawResponse { get; init; } = "";

    /// <summary>模型的自我说明（若返回了）。</summary>
    public string? Explanation { get; init; }
}

/// <summary>
/// 旧工程片段升级助手。契约刻意收窄：**只接受片段补丁**，不接受整包 JSON 重写。
/// </summary>
public interface IProjectUpgradeAssistant
{
    /// <summary>
    /// 把 <see cref="ProjectUpgradePrompt"/> 生成的升级材料交给模型，取回最小改动补丁。
    /// </summary>
    Task<ProjectUpgradeProposal> ProposePatchesAsync(
        string prompt, AgentSettings settings, CancellationToken ct = default);
}
