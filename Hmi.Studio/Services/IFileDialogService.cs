namespace Hmi.Studio.Services;

/// <summary>文件对话框服务抽象 —— 封装 OpenFileDialog/SaveFileDialog/OpenFolderDialog</summary>
public interface IFileDialogService
{
    /// <summary>显示打开文件对话框，返回选中的文件路径（null=取消）</summary>
    string? ShowOpenFileDialog(string filter, string title, string? initialDirectory = null);

    /// <summary>显示保存文件对话框，返回选中的文件路径（null=取消）</summary>
    string? ShowSaveFileDialog(string filter, string title, string defaultFileName, string defaultExt);

    /// <summary>显示打开文件夹对话框，返回选中的文件夹路径（null=取消）</summary>
    string? ShowOpenFolderDialog(string title);
}
