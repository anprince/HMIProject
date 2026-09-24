using System.Windows;
using Hmi.Automation;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>
/// 自动化（MCP）服务设置对话框。保存即写入本机设置文件（与工程文件分离），重启 Studio 生效。
/// </summary>
public partial class AutomationSettingsDialog : Window
{
    private readonly AutomationSettingsViewModel _vm;

    public AutomationSettingsDialog(AutomationOptions current, string? runningUrl)
    {
        InitializeComponent();
        _vm = new AutomationSettingsViewModel();
        _vm.LoadFrom(current, runningUrl);
        DataContext = _vm;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AutomationSettingsStore.Save(_vm.BuildOptions());
        DialogResult = true;
        Close();
    }
}
