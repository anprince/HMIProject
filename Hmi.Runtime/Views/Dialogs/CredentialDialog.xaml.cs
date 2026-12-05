using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Runtime.Views.Dialogs;

/// <summary>
/// 账号凭证对话框——登录与一次性管理员验证共用的同一套 UI，按模式区分行为：
/// <list type="bullet">
/// <item><see cref="CredentialMode.Login"/>：走 <see cref="IAuthService.Login"/>，改变当前登录会话；账号列全部启用用户。</item>
/// <item><see cref="CredentialMode.Verify"/>：走 <see cref="IAuthService.VerifyCredentials"/>，只校验不改登录状态；
/// 账号只列「启用 + 持有所需权限」的用户（其余账号必然验证失败，列出来只会误导）。</item>
/// </list>
/// 账号一律下拉选择（真账号名挂在 Tag 上），杜绝手输账号大小写踩坑。
/// </summary>
public partial class CredentialDialog : Window
{
    private readonly IAuthService _auth;
    private readonly CredentialMode _mode;
    private readonly Permission _required;
    private bool _syncingPassword; // 显/密文两框互同步时抑制递归

    /// <summary>登录模式：验证通过后当前会话切换为该账号。</summary>
    public CredentialDialog(IAuthService auth)
        : this(auth, CredentialMode.Login, Permission.ViewScreen, prompt: null) { }

    /// <summary>验证模式：验证通过不改变当前登录状态，只要求账号持有所需权限。</summary>
    public CredentialDialog(IAuthService auth, Permission required, string? prompt)
        : this(auth, CredentialMode.Verify, required, prompt) { }

    private CredentialDialog(IAuthService auth, CredentialMode mode, Permission required, string? prompt)
    {
        InitializeComponent();
        _auth = auth;
        _mode = mode;
        _required = required;

        if (mode == CredentialMode.Verify)
        {
            TitleText.Text = "管理员验证";
            IconText.Text = "\uf023"; // 锁
            AccountLabel.Text = "账号（需系统配置权限）";
            OkBtn.Content = "验  证";
            if (!string.IsNullOrEmpty(prompt))
            {
                PromptText.Text = prompt;
                PromptText.Visibility = Visibility.Visible;
            }
            FootNote.Visibility = Visibility.Visible;
        }
        else
        {
            TitleText.Text = "用户登录";
            IconText.Text = "\uf007"; // 用户
        }

        LoadAccounts();
        UserCombo.Focus();
    }

    /// <summary>账号下拉框：登录列全部启用用户；验证只列启用且持有所需权限的。按账号名排序。</summary>
    private void LoadAccounts()
    {
        foreach (var u in _auth.ListUsers()
                     .Where(u => u.Enabled &&
                                 (_mode == CredentialMode.Login || u.HasPermission(_required)))
                     .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase))
        {
            var label = string.IsNullOrEmpty(u.DisplayName) ? u.Username : $"{u.DisplayName}（{u.Username}）";
            UserCombo.Items.Add(new ComboBoxItem { Content = label, Tag = u.Username });
        }
        if (UserCombo.Items.Count > 0)
            UserCombo.SelectedIndex = 0;
        else
            ShowError(_mode == CredentialMode.Verify
                ? "没有启用且拥有所需权限的账号，请先在用户管理中配置"
                : "没有可用账号，请先在用户管理中配置");
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var username = (UserCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        if (string.IsNullOrEmpty(username))
        {
            ShowError("请选择账号");
            return;
        }

        var password = PwdBox.Visibility == Visibility.Visible ? PwdBox.Password : PwdVisibleBox.Text;
        if (string.IsNullOrEmpty(password))
        {
            ShowError("请输入密码");
            (PwdBox.Visibility == Visibility.Visible ? (IInputElement)PwdBox : PwdVisibleBox).Focus();
            return;
        }

        OkBtn.IsEnabled = false;
        OkBtn.Content = _mode == CredentialMode.Login ? "登录中..." : "验证中...";

        if (_mode == CredentialMode.Login)
        {
            var result = _auth.Login(username, password);
            if (result.Success)
            {
                DialogResult = true;
                Close();
                return;
            }
            ShowError(result.Error ?? "登录失败");
            _auth.Touch(); // 重置 idle 计时（与既有登录行为一致）
        }
        else
        {
            if (_auth.VerifyCredentials(username, password, _required))
            {
                DialogResult = true;
                Close();
                return;
            }
            ShowError("密码错误");
        }

        OkBtn.IsEnabled = true;
        OkBtn.Content = _mode == CredentialMode.Login ? "登  录" : "验  证";
        PwdBox.Clear();
        PwdVisibleBox.Clear();
        if (PwdBox.Visibility != Visibility.Visible)
            TogglePassword_Click(OkBtn, e);
        PwdBox.Focus();
    }

    /// <summary>切换账号时清空密码与错误提示，避免上一个账号的残留误导。</summary>
    private void User_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PwdBox.Clear();
        PwdVisibleBox.Clear();
        HideError();
    }

    /// <summary>密码显隐切换：密文/明文两框内容互同步、只显示其一。</summary>
    private void TogglePassword_Click(object sender, RoutedEventArgs e)
    {
        _syncingPassword = true;
        try
        {
            if (PwdBox.Visibility == Visibility.Visible)
            {
                PwdVisibleBox.Text = PwdBox.Password;
                PwdBox.Visibility = Visibility.Collapsed;
                PwdVisibleBox.Visibility = Visibility.Visible;
                EyeIcon.Text = "\uf070"; // 眼睛斜杠
                PwdVisibleBox.Focus();
            }
            else
            {
                PwdBox.Password = PwdVisibleBox.Text;
                PwdVisibleBox.Visibility = Visibility.Collapsed;
                PwdBox.Visibility = Visibility.Visible;
                EyeIcon.Text = "\uf06e"; // 眼睛
                PwdBox.Focus();
            }
        }
        finally { _syncingPassword = false; }
    }

    private void PwdVisible_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingPassword) return;
        _syncingPassword = true;
        try { PwdBox.Password = PwdVisibleBox.Text; }
        finally { _syncingPassword = false; }
        HideError();
    }

    private void Password_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true; // 阻止冒泡到 Window_KeyDown 造成二次提交
            Ok_Click(sender, e);
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBorder.Visibility = Visibility.Visible;
    }

    private void HideError() => ErrorBorder.Visibility = Visibility.Collapsed;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !(e.OriginalSource is ComboBox))
            Ok_Click(sender, e);
        else if (e.Key == Key.Escape)
            Close();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

/// <summary>凭证对话框的工作模式。</summary>
public enum CredentialMode
{
    /// <summary>登录：成功后切换当前登录会话。</summary>
    Login,
    /// <summary>一次性验证：成功后不改变当前登录状态。</summary>
    Verify
}
