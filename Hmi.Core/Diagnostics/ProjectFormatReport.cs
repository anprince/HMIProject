using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>
/// 工程格式诊断报告。这是"打开失败"与"AI 升级"之间的**唯一交接物**：
/// UI 用它渲染摘要、工具用它输出 JSON、Agent 用它生成改写指令。
/// </summary>
public sealed class ProjectFormatReport
{
    /// <summary>报告条数上限：防止畸形文件把内存与后续 prompt token 撑爆。</summary>
    public const int MaxIssues = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>出问题的工程路径（.hproj 或工程目录；未知时为 null）。</summary>
    public string? ProjectPath { get; set; }

    /// <summary>报告生成时间。</summary>
    public DateTime GeneratedAt { get; set; } = DateTime.Now;

    /// <summary>文件里读到的格式版本（缺失时按历史默认 1）。</summary>
    public int SchemaVersionFound { get; set; }

    /// <summary>当前程序支持的格式版本。</summary>
    public int SchemaVersionExpected { get; set; }

    /// <summary>问题清单（按发现顺序，已按 <see cref="MaxIssues"/> 截断）。</summary>
    public List<ProjectFormatIssue> Issues { get; } = new();

    /// <summary>是否因超过上限而丢弃了剩余问题。</summary>
    public bool IsTruncated { get; set; }

    public int ErrorCount => Issues.Count(i => i.Severity == IssueSeverity.Error);

    public int WarningCount => Issues.Count(i => i.Severity == IssueSeverity.Warning);

    /// <summary>是否存在阻断性问题（有则必须拒绝打开）。</summary>
    public bool HasBlocking => ErrorCount > 0;

    /// <summary>是否存在需要 AI/人工改写才能修的问题。</summary>
    public bool HasAiRewriteItems => Issues.Any(i => i.FixKind == IssueFixKind.NeedsAiRewrite);

    /// <summary>追加一条问题；超过上限时置 <see cref="IsTruncated"/> 并丢弃。</summary>
    public void Add(ProjectFormatIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (Issues.Count >= MaxIssues)
        {
            IsTruncated = true;
            return;
        }
        Issues.Add(issue);
    }

    /// <summary>按代码统计条数（摘要用）。</summary>
    public IReadOnlyDictionary<string, int> CountByCode()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var issue in Issues)
            map[issue.Code] = map.TryGetValue(issue.Code, out var n) ? n + 1 : 1;
        return map;
    }

    /// <summary>返回脱敏后的副本（用于导出/发给 AI；原件不动）。</summary>
    public ProjectFormatReport Redacted()
    {
        var copy = new ProjectFormatReport
        {
            // 只保留文件名，不泄露部署目录结构
            ProjectPath = string.IsNullOrEmpty(ProjectPath) ? null : Path.GetFileName(ProjectPath),
            GeneratedAt = GeneratedAt,
            SchemaVersionFound = SchemaVersionFound,
            SchemaVersionExpected = SchemaVersionExpected,
            IsTruncated = IsTruncated,
        };

        foreach (var issue in Issues)
        {
            copy.Issues.Add(ProjectRedaction.IsSensitivePath(issue.JsonPath) && issue.Actual is not null
                ? new ProjectFormatIssue
                {
                    Code = issue.Code,
                    Severity = issue.Severity,
                    JsonPath = issue.JsonPath,
                    ScreenId = issue.ScreenId,
                    WidgetType = issue.WidgetType,
                    Expected = issue.Expected,
                    Actual = ProjectRedaction.Mask,
                    FixKind = issue.FixKind,
                    Message = issue.Message,
                    Hint = issue.Hint,
                }
                : issue);
        }

        return copy;
    }

    /// <summary>人可读摘要（对话框正文 / Runtime 日志首行）。</summary>
    public string ToSummaryText(int maxIssues = 20)
    {
        var sb = new StringBuilder();
        var name = string.IsNullOrEmpty(ProjectPath) ? "(未命名)" : Path.GetFileName(ProjectPath);

        sb.AppendLine($"工程：{name}");
        if (SchemaVersionExpected > 0)
            sb.AppendLine($"格式版本：文件 {SchemaVersionFound}，当前程序 {SchemaVersionExpected}");
        sb.AppendLine($"问题：{ErrorCount} 个错误 / {WarningCount} 个警告");

        if (Issues.Count == 0)
        {
            sb.Append("（无问题）");
            return sb.ToString();
        }

        sb.AppendLine();
        foreach (var issue in Issues.Take(maxIssues))
            sb.AppendLine("• " + issue.ToLine());

        if (Issues.Count > maxIssues)
            sb.AppendLine($"… 另有 {Issues.Count - maxIssues} 项未显示");

        if (IsTruncated)
            sb.AppendLine($"（问题过多，已截断到前 {MaxIssues} 项）");

        return sb.ToString().TrimEnd();
    }

    /// <summary>机器可读 JSON（工具与 AI 消费；调用前建议先 <see cref="Redacted"/>）。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
