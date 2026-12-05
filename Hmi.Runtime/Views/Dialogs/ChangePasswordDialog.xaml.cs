using System.Windows;
using System.Windows.Input;
using Hmi.Engine;

namespace Hmi.Runtime.Views.Dialogs;

/// <summary>
/// 运行端修改密码：验证旧密码后经 <see cref="IAuthService.ChangePassword"/> 更新内存哈希并写审计。
/// 刻意不回写工程文件——运行端对 .hproj 只读（Studio 可能同时开着），持久修改走 Studio。
/// </summary>
public partial class ChangePasswordDialog : Window
{
    private readonly IAuthService _auth;

    public ChangePasswordDialog(IAuthService auth, string username)
    {
        InitializeComponent();
        _auth = auth;
        UserText.Text = $"账号：{username}";
        OldPwdBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var username = (UserText.Text.Replace("账号：", "")).Trim();

        if (NewPwdBox.Password.Length == 0)
        {
            ShowError("新密码不能为空");
            return;
        }
        if (NewPwdBox.Password != NewPwdBox2.Password)
        {
            ShowError("两次输入的新密码不一致");
            return;
        }

        OkBtn.IsEnabled = false;
        if (_auth.ChangePassword(username, OldPwdBox.Password, NewPwdBox.Password, out var error))
        {
            DialogResult = true;
            Close();
        }
        else
        {
            ShowError(error ?? "修改失败");
            OkBtn.IsEnabled = true;
            OldPwdBox.Clear();
            OldPwdBox.Focus();
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBorder.Visibility = Visibility.Visible;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Ok_Click(sender, e);
        else if (e.Key == Key.Escape) Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
