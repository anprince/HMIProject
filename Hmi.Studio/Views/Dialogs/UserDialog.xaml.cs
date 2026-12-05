using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>
/// 用户管理对话框——账号增删改、密码设置（PBKDF2 落 PasswordHash）、权限位与安全级别编辑。
/// 对话框内编辑的是 <see cref="User"/> 深拷贝，确定时经 <see cref="UserManager.Validate"/> 校验后
/// 由调用方整体替换工程用户表；取消则工程数据不受影响。
/// </summary>
public partial class UserDialog : Window
{
    private static readonly (Permission Flag, string Label)[] PermissionItems =
    {
        (Permission.ViewScreen,   "查看画面"),
        (Permission.WriteTag,     "写变量"),
        (Permission.AckAlarm,     "确认报警"),
        (Permission.ManageRecipe, "管理配方"),
        (Permission.SystemConfig, "系统配置"),
        (Permission.ExitKiosk,    "退出锁定"),
    };

    private static readonly string[] LevelHints =
    {
        "0 = 匿名（无权限用户）", "1 = 操作员", "", "", "",
        "5 = 工程师", "", "", "", "", "10 = 管理员",
    };

    private readonly ObservableCollection<User> _users = new();
    private readonly IMessageDialogService _dialogService;
    private readonly List<CheckBox> _permissionChecks = new();

    private User? _selected;
    private bool _refreshing; // 回填字段期间抑制事件回写

    /// <summary>用户确认后的完整用户列表（深拷贝，含新密码哈希）</summary>
    public List<User> Result { get; private set; } = new();

    /// <summary>用户确认后的闲置自动登出分钟数（0 = 不自动登出）</summary>
    public int SessionTimeoutMinutes { get; private set; }

    public UserDialog(List<User> currentUsers, int sessionTimeoutMinutes, IMessageDialogService dialogService)
    {
        InitializeComponent();
        _dialogService = dialogService;

        foreach (var u in currentUsers)
            _users.Add(CloneUser(u));
        UserList.ItemsSource = _users;

        TimeoutBox.Text = sessionTimeoutMinutes.ToString();

        // 安全级别 0~10
        for (var i = 0; i <= 10; i++)
            LevelCombo.Items.Add(new ComboBoxItem { Content = i.ToString(), Tag = i });

        // 权限勾选项
        foreach (var (flag, label) in PermissionItems)
        {
            var cb = new CheckBox { Content = label, Margin = new Thickness(0, 2, 14, 2), Tag = flag };
            cb.Checked += PermissionChanged;
            cb.Unchecked += PermissionChanged;
            PermissionPanel.Children.Add(cb);
            _permissionChecks.Add(cb);
        }

        if (_users.Count > 0)
            UserList.SelectedIndex = 0;
    }

    private static User CloneUser(User u) => new()
    {
        Username = u.Username,
        DisplayName = u.DisplayName,
        PasswordHash = u.PasswordHash,
        SecurityLevel = u.SecurityLevel,
        Permissions = u.Permissions,
        Enabled = u.Enabled,
    };

