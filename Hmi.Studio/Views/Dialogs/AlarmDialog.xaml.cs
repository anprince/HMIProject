using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Core.Validation;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class AlarmDialog : Window
{
    public ObservableCollection<AlarmGroup> Groups { get; } = new();
    public ObservableCollection<AlarmDef> Items { get; } = new();
    public List<DeviceOption> DeviceIds { get; } = new();
    public List<DataSourceOption> DataSourceTypes { get; } = new();
    public IReadOnlyList<DataType> DataTypes { get; } = Enum.GetValues<DataType>();
    public IReadOnlyList<CompareOp> Conditions { get; } = Enum.GetValues<CompareOp>();
    private bool _committed;
    private readonly IMessageDialogService _dialogService;

    private AlarmGroup? _selectedGroup;
    public AlarmGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            _selectedGroup = value;
            CacheGroupName();
            // 纯代码管理：显式写回重命名输入框，避免嵌套路径绑定在切换分组时不可靠重求值
            if (GroupNameBox != null)
                GroupNameBox.Text = _selectedGroup?.Name ?? "";
            OnPropertyChanged(nameof(GroupAlarmCount));
            RefreshItems();
        }
    }

    public string GroupAlarmCount => _selectedGroup == null
        ? ""
        : $"（{_selectedGroup.Alarms.Count} 个报警）";

    // 记录当前分组名的合法缓存，用于失焦校验失败时回退
    private string _cachedGroupName = "";

    private void CacheGroupName()
    {
        _cachedGroupName = _selectedGroup?.Name ?? "";
    }

    public AlarmDialog(IEnumerable<AlarmGroup> existingGroups, IEnumerable<DeviceConfig> devices,
        IMessageDialogService dialogService)
    {
        InitializeComponent();
        DataContext = this;
        _dialogService = dialogService;

        foreach (var group in existingGroups)
            Groups.Add(group);

        // 无任何分组时自动创建默认分组，保证右侧报警表始终可编辑
        if (Groups.Count == 0)
            Groups.Add(new AlarmGroup { Name = "默认报警组" });

        SelectedGroup = Groups[0];

        // 构建设备下拉列表：真实 PLC 设备 + 末尾追加本机内存（ModbusPro）
        DeviceIds.Clear();
        foreach (var dev in devices)
            DeviceIds.Add(new DeviceOption(dev.Id, dev.Id));
        DeviceIds.Add(new DeviceOption(LocalMemory.DeviceId, LocalMemory.DisplayName));

        // 数据来源下拉（中文展示，Value 存枚举）
        DataSourceTypes.Add(new DataSourceOption(DataSourceType.Variable, "变量"));
        DataSourceTypes.Add(new DataSourceOption(DataSourceType.DirectAddress, "直接地址"));
    }

    public List<AlarmGroup> GetResult() => _committed ? Groups.ToList() : new List<AlarmGroup>();

    // ─── 分组操作 ───

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 通过绑定 SelectedGroup 自动触发 RefreshItems
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = new AlarmGroup { Name = $"报警组{Groups.Count + 1}" };
        Groups.Add(group);
        SelectedGroup = group;
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        // 来自右键菜单时操作被点击的分组，否则操作当前选中分组
        var target = GetContextMenuTarget(sender) ?? SelectedGroup;
        if (target == null) return;
        Groups.Remove(target);
        SelectedGroup = Groups.FirstOrDefault();
    }

    /// <summary>右键"重命名"：选中目标分组并聚焦右侧输入框全选，便于直接改名。</summary>
    private void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        var target = GetContextMenuTarget(sender);
        if (target == null) return;
        SelectedGroup = target;
        GroupNameBox.Focus();
        GroupNameBox.SelectAll();
    }

    /// <summary>解析右键菜单点击的分组：通过 PlacementTarget(ListBox) 命中测试定位鼠标下的项。</summary>
    private AlarmGroup? GetContextMenuTarget(object sender)
    {
        var menuItem = sender as MenuItem;
        var listBox = (menuItem?.Parent as ContextMenu)?.PlacementTarget as ListBox ?? GroupList;
        var pos = Mouse.GetPosition(listBox);
        var hit = listBox.InputHitTest(pos) as DependencyObject;
        var item = ItemsControl.ContainerFromElement(listBox, hit) as ListBoxItem;
        return item?.DataContext as AlarmGroup;
    }

    private void RefreshItems()
    {
        Items.Clear();
        if (SelectedGroup != null)
        {
            foreach (var alarm in SelectedGroup.Alarms)
                Items.Add(alarm);
        }
        OnPropertyChanged(nameof(GroupAlarmCount));
    }

    /// <summary>失焦校验：统一走 CommitGroupName。</summary>
    private void GroupNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitGroupName();
    }

    /// <summary>回车提交分组名并移焦到报警表，触发随后的失焦校验。</summary>
    private void GroupNameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitGroupName();
            AlarmGrid.Focus();
            e.Handled = true;
        }
    }

    /// <summary>
    /// 统一提交分组名：依次校验 C# 命名规则 + 全局唯一（排除自身）。
    /// 任一失败则提示并回退为缓存原名。
    /// </summary>
    private void CommitGroupName()
    {
        var group = SelectedGroup;
        if (group == null) return;

        var name = GroupNameBox.Text?.Trim() ?? "";
        if (!CSharpIdentifier.IsValidCSharpIdentifier(name))
        {
            if (!string.IsNullOrEmpty(name))
                _dialogService.ShowWarning($"分组名“{name}”不符合 C# 变量命名规则（非空、字母或下划线开头，可含字母/数字/下划线，且非 C# 关键字）。", "命名错误");
            group.Name = _cachedGroupName;
            GroupNameBox.Text = _cachedGroupName;
            GroupList.Items.Refresh();
            return;
        }
        if (Groups.Any(g => g != group && g.Name == name))
        {
            _dialogService.ShowWarning($"分组名“{name}”与其他分组重复，请使用不同名称。", "命名错误");
            group.Name = _cachedGroupName;
            GroupNameBox.Text = _cachedGroupName;
            GroupList.Items.Refresh();
            return;
        }
        group.Name = name;
        _cachedGroupName = name;
        GroupList.Items.Refresh();
    }

    // ─── 分组内报警操作 ───

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;

        var alarm = new AlarmDef
        {
            Id = Guid.NewGuid().ToString(),
            DataSource = DataSourceType.Variable,
            TagName = "",
            Message = $"Alarm{SelectedGroup.Alarms.Count + 1}",
            Condition = CompareOp.BitOn,       // 默认位报警：开关量/布尔监控最常见
            Threshold = 1,
            BitIndex = 0,
            Priority = 1,
            RequiresAck = true,
            Enabled = true,
            DelayMs = 0,
            Deadband = 0,
            DirectDataType = DataType.Bool,
            DirectDeviceId = LocalMemory.DeviceId
        };
        SelectedGroup.Alarms.Add(alarm);
        Items.Add(alarm);
        OnPropertyChanged(nameof(GroupAlarmCount));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;
        var selected = AlarmGrid.SelectedItems.Cast<AlarmDef>().ToList();
        foreach (var alarm in selected)
        {
            SelectedGroup.Alarms.Remove(alarm);
            Items.Remove(alarm);
        }
        OnPropertyChanged(nameof(GroupAlarmCount));
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 分组名合法性（C# 变量命名规则）检查
        var invalidGroups = Groups.Where(g => !CSharpIdentifier.IsValidCSharpIdentifier(g.Name)).Select(g => g.Name).ToList();
        if (invalidGroups.Count > 0)
        {
            _dialogService.ShowWarning($"分组名不符合 C# 变量命名规则: {string.Join(", ", invalidGroups)}", "校验错误");
            return;
        }
        // 分组名去重检查
        var groupDupes = Groups.GroupBy(g => g.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (groupDupes.Count > 0)
        {
            _dialogService.ShowWarning($"分组名重复: {string.Join(", ", groupDupes)}", "校验错误");
            return;
        }

        var allAlarms = Groups.SelectMany(g => g.Alarms).ToList();

        // 校验：报警消息不能为空
        var emptyMsg = allAlarms.Where(a => string.IsNullOrWhiteSpace(a.Message)).ToList();
        if (emptyMsg.Count > 0)
        {
            _dialogService.ShowWarning("报警消息不能为空，请填写后再确认。", "校验错误");
            return;
        }

        // 校验：数据来源为"变量"时变量名不能为空；为"直接地址"时地址不能为空
        foreach (var alarm in allAlarms)
        {
            if (alarm.DataSource == DataSourceType.DirectAddress)
            {
                if (string.IsNullOrWhiteSpace(alarm.DirectAddress))
                {
                    _dialogService.ShowWarning($"报警“{alarm.Message}”为直接地址模式，但未填写 PLC 地址。", "校验错误");
                    return;
                }
            }
            else if (string.IsNullOrWhiteSpace(alarm.TagName))
            {
                _dialogService.ShowWarning($"报警“{alarm.Message}”为变量模式，但未填写变量名。", "校验错误");
                return;
            }
        }

        _committed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>"自动"按钮：清除当前报警项的自定义显示颜色，恢复按优先级着色。</summary>
    private void AlarmColorAuto_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AlarmDef alarm)
        {
            alarm.DisplayColor = null;
            AlarmGrid.CommitEdit(DataGridEditingUnit.Row, true);
            AlarmGrid.Items.Refresh();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>数据来源下拉列表项（显示名 + 底层枚举值）。</summary>
public sealed class DataSourceOption
{
    public DataSourceType Value { get; }
    public string Display { get; }

    public DataSourceOption(DataSourceType value, string display)
    {
        Value = value;
        Display = display;
    }
}
