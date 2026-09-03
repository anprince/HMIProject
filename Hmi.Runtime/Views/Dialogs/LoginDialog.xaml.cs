using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Engine;

namespace Hmi.Runtime.Views.Dialogs;

/// <summary>用户登录对话框——Runtime 端触屏登录窗口</summary>
public partial class LoginDialog : Window
{
    private readonly IAuthService _auth;

    public LoginDialog(IAuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        UsernameBox.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        var username = UsernameBox.Text.Trim();
        var password = PwdBox.Password;

        if (string.IsNullOrEmpty(username))
        {
            ShowError("请输入用户名");
            UsernameBox.Focus();
            return;
        }

        if (string.IsNullOrEmpty(password))
        {
            ShowError("请输入密码");
            PwdBox.Focus();
            return;
        }

        LoginBtn.IsEnabled = false;
        LoginBtnText.Text = "验证中...";

        var result = _auth.Login(username, password);

        if (result.Success)
        {
            DialogResult = true;
            Close();
        }
        else
        {
            ShowError(result.Error ?? "登录失败");
            LoginBtn.IsEnabled = true;
            LoginBtnText.Text = "登  录";
            PwdBox.Password = "";
            _auth.Touch(); // 重置 idle 计时
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBorder.Visibility = Visibility.Visible;
    }

    private void Input_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            if (tag == "username")
                PwdBox.Clear();
        }
        ErrorBorder.Visibility = Visibility.Collapsed;
    }

    private void Input_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe)
            fe.Focus();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Login_Click(sender, e);
        else if (e.Key == Key.Escape)
            Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
