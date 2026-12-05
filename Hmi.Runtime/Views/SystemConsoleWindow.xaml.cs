using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Runtime.Views.Dialogs;
using Hmi.Storage;

namespace Hmi.Runtime.Views;

/// <summary>设备列表条目（只读展示 + 连接状态着色）</summary>
public class DeviceListItem
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string DisplayAddress { get; init; } = "";
    public string StatusText { get; set; } = "";
    public Brush StatusBrush { get; set; } = Brushes.Gray;
}

/// <summary>PlcType 下拉条目（中文名 + 枚举值）</summary>
public class PlcTypeItem
{
    public PlcType Value { get; init; }
    public string Label { get; init; } = "";
    public override string ToString() => Label;
}

/// <summary>
/// 运行端系统设置（对标威纶通运行端「系统设置」）：顶部横向页签 + 底部操作栏。
/// 常规（标题栏/主题/语言）、设备连接、安全（登录/改密/运行策略）、系统信息。
/// 状态栏齿轮与 Ctrl+Alt+F12 共用本窗口；无标题栏全屏时它是唯一入口。
/// </summary>
public partial class SystemConsoleWindow : Window
{
    private static readonly NLog.ILogger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly Project _project;
    private readonly DeviceManager _dm;
    private readonly IDeviceDriverFactory _driverFactory;
    private readonly IProjectService _projectService;
    private readonly string? _projectSourcePath;
    private readonly IAuthService _auth;
    private readonly ILocalizationService _localizer;
    private readonly Func<bool> _getTitleBarVisible;
    private readonly Action<bool> _setTitleBarVisible;

    private readonly ObservableCollection<DeviceListItem> _items = new();
    private DeviceConfig? _selected;

    /// <summary>构造期抑制页签/开关的回调（控件初始化会触发 SelectionChanged/Checked）。</summary>
    private bool _loading = true;

    /// <summary>用户在本窗口点了「退出运行系统」，由主窗口在 ShowDialog 返回后走现有退出流程。</summary>
    public bool ExitRequested { get; private set; }

    private static readonly IReadOnlyList<PlcTypeItem> PlcTypes = new List<PlcTypeItem>
    {
        new() { Value = PlcType.XinJE,      Label = "信捷网口" },
        new() { Value = PlcType.Inovance,   Label = "汇川网口" },
        new() { Value = PlcType.MelsecFx3u, Label = "三菱 FX3U (MC A-1E)" },
        new() { Value = PlcType.MelsecFx5u, Label = "三菱 FX5U (MC)" },
        new() { Value = PlcType.Panasonic,  Label = "松下 MEWTOCOL" },
        new() { Value = PlcType.Siemens,    Label = "西门子 S7" },
        new() { Value = PlcType.ModbusTcp,  Label = "Modbus TCP" },
    };

    public SystemConsoleWindow(
        Project project,
        DeviceManager deviceManager,
        IDeviceDriverFactory driverFactory,
        IProjectService projectService,
        string? projectSourcePath,
        IAuthService auth,
        ILocalizationService localizer,
        Func<bool> getTitleBarVisible,
        Action<bool> setTitleBarVisible)
    {
        InitializeComponent();

        _project = project;
        _dm = deviceManager;
        _driverFactory = driverFactory;
        _projectService = projectService;
        _projectSourcePath = projectSourcePath;
        _auth = auth;
        _localizer = localizer;
        _getTitleBarVisible = getTitleBarVisible;
        _setTitleBarVisible = setTitleBarVisible;

        ProjectNameText.Text = project.Name ?? "";

        // 常规页首屏取值：抑制事件，避免构造期回调主窗口或写主题
        try
        {
            TitleBarCheck.IsChecked = _getTitleBarVisible();
            ThemeCombo.SelectedIndex = ThemeManager.GetCurrentTheme() == ThemeManager.Light ? 1 : 0;

            LanguageCombo.ItemsSource = _localizer.GetLanguages().ToList();
            LanguageCombo.SelectedItem = _localizer.CurrentLanguage;
        }
        finally
        {
            _loading = false;
        }

        // 设备页
        PlcTypeBox.ItemsSource = PlcTypes;
        DeviceList.ItemsSource = _items;
        RefreshDeviceList();

        RefreshSecurityTab();
        RefreshInfoTab();
        UpdateDeviceLock();

        _auth.OnUserChanged += OnUserChanged;
        Closed += (_, _) => _auth.OnUserChanged -= OnUserChanged;

        UpdateApplyButton();
    }

    // ─── 常规 ───

