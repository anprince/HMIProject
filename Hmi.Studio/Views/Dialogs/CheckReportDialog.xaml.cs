using System.IO;
using System.Linq;
using System.Windows;
using Hmi.Engine;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class CheckReportDialog : Window
{
    public string Summary => $"{_report.ProjectName} — {_report.Items.Count(i => i.Level == CheckItem.Severity.Error)} 错误, " +
                             $"{_report.Items.Count(i => i.Level == CheckItem.Severity.Warning)} 警告, " +
                             $"{_report.Items.Count(i => i.Level == CheckItem.Severity.Info)} 信息";

    private readonly CheckReport _report;
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    public CheckReportDialog(CheckReport report,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        InitializeComponent();
        _report = report;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;
        DataContext = this;

        ItemsGrid.ItemsSource = report.Items;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowSaveFileDialog("CSV File|*.csv|All Files|*.*",
            "导出报告", $"CheckReport_{_report.ProjectName}_{_report.CheckTime:yyyyMMdd_HHmmss}.csv", ".csv");
        if (path != null)
        {
            using var writer = new StreamWriter(path);
            writer.WriteLine("Level,Source,Message,Detail");
            foreach (var item in _report.Items)
            {
                writer.WriteLine($"\"{item.Level}\",\"{item.Source}\",\"{item.Message}\",\"{item.Detail}\"");
            }
            _dialogService.ShowInfo("报告已导出", "成功");
        }
    }
}
