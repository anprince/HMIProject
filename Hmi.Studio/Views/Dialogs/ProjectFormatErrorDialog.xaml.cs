using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Hmi.Core;
using Hmi.Storage;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>
/// 工程格式不兼容的诊断窗口：把人需要知道的（哪一屏、哪个控件、哪个字段）和
/// 把 AI 需要的（格式契约 + 片段 + 输出约定）放在同一处。
/// </summary>
public partial class ProjectFormatErrorDialog : Window
{
    private static readonly JsonSerializerOptions BundleJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ProjectFormatReport _report;
    private readonly string _projectPath;
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;
    private readonly ProjectUpgradeAiService _upgradeService;

    public string HeaderText { get; }

    public string ExplanationText { get; }

    public string HintText { get; }

    public ProjectFormatErrorDialog(
        ProjectFormatReport report,
        string projectPath,
        IMessageDialogService dialogService,
        IFileDialogService fileDialogService,
        ProjectUpgradeAiService upgradeService)
    {
        InitializeComponent();

        _report = report;
        _projectPath = projectPath;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;
        _upgradeService = upgradeService;

        HeaderText = $"工程与当前版本不兼容：{Path.GetFileName(projectPath)}";
        ExplanationText =
            $"文件格式版本 {report.SchemaVersionFound}，当前程序要求 {report.SchemaVersionExpected}；" +
            $"共 {report.ErrorCount} 个错误 / {report.WarningCount} 个警告。" +
            "程序只认当前格式，不会为了打开旧工程而丢弃字段或跳过控件——那会导致保存后永久丢失。";
        HintText =
            "处理方式：① 把「AI 修复指令」交给大模型，让它只回传受影响的片段；" +
            "② 或用命令行工具 Hmi.ProjectDoctor 先跑 fix 做确定性修复，再跑 verify 复核。" +
            "原工程不会被本程序改动。";

        DataContext = this;
        IssuesGrid.ItemsSource = report.Issues.Select(IssueRow.From).ToList();
    }

    /// <summary>表格行：把 enum 转成人读的短词（DataTrigger 需要字符串比较）。</summary>
    public sealed class IssueRow
    {
        public string LevelText { get; init; } = "";
        public string Code { get; init; } = "";
        public string JsonPath { get; init; } = "";
        public string Message { get; init; } = "";

        public static IssueRow From(ProjectFormatIssue issue) => new()
        {
            LevelText = issue.Severity == IssueSeverity.Error ? "错误" : "警告",
            Code = issue.Code,
            JsonPath = issue.JsonPath,
            Message = issue.Message,
        };
    }

    private void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(_report.Redacted().ToSummaryText(maxIssues: 100), "诊断摘要已复制");
    }

    /// <summary>
    /// 一键 AI 升级：AI 只回传片段补丁，改动先落在临时副本并严格校验，
    /// 通过后才写出 <c>.upgraded.hproj</c>；替换原件要再确认一次并留 <c>.bak</c>。
    /// </summary>
    private async void AiUpgrade_Click(object sender, RoutedEventArgs e)
    {
        if (!_dialogService.ShowQuestion(
                "调用工程内配置的 AI 端点分析并升级这份工程？\n\n" +
                "只改写受影响的片段；结果先在副本上校验，通过后才写出新文件，原工程在确认前不会被改动。",
                "一键 AI 升级"))
            return;

        AiUpgradeButton.IsEnabled = false;
        try
        {
            var outcome = await _upgradeService.UpgradeAsync(_projectPath, _report);

            if (!outcome.Success)
            {
                var skipped = outcome.Skipped.Count > 0
                    ? "\n未应用：" + string.Join("；", outcome.Skipped.Take(5))
                    : "";
                var detail = outcome.Report != null
                    ? "\n\n" + outcome.Report.ToSummaryText(maxIssues: 8)
                    : "";

                _dialogService.ShowError(outcome.Message + skipped + detail, "AI 升级未完成");
                return;
            }

            var summary = outcome.Message;
            if (outcome.Skipped.Count > 0)
                summary += $"\n另有 {outcome.Skipped.Count} 个补丁因路径不匹配被跳过。";

            _dialogService.ShowInfo(
                summary + "\n\n升级结果已另存为新文件，可直接用「打开工程」打开它。",
                "AI 升级完成");

            await OfferPromoteAsync(outcome);
        }
        finally
        {
            AiUpgradeButton.IsEnabled = true;
        }
    }

    /// <summary>升级成功后询问是否替换原工程（仅 .hproj 单文件；替换前自动备份 .bak）。</summary>
    private Task OfferPromoteAsync(ProjectUpgradeOutcome outcome)
    {
        if (outcome.OutputPath == null || !ProjectPackage.IsPackage(_projectPath))
            return Task.CompletedTask;

        if (!_dialogService.ShowQuestion(
                "是否用升级后的文件替换原工程？\n\n会先把原工程备份为 .bak，替换后可立即重新打开。",
                "替换原工程"))
            return Task.CompletedTask;

        try
        {
            var backup = ProjectUpgradeAiService.PromoteUpgraded(_projectPath, outcome.OutputPath);
            _dialogService.ShowInfo($"已替换原工程。\n备份：{backup}", "替换完成");
            Close();
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"替换失败：{ex.Message}\n升级后的文件仍在：{outcome.OutputPath}", "替换失败");
        }

        return Task.CompletedTask;
    }

    private async void CopyPrompt_Click(object sender, RoutedEventArgs e)
    {
        var prompt = await BuildPromptAsync();
        CopyToClipboard(prompt, "AI 修复指令已复制（已脱敏）");
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowSaveFileDialog(
            "诊断包 (*.json)|*.json|所有文件 (*.*)|*.*",
            "导出诊断包",
            $"FormatIssue_{Path.GetFileNameWithoutExtension(_projectPath)}_{DateTime.Now:yyyyMMdd_HHmmss}.json",
            ".json");

        if (string.IsNullOrEmpty(path)) return;

        try
        {
            var prompt = await BuildPromptAsync();
            var bundle = new JsonObject
            {
                ["report"] = JsonNode.Parse(_report.Redacted().ToJson()),
                ["upgradePrompt"] = prompt,
                ["generatedAt"] = DateTime.Now.ToString("O"),
            };

            await File.WriteAllTextAsync(path, bundle.ToJsonString(BundleJsonOptions), new UTF8Encoding(false));
            _dialogService.ShowInfo("诊断包已导出（已脱敏，可直接回传）", "导出成功");
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"导出失败：{ex.Message}", "导出诊断包");
        }
    }

    /// <summary>
    /// 生成 AI 修复材料。工程文件读不出来时降级为"只有问题清单"，
    /// 但绝不因为这一步失败而让整个诊断窗口不可用。
    /// </summary>
    private async Task<string> BuildPromptAsync()
    {
        // 读不出来（文件已损坏/被移动）时 TryReadProjectRootAsync 返回 null，只给问题清单
        var root = await ProjectPackage.TryReadProjectRootAsync(_projectPath);
        return ProjectUpgradePrompt.Build(root, _report);
    }

    private void CopyToClipboard(string text, string successMessage)
    {
        try
        {
            Clipboard.SetText(text);
            _dialogService.ShowInfo(successMessage, "已复制");
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"复制到剪贴板失败：{ex.Message}", "复制失败");
        }
    }
}
