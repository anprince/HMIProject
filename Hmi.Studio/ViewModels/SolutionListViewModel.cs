using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Core;
using Hmi.Storage;
using Hmi.Studio.Services;

namespace Hmi.Studio.ViewModels;

/// <summary>方案列表窗口 ViewModel</summary>
public partial class SolutionListViewModel : ObservableObject
{
    /// <summary>浏览打开时只认 .hproj 单文件（工程目录/JSON 形态不在 UI 暴露）</summary>
    private const string ProjectFileFilter = "HMI 工程 (*.hproj)|*.hproj";

    private readonly IRecentProjectRepository _repository;
    private readonly MainWindowViewModel _mainVm;
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    public SolutionListViewModel(IRecentProjectRepository repository, MainWindowViewModel mainVm,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        _repository = repository;
        _mainVm = mainVm;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;
    }

    /// <summary>请求关闭窗口（由 View 层订阅）</summary>
    public event Action? RequestClose;

    public ObservableCollection<RecentProjectInfo> RecentProjects { get; } = new();

    [ObservableProperty] private RecentProjectInfo? _selectedProject;

    [RelayCommand]
    private async Task LoadAsync()
    {
        RecentProjects.Clear();
        var list = await _repository.LoadAsync();
        foreach (var item in list)
            RecentProjects.Add(item);

        SelectedProject = RecentProjects.FirstOrDefault();
    }

    [RelayCommand]
    private async Task OpenProjectAsync(RecentProjectInfo? project)
    {
        if (project == null || string.IsNullOrEmpty(project.FilePath)) return;

        if (!System.IO.File.Exists(project.FilePath))
        {
            _dialogService.ShowWarning($"工程文件不存在:\n{project.FilePath}", "错误");
            return;
        }

        try
        {
            // 关闭窗口并通过 MainVM 打开工程。
            // 格式不兼容时 MainVM 已经弹出带诊断的窗口，这里不再补一句笼统的"可能不是有效的工程包"。
            var result = await _mainVm.OpenProjectFromPathAsync(project.FilePath);
            if (result == ProjectOpenResult.PathNotFound)
            {
                _dialogService.ShowWarning($"工程文件不存在:\n{project.FilePath}", "打开工程失败");
                return;
            }
            if (result != ProjectOpenResult.Opened) return;

            // 请求 View 层关团窗口
            RequestClose?.Invoke();
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"打开工程失败:\n{ex.Message}", "错误");
        }
    }

    /// <summary>
    /// 浏览磁盘选择 .hproj 工程并打开——最近记录里没有的工程走这里，
    /// 打开成功后由 MainVM 统一写入最近记录。
    /// </summary>
    [RelayCommand]
    private async Task BrowseAndOpenAsync()
    {
        var filePath = _fileDialogService.ShowOpenFileDialog(ProjectFileFilter, "打开工程");
        if (string.IsNullOrEmpty(filePath)) return;

        try
        {
            var result = await _mainVm.OpenProjectFromPathAsync(filePath);
            if (result == ProjectOpenResult.Opened)
                RequestClose?.Invoke();
            else if (result == ProjectOpenResult.PathNotFound)
                _dialogService.ShowWarning($"工程文件不存在:\n{filePath}", "打开工程失败");
            // FormatIncompatible：诊断窗口已由 MainVM 弹出
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"打开工程失败:\n{ex.Message}", "错误");
        }
    }

    [RelayCommand]
    private async Task NewProjectAsync()
    {
        var created = await _mainVm.CreateNewProjectAsync();
        if (created)
        {
            // 新建成功后请求 View 层关团窗口
            RequestClose?.Invoke();
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(RecentProjectInfo? project)
    {
        if (project == null) return;

        await _repository.RemoveAsync(project.FilePath);
        RecentProjects.Remove(project);
        SelectedProject = RecentProjects.FirstOrDefault();
    }
}
