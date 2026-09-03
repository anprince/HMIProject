namespace Hmi.Studio.Services;

/// <summary>通用消息对话框服务抽象 —— 封装 MessageBox，使 ViewModel 不直接引用 WPF 类型。
/// 命名使用 IMessageDialogService 以避免与 Prism.Dialogs.IDialogService 冲突。</summary>
public interface IMessageDialogService
{
    /// <summary>显示信息提示</summary>
    void ShowInfo(string message, string title = "");

    /// <summary>显示警告提示</summary>
    void ShowWarning(string message, string title = "");

    /// <summary>显示错误提示</summary>
    void ShowError(string message, string title = "");

    /// <summary>显示 Yes/No 确认对话框，返回 true=Yes</summary>
    bool ShowQuestion(string message, string title = "");

    /// <summary>显示 Yes/No/Cancel 三态对话框</summary>
    MessageDialogResult ShowYesNoCancel(string message, string title = "");
}

/// <summary>三态对话框返回值</summary>
public enum MessageDialogResult
{
    Yes,
    No,
    Cancel
}
