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

        return dlg.ShowDialog(ResolveOwner()) == true ? dlg.FileName : null;
    }

    /// <summary>
    /// 对话框 owner：优先当前活动窗口，回退主窗口。
    /// 「方案列表」是 ShowDialog 打开的模态窗，固定用 MainWindow 当 owner 会让文件框被它压住，
    /// 用户点了「浏览…」却看不到对话框。
    /// </summary>
    private static Window? ResolveOwner()
    {
        var app = Application.Current;
        if (app == null) return null;

        var active = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
        return active ?? app.MainWindow;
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

        return dlg.ShowDialog(ResolveOwner()) == true ? dlg.FileName : null;
    }

    public string? ShowOpenFolderDialog(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog(ResolveOwner()) == true ? dlg.FolderName : null;
    }
}
