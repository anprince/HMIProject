namespace Hmi.Core;

/// <summary>
/// 工程结构与当前程序不兼容时抛出。五个加载入口（Studio / Runtime / Automation / MCP / 工具）
/// 统一识别这一种异常并展示 <see cref="Report"/>，不再各自解释底层反序列化错误。
/// </summary>
public sealed class ProjectFormatException : Exception
{
    public ProjectFormatException(string projectPath, ProjectFormatReport report, Exception? inner = null)
        : base(BuildMessage(projectPath, report), inner)
    {
        ProjectPath = projectPath;
        Report = report;
    }

    /// <summary>出问题的工程路径（.hproj 文件或工程目录）。</summary>
    public string ProjectPath { get; }

    /// <summary>结构化诊断报告（未脱敏，导出前请调用 <see cref="ProjectFormatReport.Redacted"/>）。</summary>
    public ProjectFormatReport Report { get; }

    public bool IsVersionOnly => !Report.HasBlocking && Report.Issues.Count > 0;

    /// <summary>
    /// 消息里直接带上摘要。所有"catch 到就显示 ex.Message"的老路径（MCP 工具、日志、MessageBox）
    /// 因此自动变得可用，不必逐个改造。
    /// </summary>
    private static string BuildMessage(string projectPath, ProjectFormatReport report)
    {
        var name = string.IsNullOrEmpty(projectPath) ? "(未命名)" : Path.GetFileName(projectPath);
        var headline = $"工程格式与当前程序不兼容，已拒绝打开：{name}" +
                       $"（{report.ErrorCount} 个错误 / {report.WarningCount} 个警告）";

        return report.Issues.Count == 0
            ? headline
            : headline + Environment.NewLine + report.ToSummaryText(maxIssues: 10);
    }
}
