using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public sealed record InovanceProtocolOption(InovanceProtocol? Value, string Display);

public sealed record InovanceSeriesOption(string? Value, string Display);

public partial class DeviceDialog : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<DeviceConfig> Devices { get; } = new();
    public IEnumerable<PlcType> PlcTypes { get; } = Enum.GetValues<PlcType>();

    /// <summary>"自动"仅用于旧工程过渡；确定保存时会按系列落成显式协议。</summary>
    public IReadOnlyList<InovanceProtocolOption> ProtocolOptions { get; } = new[]
    {
        new InovanceProtocolOption(null, "自动"),
        new InovanceProtocolOption(InovanceProtocol.InovanceTcpNet, "Modbus TCP"),
        new InovanceProtocolOption(InovanceProtocol.InovanceEasyNet, "Easy 原生"),
    };

    public IReadOnlyList<InovanceSeriesOption> SeriesOptions { get; } = new[]
    {
        new InovanceSeriesOption(null, "默认"),
        new InovanceSeriesOption("AM", "AM"),
        new InovanceSeriesOption("H3U", "H3U"),
        new InovanceSeriesOption("H5U", "H5U"),
        new InovanceSeriesOption("Easy", "Easy"),
    };

    private bool _committed;
    private readonly IMessageDialogService _dialogService;

    private string _testResult = "";
    public string TestResult
    {
        get => _testResult;
        set { _testResult = value; OnPropertyChanged(); OnPropertyChanged(nameof(TestResultColor)); }
    }

    private Brush _testResultColor = Brushes.Gray;
    public Brush TestResultColor
    {
        get => _testResultColor;
        set { _testResultColor = value; OnPropertyChanged(); }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public DeviceDialog(IEnumerable<DeviceConfig> existingDevices, IMessageDialogService dialogService)
    {
        InitializeComponent();
        DataContext = this;
        _dialogService = dialogService;

        // 深拷贝：取消时不能把 DataGrid 里已发生的编辑留在原工程对象上。
        foreach (var d in existingDevices)
            Devices.Add(Clone(d));
    }

    public List<DeviceConfig> GetResult() => _committed ? Devices.ToList() : new List<DeviceConfig>();

    private static DeviceConfig Clone(DeviceConfig d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        PlcType = d.PlcType,
        Host = d.Host,
        Port = d.Port,
        TimeoutMs = d.TimeoutMs,
        Options = new Dictionary<string, string>(d.Options, StringComparer.OrdinalIgnoreCase),
        SiemensSeries = d.SiemensSeries,
        InovanceProtocol = d.InovanceProtocol,
        InovanceSeries = d.InovanceSeries
    };

    /// <summary>在焦点离开 DataGrid 前主动提交编辑，防止 WPF 自动 EndEdit 时的 BindingGroup 崩溃</summary>
    private void Button_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try
        {
            DeviceGrid.CommitEdit(DataGridEditingUnit.Row, true);
        }
        catch (InvalidOperationException)
        {
            DeviceGrid.CancelEdit(DataGridEditingUnit.Row);
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        Devices.Add(new DeviceConfig
        {
            Id = $"Dev{Devices.Count + 1}",
            PlcType = PlcType.ModbusTcp,
            Host = "192.168.1.100",
            Port = 502,
            TimeoutMs = 3000
        });
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeviceGrid.SelectedItems.Cast<DeviceConfig>().ToList();
        foreach (var d in selected)
            Devices.Remove(d);
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceGrid.SelectedItem is not DeviceConfig cfg || string.IsNullOrEmpty(cfg.Host))
        {
            TestResult = "请先选择一个有效的设备";
            TestResultColor = Brushes.Orange;
            return;
        }

        TestResult = "正在测试...";
        TestResultColor = Brushes.Gray;

        try
        {
            using var ping = new System.Net.NetworkInformation.Ping();
            var reply = await ping.SendPingAsync(cfg.Host, cfg.TimeoutMs);
            if (reply.Status == System.Net.NetworkInformation.IPStatus.Success)
            {
                // 仅 ICMP 连通性：不代表 PLC 协议可用（协议级验证见变量表"扫描负载"提示与运行端日志）
                TestResult = $"✓ 网络可达 ({reply.RoundtripTime}ms)；仅 ICMP，未校验 PLC 协议";
                TestResultColor = Brushes.Green;
            }
            else
            {
                TestResult = $"✗ Ping 失败: {reply.Status}";
                TestResultColor = Brushes.Red;
            }
        }
        catch (Exception ex)
        {
            TestResult = $"✗ 错误: {ex.Message}";
            TestResultColor = Brushes.Red;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var dupes = Devices.GroupBy(d => d.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
        {
            _dialogService.ShowWarning($"设备ID重复: {string.Join(", ", dupes)}", "校验错误");
            return;
        }

        foreach (var device in Devices)
        {
            if (!TryNormalizeInovance(device, out var error))
            {
                _dialogService.ShowWarning(error!, "校验错误");
                return;
            }
        }

        _committed = true;
        DialogResult = true;
        Close();
    }

    /// <summary>
    /// 汇川协议规范化：把"未选择"落成显式协议，
    /// 协议与端口矛盾时先征询再修正——不在用户不知情的情况下改端口。
    /// </summary>
    /// <remarks>
    /// 这里**不再**做旧 Options 键的迁移：那属于"旧格式 → 当前格式"，统一由离线工具
    /// Hmi.ProjectDoctor 的 FixRules 负责，避免运行时/编辑器各留一份迁移逻辑。
    /// </remarks>
    private bool TryNormalizeInovance(DeviceConfig device, out string? error)
    {
        error = null;

        try
        {
            if (device.PlcType != PlcType.Inovance) return true;

            var protocol = InovanceProtocolResolver.ResolveProtocol(device);
            device.InovanceProtocol = protocol;   // 落成显式值，保存后的工程不再留"未选择"
            device.InovanceSeries = InovanceProtocolResolver.ResolveSeries(device, protocol);

            if (protocol == InovanceProtocol.InovanceEasyNet &&
                device.Port == InovanceProtocolResolver.ModbusPort)
            {
                if (!_dialogService.ShowQuestion(
                        $"设备 {device.Id} 选择 Easy 原生协议，但端口是 {InovanceProtocolResolver.ModbusPort}（Modbus）。\n" +
                        $"是否改为 {InovanceProtocolResolver.EasyPort}？",
                        "端口确认"))
                {
                    error = $"设备 {device.Id}：Easy 原生协议不能使用端口 {InovanceProtocolResolver.ModbusPort}。";
                    return false;
                }

                device.Port = InovanceProtocolResolver.EasyPort;
            }
            else if (protocol == InovanceProtocol.InovanceTcpNet &&
                     device.Port == InovanceProtocolResolver.EasyPort)
            {
                if (!_dialogService.ShowQuestion(
                        $"设备 {device.Id} 选择 Modbus TCP，但端口是 {InovanceProtocolResolver.EasyPort}（Easy 原生）。\n" +
                        $"是否改为 {InovanceProtocolResolver.ModbusPort}？",
                        "端口确认"))
                {
                    error = $"设备 {device.Id}：Modbus TCP 不能使用端口 {InovanceProtocolResolver.EasyPort}。";
                    return false;
                }

                device.Port = InovanceProtocolResolver.ModbusPort;
            }

            InovanceProtocolResolver.ValidatePort(device, protocol);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
