using System;
using System.Windows;
using Microsoft.Win32;

namespace Hmi.Studio.Services;

/// <summary>WPF OpenFileDialog/SaveFileDialog/OpenFolderDialog 实现</summary>
public class WpfFileDialogService : IFileDialogService
{
    public string? ShowOpenFileDialog(string filter, string title, string? initialDirectory = null)
    {
        var dlg = new OpenFileDialog
        {
            Filter = filter,
            Title = title
        };

        if (!string.IsNullOrEmpty(initialDirectory))
            dlg.InitialDirectory = initialDirectory;

        dlg.CustomPlaces.Add(new FileDialogCustomPlace(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));

        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string? ShowSaveFileDialog(string filter, string title, string defaultFileName, string defaultExt)
    {
        var dlg = new SaveFileDialog
        {
            Filter = filter,
            Title = title,
            FileName = defaultFileName,
            DefaultExt = defaultExt
        };

        dlg.CustomPlaces.Add(new FileDialogCustomPlace(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));

        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string? ShowOpenFolderDialog(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FolderName : null;
    }
}
