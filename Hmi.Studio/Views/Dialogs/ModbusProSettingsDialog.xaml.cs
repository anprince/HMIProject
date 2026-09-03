using System.Windows;
using Hmi.Core;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>SHModbusPro 设置对话框 —— 编辑 Enabled/Port/Station</summary>
public partial class ModbusProSettingsDialog : Window
{
    private readonly ModbusProSettingsViewModel _vm;

    /// <summary>用户确认后的 SHModbusPro 设置</summary>
    public ModbusProSettings Result { get; private set; } = new();

    public ModbusProSettingsDialog(ModbusProSettings? settings = null)
    {
        InitializeComponent();
        _vm = new ModbusProSettingsViewModel();
        _vm.LoadFrom(settings);
        DataContext = _vm;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = _vm.BuildSettings();
        DialogResult = true;
        Close();
    }
}
