using Hmi.Core;

namespace Hmi.Storage;

/// <summary>
/// 一次工程加载的结果。成功时 <see cref="Report"/> 也可能带警告（如格式版本号不一致）；
/// 失败时 <see cref="Project"/> 为 null 且 <see cref="Report"/> 至少有一条 Error。
/// <para>
/// UI / Runtime 走这个接口可以自己决定"弹窗还是落盘"；<see cref="IProjectService.LoadAsync"/>
/// 则把它折成 <see cref="ProjectFormatException"/>，供只关心成败的调用方使用。
/// </para>
/// </summary>
public sealed class ProjectLoadResult
{
    public ProjectLoadResult(Project? project, ProjectFormatReport? report)
    {
        Project = project;
        Report = report;
    }

    public Project? Project { get; }

    public ProjectFormatReport? Report { get; }

    /// <summary>是否成功加载。</summary>
    public bool Success => Project != null;

    /// <summary>是否存在阻断性问题（必然导致 <see cref="Success"/> 为 false）。</summary>
    public bool HasBlocking => Report?.HasBlocking == true;

    /// <summary>是否有需要告知用户的警告（如格式版本号不一致）。</summary>
    public bool HasWarnings => Report?.WarningCount > 0;
}
