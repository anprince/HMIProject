using System.Windows;
using System.Windows.Input;
using Hmi.Core;
using Hmi.Storage;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Views.Dialogs;

public partial class SolutionListWindow : Window
{
    private readonly SolutionListViewModel _viewModel;

    public SolutionListWindow(IRecentProjectRepository repository, MainWindowViewModel mainVm,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        InitializeComponent();

        _viewModel = new SolutionListViewModel(repository, mainVm, dialogService, fileDialogService);
        _viewModel.RequestClose += () => Dispatcher.Invoke(Close);
        DataContext = _viewModel;

        Loaded += async (_, _) => await _viewModel.LoadCommand.ExecuteAsync(null);
    }

    private async void ProjectGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedProject != null)
            await _viewModel.OpenProjectCommand.ExecuteAsync(_viewModel.SelectedProject);
    }

    private async void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProject != null)
            await _viewModel.OpenProjectCommand.ExecuteAsync(_viewModel.SelectedProject);
    }

    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProject != null)
            await _viewModel.DeleteCommand.ExecuteAsync(_viewModel.SelectedProject);
    }

    private async void NewButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.NewProjectCommand.ExecuteAsync(null);
    }

    /// <summary>浏览磁盘打开 .hproj（用于不在最近记录里的工程）</summary>
    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.BrowseAndOpenCommand.ExecuteAsync(null);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void OpenMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProject != null)
            await _viewModel.OpenProjectCommand.ExecuteAsync(_viewModel.SelectedProject);
    }

    private async void DeleteMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProject != null)
            await _viewModel.DeleteCommand.ExecuteAsync(_viewModel.SelectedProject);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