    private void UserList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 切走前先把字段回写给旧选中项——显示名等字段没有逐事件实时同步，不回写会丢编辑
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is User old)
            ApplyFieldsTo(old);

        _selected = UserList.SelectedItem as User;
        RefreshFields();
    }

    private void RefreshFields()
    {
        _refreshing = true;
        try
        {
            var has = _selected != null;
            EditPanel.IsEnabled = has;
            if (!has)
            {
                UsernameBox.Text = DisplayNameBox.Text = "";
                PwdBox.Clear(); PwdBox2.Clear();
                LevelHint.Text = "";
                return;
            }

            var u = _selected!;
            UsernameBox.Text = u.Username;
            DisplayNameBox.Text = u.DisplayName;
            PwdBox.Clear(); PwdBox2.Clear();
            LevelCombo.SelectedIndex = Math.Clamp(u.SecurityLevel, 0, 10);
            EnabledCheck.IsChecked = u.Enabled;
            foreach (var cb in _permissionChecks)
                cb.IsChecked = (u.Permissions & (Permission)cb.Tag!) != 0;
        }
        finally { _refreshing = false; }
    }

    /// <summary>把右侧字段回写到指定用户（切换选中 / 确定前统一调用）。</summary>
    private void ApplyFieldsTo(User u)
    {
        u.Username = UsernameBox.Text.Trim();
        u.DisplayName = DisplayNameBox.Text.Trim();
        u.SecurityLevel = Math.Clamp(LevelCombo.SelectedIndex < 0 ? u.SecurityLevel : LevelCombo.SelectedIndex, 0, 10);
        u.Enabled = EnabledCheck.IsChecked == true;
        var perms = u.Permissions;
        foreach (var cb in _permissionChecks)
        {
            var flag = (Permission)cb.Tag!;
            perms = cb.IsChecked == true ? (perms | flag) : (perms & ~flag);
        }
        u.Permissions = perms;
    }

    private void UsernameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_refreshing || _selected == null) return;
        // 用户名实时同步到左侧列表显示
        _selected.Username = UsernameBox.Text.Trim();
        UserList.Items.Refresh();
    }

    private void LevelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = LevelCombo.SelectedIndex;
        LevelHint.Text = idx >= 0 && idx < LevelHints.Length ? LevelHints[idx] : "";
        if (!_refreshing && _selected != null)
            _selected.SecurityLevel = idx;
    }

    private void EnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_refreshing && _selected != null)
            _selected.Enabled = EnabledCheck.IsChecked == true;
    }

    private void PermissionChanged(object sender, RoutedEventArgs e)
    {
        if (_refreshing || _selected == null) return;
        var perms = _selected.Permissions;
        foreach (var cb in _permissionChecks)
        {
            var flag = (Permission)cb.Tag!;
            perms = cb.IsChecked == true ? (perms | flag) : (perms & ~flag);
        }
        _selected.Permissions = perms;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var u = new User
        {
            Username = NextUserName(),
            DisplayName = "",
            PasswordHash = "",
            SecurityLevel = 1,
            Permissions = Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm,
            Enabled = true,
        };
        _users.Add(u);
        UserList.SelectedItem = u;
    }

    private string NextUserName()
    {
        for (var i = 1; ; i++)
        {
            var name = $"user{i}";
            if (_users.All(u => !string.Equals(u.Username, name, StringComparison.OrdinalIgnoreCase)))
                return name;
        }
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        ApplyFieldsTo(_selected);

        var copy = CloneUser(_selected);
        copy.Username = NextUserName();
        copy.PasswordHash = ""; // 复制不带密码，必须重新设置
        _users.Add(copy);
        UserList.SelectedItem = copy;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;

        // 最后管理员保护：删掉这个之后必须还剩一个启用的管理员
        if (UserManager.IsAdmin(_selected) && !_users.Where(u => u != _selected).Any(UserManager.IsAdmin))
        {
            _dialogService.ShowWarning("不能删除最后一个管理员（启用且拥有系统配置权限）", "校验错误");
            return;
        }

        var idx = _users.IndexOf(_selected);
        _users.Remove(_selected);
        _selected = null;
        // 删到最后一个时列表为空：SelectedIndex 只能是 -1，Math.Clamp 在 min>max 时会抛异常
        UserList.SelectedIndex = _users.Count == 0 ? -1 : Math.Clamp(idx, 0, _users.Count - 1);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 字段 → 当前选中用户
        if (_selected != null) ApplyFieldsTo(_selected);

        // 密码框只作用于当前选中的用户：留空=不修改；非空=两次一致后落 PBKDF2 哈希
        if (_selected != null && PwdBox.Password.Length > 0)
        {
            if (PwdBox.Password != PwdBox2.Password)
            {
                _dialogService.ShowWarning("两次输入的新密码不一致", "校验错误");
                return;
            }
            _selected.PasswordHash = UserAuth.HashPassword(PwdBox.Password);
        }

        // 新增/复制出来的用户（还没有哈希）必须选中并设置密码
        var noPassword = _users.FirstOrDefault(u => string.IsNullOrEmpty(u.PasswordHash));
        if (noPassword != null)
        {
            _dialogService.ShowWarning($"用户 {noPassword.Username} 还没有设置密码", "校验错误");
            UserList.SelectedItem = noPassword;
            PwdBox.Focus();
            return;
        }

        // 公共规则：用户名非空唯一 + 至少一个启用管理员
        var error = UserManager.Validate(_users);
        if (error != null)
        {
            _dialogService.ShowWarning(error, "校验错误");
            return;
        }

        // 会话策略：非负整数（0 = 不自动登出）
        if (!int.TryParse(TimeoutBox.Text.Trim(), out var timeout) || timeout < 0)
        {
            _dialogService.ShowWarning("闲置自动登出必须是 ≥0 的整数（分钟）", "校验错误");
            TimeoutBox.Focus();
            return;
        }
        SessionTimeoutMinutes = timeout;

        Result = _users.ToList();
        DialogResult = true;
        Close();
    }
}
