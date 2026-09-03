using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Engine;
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
/// 系统控制台浮窗——运行模式下修改 PLC 设备连接参数（IP/端口/类型/超时/重试）。
/// 对标威纶通系统设置区，供具备 SystemConfig 权限的现场人员做背景化配置。
/// </summary>
public partial class SystemConsoleWindow : Window
{
    private static readonly NLog.ILogger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly Project _project;
    private readonly DeviceManager _dm;
    private readonly Hmi.Core.IDeviceDriverFactory _driverFactory;
    private readonly IProjectService _projectService;
    private readonly string? _projectSourcePath;

    private readonly ObservableCollection<DeviceListItem> _items = new();
    private DeviceConfig? _selected;

    private static readonly IReadOnlyList<PlcTypeItem> PlcTypes = new List<PlcTypeItem>
    {
        new() { Value = PlcType.XinJE,      Label = "信捷网口" },
        new() { Value = PlcType.Inovance,   Label = "汇川网口(ModbusTCP)" },
        new() { Value = PlcType.MelsecFx3u, Label = "三菱 FX3U (MC A-1E)" },
        new() { Value = PlcType.MelsecFx5u, Label = "三菱 FX5U (MC)" },
        new() { Value = PlcType.Panasonic,  Label = "松下 MEWTOCOL" },
        new() { Value = PlcType.Siemens,    Label = "西门子 S7" },
        new() { Value = PlcType.ModbusTcp,  Label = "Modbus TCP" },
    };

    public SystemConsoleWindow(
        Project project,
        DeviceManager deviceManager,
        Hmi.Core.IDeviceDriverFactory driverFactory,
        IProjectService projectService,
        string? projectSourcePath)
    {
        InitializeComponent();

        _project = project;
        _dm = deviceManager;
        _driverFactory = driverFactory;
        _projectService = projectService;
        _projectSourcePath = projectSourcePath;

        // 填充 PLC 类型下拉
        PlcTypeBox.ItemsSource = PlcTypes;

        // 填充设备列表
        DeviceList.ItemsSource = _items;
        RefreshDeviceList();
    }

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
    }

    /// <summary>把选中设备的当前值载入编辑表单（临时副本语义：仅当点「应用」才写回）</summary>
    private void LoadDevice(DeviceConfig dev)
    {
        _selected = dev;
        NameBox.Text = dev.Name;
        HostBox.Text = dev.Host;
        PortBox.Text = dev.Port.ToString();
        TimeoutBox.Text = dev.TimeoutMs.ToString();
        RetryBox.Text = dev.RetryCount.ToString();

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
        if (_selected == null) return;

        // 从表单收集并校验
        var host = HostBox.Text.Trim();
        if (string.IsNullOrEmpty(host))
        {
            MessageBox.Show("IP 地址不能为空", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is <= 0 or >= 65536)
        {
            MessageBox.Show("端口必须为 1~65535 之间的整数", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(TimeoutBox.Text.Trim(), out var timeoutMs) || timeoutMs < 0)
        {
            MessageBox.Show("连接超时必须为非负整数(ms)", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(RetryBox.Text.Trim(), out var retryCount) || retryCount < 0)
        {
            MessageBox.Show("重试次数必须为非负整数", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        _selected.RetryCount = retryCount;

        RefreshDeviceList(); // 刷新列表显示新地址/名称

        if (!needReconnect)
        {
            // 仅超时/重试改动：即时生效（后续 CheckAndReconnect/重连会用到新 config）
            _dm.TryUpdateConfig(_selected);
            MessageBox.Show("参数已应用（超时/重试次数即时生效）", "系统控制台",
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
                MessageBox.Show("设备连接参数已生效，连接成功，无需重启。", "系统控制台",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("参数已保存，但新连接建立失败，已进入自动重连。\n若持续无法连接，请重启 Runtime。", "系统控制台",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[SystemConsole] 设备 {DeviceId} 重建驱动失败", config.Id);
            MessageBox.Show($"应用失败: {ex.Message}", "系统控制台",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_projectSourcePath) ||
            !_projectSourcePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("当前非 .hproj 单文件工程，将在退出时自动保存。", "系统控制台",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await _projectService.SaveAsync(_project, _projectSourcePath);
            MessageBox.Show("工程已保存。", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[SystemConsole] 保存工程失败");
            MessageBox.Show($"保存失败: {ex.Message}", "系统控制台",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
