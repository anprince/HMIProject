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
    private readonly IRecentProjectRepository _repository;
    private readonly MainWindowViewModel _mainVm;
    private readonly IMessageDialogService _dialogService;

    public SolutionListViewModel(IRecentProjectRepository repository, MainWindowViewModel mainVm,
        IMessageDialogService dialogService)
    {
        _repository = repository;
        _mainVm = mainVm;
        _dialogService = dialogService;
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

        // 关闭窗口并通过 MainVM 打开工程
        await _mainVm.OpenProjectFromPathAsync(project.FilePath);

        // 请求 View 层关团窗口
        RequestClose?.Invoke();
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
