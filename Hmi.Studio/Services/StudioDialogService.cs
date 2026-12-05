using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Hmi.Automation;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Storage;
using Hmi.Studio.Views.Dialogs;

namespace Hmi.Studio.Services;

/// <summary>Studio 业务对话框服务 —— 封装所有领域对话框的创建与调用</summary>
public class StudioDialogService : IStudioDialogService
{
    private readonly IMessageDialogService _messageDialogService;
    private readonly IFileDialogService _fileDialogService;

    public StudioDialogService(IMessageDialogService messageDialogService, IFileDialogService fileDialogService)
    {
        _messageDialogService = messageDialogService;
        _fileDialogService = fileDialogService;
    }
    public (bool success, string projectName, int width, int height) ShowNewProjectDialog()
    {
        var dlg = new NewProjectDialog { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() != true)
            return (false, "", 0, 0);

        return (true, dlg.ProjectName,
            (int)dlg.Resolution.Width, (int)dlg.Resolution.Height);
    }

    public List<TagGroup>? ShowVariablesDialog(List<TagGroup> currentGroups, List<DeviceConfig> devices, int addressMergeGap)
    {
        var dlg = new VariablesDialog(currentGroups, devices, _messageDialogService, addressMergeGap)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.GetResult();
    }

    public List<DeviceConfig>? ShowDeviceDialog(List<DeviceConfig> currentDevices)
    {
        var dlg = new DeviceDialog(currentDevices, _messageDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.GetResult();
    }

    public ScreensDialogResult? ShowScreensDialog(
        List<Screen> currentScreens, string? startScreenId, SizeD defaultResolution)
    {
        var dlg = new ScreensDialog(currentScreens, startScreenId, _messageDialogService)
        {
            Owner = Application.Current.MainWindow,
            DefaultResolution = defaultResolution
        };
        if (dlg.ShowDialog() != true) return null;
        return new ScreensDialogResult(dlg.GetResult(), dlg.StartScreenId);
    }

    public List<ScriptDef>? ShowScriptDialog(List<ScriptDef> currentScripts,
        List<string> tagNames, string? selectedScriptId)
    {
        var dlg = new ScriptDialog(currentScripts, tagNames, selectedScriptId)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.GetResult();
    }

    public List<RecipeGroup>? ShowRecipeDialog(List<RecipeGroup> currentRecipes,
        IEnumerable<string> tagNames)
    {
        var dlg = new RecipeDialog(currentRecipes, tagNames, _messageDialogService, _fileDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.GetResult();
    }

    public UserDialogResult? ShowUserDialog(List<User> currentUsers, int sessionTimeoutMinutes)
    {
        var dlg = new UserDialog(currentUsers, sessionTimeoutMinutes, _messageDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return new UserDialogResult(dlg.Result, dlg.SessionTimeoutMinutes);
    }

    public (RuntimeSettings? runtime, string? projectName) ShowSystemSettingsDialog(
        RuntimeSettings? currentRuntime, string? projectName, AgentSettings? agentSettings,
        IEnumerable<Screen>? screens = null)
    {
        var dlg = new SystemSettingsDialog(currentRuntime, projectName, agentSettings, _fileDialogService, screens)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return (null, null);
        return (dlg.Result, dlg.ProjectName);
    }

    public ModbusProSettings? ShowModbusProSettingsDialog(ModbusProSettings? current)
    {
        var dlg = new ModbusProSettingsDialog(current)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.Result;
    }

    public void ShowSolutionList(IRecentProjectRepository repo, ViewModels.MainWindowViewModel vm)
    {
        var dlg = new SolutionListWindow(repo, vm, _messageDialogService, _fileDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        dlg.ShowDialog();
    }

    public void CloseSolutionList()
    {
        // 从 Application.Current.Windows 找，而不是存字段：列表窗口自己关闭后字段会残留，
        // 从 MCP 路径关一个已关闭的窗口只会抛无效操作。
        var window = Application.Current?.Windows.OfType<SolutionListWindow>().FirstOrDefault();
        window?.Close();
    }

    public SimSceneData? ShowSimSceneDialog(IEnumerable<string> tagNames)
    {
        var dlg = new SimSceneDialog(tagNames: tagNames,
            dialogService: _messageDialogService, fileDialogService: _fileDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.Result;
    }

    public TranslationDialogResult? ShowTranslationDialog(
        Dictionary<string, string> currentLanguages, string? defaultLanguage)
    {
        var dlg = new TranslationDialog(currentLanguages, defaultLanguage, _messageDialogService, _fileDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.Result;
    }

    public void ShowCheckReportDialog(CheckReport report)
    {
        var dlg = new CheckReportDialog(report, _messageDialogService, _fileDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        dlg.ShowDialog();
    }

    public void ShowHelpWindow()
    {
        var dlg = new HelpWindow { Owner = Application.Current.MainWindow };
        dlg.ShowDialog();
    }

    public bool ShowScreenPropertyDialog(Screen screen, List<Screen> allScreens)
    {
        var dlg = new ScreenPropertyDialog(screen, allScreens, _messageDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        return dlg.ShowDialog() == true;
    }

    public List<AlarmGroup>? ShowAlarmDialog(List<AlarmGroup> currentGroups, List<DeviceConfig> devices)
    {
        var dlg = new AlarmDialog(currentGroups, devices, _messageDialogService)
        {
            Owner = Application.Current.MainWindow
        };
        if (dlg.ShowDialog() != true) return null;
        return dlg.GetResult();
    }

    public void ShowAutomationSettingsDialog()
    {
        // 运行状态直接从连接信息文件读（进程退出时会删除，故存在且进程存活即代表在跑），
        // 这样无需把 StudioAutomationHost 注入到对话框服务里。
        // 只看 studio 那份：本设置页描述的是 Studio 自己的端点，不该显示运行端的状态。
        var running = AutomationTokenFile.ReadAlive()
            .FirstOrDefault(dto => AutomationRoles.Normalize(dto.Role) == AutomationRoles.Studio);

        var dlg = new AutomationSettingsDialog(
            AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio),
            running?.Url)
        {
            Owner = Application.Current.MainWindow
        };
        dlg.ShowDialog();
    }
}
