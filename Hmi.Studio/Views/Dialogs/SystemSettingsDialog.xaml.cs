using System.Windows;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>系统设置对话框——工程名称/工程默认值/日志级别/数据目录等全局选项</summary>
public partial class SystemSettingsDialog : Window
{
    private readonly SystemSettingsViewModel _vm;
    private readonly IFileDialogService _fileDialogService;
    private AgentSettings? _agentSettings;

    /// <summary>用户确认后的运行时设置</summary>
    public RuntimeSettings Result { get; private set; } = new();

    /// <summary>用户修改后的工程名称（null = 未修改）</summary>
    public string? ProjectName { get; private set; }

    public SystemSettingsDialog(RuntimeSettings? settings = null, string? projectName = null,
        AgentSettings? agentSettings = null, IFileDialogService? fileDialogService = null,
        IEnumerable<Screen>? screens = null)
    {
        InitializeComponent();

        _agentSettings = agentSettings;
        _fileDialogService = fileDialogService!;

        _vm = new SystemSettingsViewModel();
        _vm.LoadFrom(settings, projectName, agentSettings, screens);
        DataContext = _vm;
    }

    private void BrowseDataDir_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowOpenFolderDialog("选择数据目录");
        if (path != null)
        {
            _vm.DataDirectory = path;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ProjectName = _vm.ProjectName.Trim();
        Result = _vm.BuildRuntimeSettings();

        // 保存 Agent 设置
        if (_agentSettings != null)
        {
            _vm.ApplyTo(_agentSettings);
            Result.AgentSettings = _agentSettings;
        }
        else
        {
            Result.AgentSettings = _vm.BuildAgentSettings();
        }

        DialogResult = true;
        Close();
    }
}
