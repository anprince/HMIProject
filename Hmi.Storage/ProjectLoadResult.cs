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
    public ProjectLoadResult(Project? project, ProjectFormatReport? report, int migratedTextKeys = 0)
    {
        Project = project;
        Report = report;
        MigratedTextKeys = migratedTextKeys;
    }

    public Project? Project { get; }

    public ProjectFormatReport? Report { get; }

    /// <summary>
    /// 加载时从 <c>@lang:</c> 前缀迁移到显式 <c>*Key</c> 字段的条数（0 = 无需迁移）。
    /// 迁移只改内存，保存工程后才落盘；提示用户不必为它单独弹窗。
    /// </summary>
    public int MigratedTextKeys { get; }

    /// <summary>是否成功加载。</summary>
    public bool Success => Project != null;

    /// <summary>是否存在阻断性问题（必然导致 <see cref="Success"/> 为 false）。</summary>
    public bool HasBlocking => Report?.HasBlocking == true;

    /// <summary>是否有需要告知用户的警告（如格式版本号不一致）。</summary>
    public bool HasWarnings => Report?.WarningCount > 0;
}
