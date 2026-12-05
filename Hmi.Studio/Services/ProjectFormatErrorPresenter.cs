using System.IO;
using System.Linq;
using System.Windows;
using Hmi.Core;
using Hmi.Studio.Views.Dialogs;

namespace Hmi.Studio.Services;

/// <summary>
/// <see cref="IProjectFormatErrorPresenter"/> 的 WPF 实现：
/// 优先弹 <see cref="ProjectFormatErrorDialog"/>（可复制摘要/复制 AI 指令/导出诊断包），
/// 任何异常都降级为 MessageBox，保证"打不开工程"这件事本身不会把界面卡死。
/// </summary>
public sealed class ProjectFormatErrorPresenter : IProjectFormatErrorPresenter
{
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;
    private readonly ProjectUpgradeAiService _upgradeService;

    public ProjectFormatErrorPresenter(
        IMessageDialogService dialogService,
        IFileDialogService fileDialogService,
        ProjectUpgradeAiService upgradeService)
    {
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;
        _upgradeService = upgradeService;
    }

    public void Show(ProjectFormatReport report, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(report);

        try
        {
            var dialog = new ProjectFormatErrorDialog(
                report, projectPath, _dialogService, _fileDialogService, _upgradeService);
            var owner = FindOwner();
            if (owner != null) dialog.Owner = owner;
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            _dialogService.ShowError(
                report.Redacted().ToSummaryText(maxIssues: 8) +
                $"\n\n（诊断窗口打开失败：{ex.Message}）",
                "工程格式不兼容");
        }
    }

    public void Show(ProjectFormatException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Show(exception.Report, exception.ProjectPath);
    }

    public void ShowVersionWarning(ProjectFormatReport report, string projectPath)
    {
        if (report.WarningCount == 0) return;

        var name = string.IsNullOrEmpty(projectPath)
            ? "该工程"
            : $"「{Path.GetFileName(projectPath)}」";

        _dialogService.ShowInfo(
            $"{name}的格式版本为 {report.SchemaVersionFound}，当前程序为 {report.SchemaVersionExpected}。\n" +
            "结构兼容，已正常打开；保存时会自动升级为当前版本。",
            "工程格式已升级提示");
    }

    private static Window? FindOwner()
    {
        var application = Application.Current;
        if (application == null) return null;

        return application.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
               ?? application.MainWindow;
    }
}
