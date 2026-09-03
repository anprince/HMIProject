using System.Windows;

namespace Hmi.Studio.Services;

/// <summary>WPF MessageBox 实现</summary>
public class WpfDialogService : IMessageDialogService
{
    public void ShowInfo(string message, string title = "")
    {
        MessageBox.Show(message, string.IsNullOrEmpty(title) ? "信息" : title,
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowWarning(string message, string title = "")
    {
        MessageBox.Show(message, string.IsNullOrEmpty(title) ? "警告" : title,
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowError(string message, string title = "")
    {
        MessageBox.Show(message, string.IsNullOrEmpty(title) ? "错误" : title,
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public bool ShowQuestion(string message, string title = "")
    {
        return MessageBox.Show(message, string.IsNullOrEmpty(title) ? "确认" : title,
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    public MessageDialogResult ShowYesNoCancel(string message, string title = "")
    {
        var result = MessageBox.Show(message, string.IsNullOrEmpty(title) ? "提示" : title,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => MessageDialogResult.Yes,
            MessageBoxResult.No => MessageDialogResult.No,
            _ => MessageDialogResult.Cancel
        };
    }
}
