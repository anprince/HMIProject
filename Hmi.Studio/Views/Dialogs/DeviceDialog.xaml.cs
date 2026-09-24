using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class DeviceDialog : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<DeviceConfig> Devices { get; } = new();
    public IEnumerable<PlcType> PlcTypes { get; } = Enum.GetValues<PlcType>();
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

        foreach (var d in existingDevices)
            Devices.Add(d);
    }

    public List<DeviceConfig> GetResult() => _committed ? Devices.ToList() : new List<DeviceConfig>();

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
        _committed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