    private void TitleBarCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _setTitleBarVisible(TitleBarCheck.IsChecked == true);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ThemeManager.ApplyTheme(ThemeCombo.SelectedIndex == 1 ? ThemeManager.Light : ThemeManager.Dark);
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (LanguageCombo.SelectedItem is string lang && lang != _localizer.CurrentLanguage)
            _localizer.SetLanguage(lang);
    }

    // ─── 设备连接 ───

    /// <summary>刷新设备列表（含连接状态快照）</summary>
    private void RefreshDeviceList()
    {
        var states = _dm.GetConnectionStates();
        _items.Clear();
        foreach (var dev in _project.Devices)
        {
            var connected = states.TryGetValue(dev.Id, out var s) && s;
            _items.Add(new DeviceListItem
            {
                Id = dev.Id,
                DisplayName = string.IsNullOrEmpty(dev.Name) ? dev.Id : dev.Name,
                DisplayAddress = $"{dev.Host}:{dev.Port}",
                StatusText = connected ? "已连接" : "离线",
                StatusBrush = connected ? Brushes.LimeGreen : Brushes.OrangeRed
            });
        }

        // 默认选中第一个
        if (_items.Count > 0 && DeviceList.SelectedIndex < 0)
            DeviceList.SelectedIndex = 0;
    }

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceListItem item) return;
        var dev = _project.Devices.FirstOrDefault(d => d.Id == item.Id);
        if (dev == null) return;
        LoadDevice(dev);
        UpdateApplyButton();
    }

    /// <summary>把选中设备的当前值载入编辑表单（临时副本语义：仅当点「应用」才写回）</summary>
    private void LoadDevice(DeviceConfig dev)
    {
        _selected = dev;
        NameBox.Text = dev.Name;
        HostBox.Text = dev.Host;
        PortBox.Text = dev.Port.ToString();
        TimeoutBox.Text = dev.TimeoutMs.ToString();

        // 选中对应的 PLC 类型下拉项
        for (int i = 0; i < PlcTypeBox.Items.Count; i++)
        {
            if (PlcTypeBox.Items[i] is PlcTypeItem pti && pti.Value == dev.PlcType)
            {
                PlcTypeBox.SelectedIndex = i;
                break;
            }
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!_auth.HasPermission(Permission.SystemConfig))
        {
            MessageBox.Show("需要系统配置权限，请先登录管理员账号。", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_selected == null) return;

        // 从表单收集并校验
        var host = HostBox.Text.Trim();
        if (string.IsNullOrEmpty(host))
        {
            MessageBox.Show("IP 地址不能为空", "系统设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is <= 0 or >= 65536)
        {
            MessageBox.Show("端口必须为 1~65535 之间的整数", "系统设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(TimeoutBox.Text.Trim(), out var timeoutMs) || timeoutMs < 0)
        {
            MessageBox.Show("连接超时必须为非负整数(ms)", "系统设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var plcType = (PlcTypeBox.SelectedItem as PlcTypeItem)?.Value ?? _selected.PlcType;

        // 判断是否需要重建驱动（连接目标变了）
        bool needReconnect = host != _selected.Host
            || port != _selected.Port
            || plcType != _selected.PlcType;

        // 写回工程数据模型（退出时经 SaveAsync 回写 .hproj）
        _selected.Name = NameBox.Text.Trim();
        _selected.Host = host;
        _selected.Port = port;
        _selected.PlcType = plcType;
        _selected.TimeoutMs = timeoutMs;

        RefreshDeviceList(); // 刷新列表显示新地址/名称

        if (!needReconnect)
        {
            // 仅超时改动：即时生效（后续读/写与重连都会用到新 config）
            _dm.TryUpdateConfig(_selected);
            MessageBox.Show("参数已应用（超时即时生效）", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 连接目标变更：异步重建驱动并重连
        ApplyAsync(_selected);
    }

    private async void ApplyAsync(DeviceConfig config)
    {
        try
        {
            var ok = await _dm.ReconfigureDeviceAsync(config, _driverFactory.Create);
            RefreshDeviceList();
            if (ok)
                MessageBox.Show("设备连接参数已生效，连接成功，无需重启。", "系统设置",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("参数已保存，但新连接建立失败，已进入自动重连。\n若持续无法连接，请重启 Runtime。", "系统设置",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[SystemSettings] 设备 {DeviceId} 重建驱动失败", config.Id);
            MessageBox.Show($"应用失败: {ex.Message}", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ─── 安全 ───

    private void Login_Click(object sender, RoutedEventArgs e) => ShowLogin();

    private void LoginLogout_Click(object sender, RoutedEventArgs e)
    {
        if (_auth.IsLoggedIn)
        {
            _auth.Logout();
            UpdateDeviceLock();
            RefreshSecurityTab();
            return;
        }

        ShowLogin();
    }

    /// <summary>登录框以本窗口为 Owner：本窗口 Topmost，挂在主窗口下会被压在后面。</summary>
    private void ShowLogin()
    {
        var dlg = new CredentialDialog(_auth) { Owner = this };
        dlg.ShowDialog();
        UpdateDeviceLock();
        RefreshSecurityTab();
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var user = _auth.CurrentUser;
        if (user == null)
        {
            MessageBox.Show("尚未登录，无法修改密码。", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        new ChangePasswordDialog(_auth, user.Username) { Owner = this }.ShowDialog();
        RefreshSecurityTab();
    }

    private void OnUserChanged(UserInfo? user) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateDeviceLock();
            RefreshSecurityTab();
        }));

    private void RefreshSecurityTab()
    {
        var user = _auth.CurrentUser;
        UserText.Text = user == null
            ? "未登录（设备参数需要「系统配置」权限）"
            : $"{(string.IsNullOrEmpty(user.DisplayName) ? user.Username : user.DisplayName)}"
              + $"（{user.Username}，级别 {user.SecurityLevel}）";

        LoginLogoutBtn.Content = _auth.IsLoggedIn ? "登出" : "登录";
        ChangePwdBtn.IsEnabled = _auth.IsLoggedIn;

        PasswordExitText.Text = _project.Runtime.PasswordExit ? "已启用（退出需管理员验证）" : "未启用";
        KioskText.Text = _project.Runtime.KioskMode ? "已启用" : "未启用";
        SessionText.Text = _project.Runtime.SessionTimeoutMinutes <= 0
            ? "不自动登出"
            : $"{_project.Runtime.SessionTimeoutMinutes} 分钟";
    }

    /// <summary>设备页权限锁：无 SystemConfig 时盖住内容，只留登录入口。</summary>
    private void UpdateDeviceLock()
    {
        var unlocked = _auth.HasPermission(Permission.SystemConfig);
        DeviceContent.IsEnabled = unlocked;
        DeviceLockOverlay.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
        UpdateApplyButton();
    }

    // ─── 系统信息 ───

    private void RefreshInfo_Click(object sender, RoutedEventArgs e) => RefreshInfoTab();

    private void RefreshInfoTab()
    {
        InfoProjectName.Text = string.IsNullOrEmpty(_project.Name) ? "(未命名)" : _project.Name;
        InfoProjectPath.Text = string.IsNullOrEmpty(_projectSourcePath) ? "(未绑定工程文件)" : _projectSourcePath;
        InfoResolution.Text = $"{_project.BaseResolution.Width:0} × {_project.BaseResolution.Height:0}";
        InfoCounts.Text = $"{_project.Screens.Count} 屏 / {_project.AllTags.Count()} 变量";

        if (_project.Devices.Count == 0)
        {
            InfoDevices.Text = "无设备";
        }
        else
        {
            var states = _dm.GetConnectionStates();
            InfoDevices.Text = string.Join("，", _project.Devices.Select(d =>
            {
                var name = string.IsNullOrEmpty(d.Name) ? d.Id : d.Name;
                var online = states.TryGetValue(d.Id, out var ok) && ok;
                return $"{name}:{(online ? "已连接" : "离线")}";
            }));
        }

        InfoRuntime.Text = GetUptimeText();
        InfoVersion.Text = typeof(SystemConsoleWindow).Assembly.GetName().Version?.ToString() ?? "-";
        InfoDataDir.Text = Path.Combine(RuntimePaths.DataRoot, RuntimePaths.GetSchemeKey(_projectSourcePath));
        InfoLogDir.Text = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
    }

    private static string GetUptimeText()
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            return $"{(DateTime.Now - proc.StartTime):hh\\:mm\\:ss} / PID {proc.Id}";
        }
        catch
        {
            return $"- / PID {Environment.ProcessId}";
        }
    }

    // ─── 页签 / 操作栏 ───

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateApplyButton();
        if (Tabs.SelectedIndex == 3) RefreshInfoTab();
    }

    private void UpdateApplyButton()
    {
        if (ApplyBtn == null) return; // 构造期页签初始化
        ApplyBtn.IsEnabled = Tabs.SelectedIndex == 1
            && _selected != null
            && _auth.HasPermission(Permission.SystemConfig);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_projectSourcePath) ||
            !_projectSourcePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("当前非 .hproj 单文件工程，将在退出时自动保存。", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await _projectService.SaveAsync(_project, _projectSourcePath);
            RefreshInfoTab();
            MessageBox.Show("工程已保存。", "系统设置", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[SystemSettings] 保存工程失败");
            MessageBox.Show($"保存失败: {ex.Message}", "系统设置",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ExitRequested = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
