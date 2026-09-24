using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Core.Validation;
using Hmi.Engine;
using Hmi.Storage;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class VariablesDialog : Window
{
    public ObservableCollection<TagGroup> Groups { get; } = new();
    public ObservableCollection<Tag> Tags { get; } = new();
    public List<DeviceOption> DeviceIds { get; } = new();
    public string FilterText { get; set; } = "";
    private bool _committed;
    private readonly IMessageDialogService _dialogService;

    private TagGroup? _selectedGroup;
    public TagGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            _selectedGroup = value;
            CacheGroupName();
            // 纯代码管理：显式写回重命名输入框，避免嵌套路径绑定在切换分组时不可靠重求值
            if (GroupNameBox != null)
                GroupNameBox.Text = _selectedGroup?.Name ?? "";
            OnPropertyChanged(nameof(GroupTagCount));
            RefreshTags();
        }
    }

    public string GroupTagCount => _selectedGroup == null
        ? ""
        : $"（{_selectedGroup.Tags.Count} 个变量）";

    // 记录当前分组名的合法缓存，用于失焦校验失败时回退
    private string _cachedGroupName = "";

    private void CacheGroupName()
    {
        _cachedGroupName = _selectedGroup?.Name ?? "";
    }

    private readonly List<DeviceConfig> _devices = new();
    private readonly int _addressMergeGap;

    public VariablesDialog(IEnumerable<TagGroup> existingGroups, IEnumerable<DeviceConfig> devices,
        IMessageDialogService dialogService, int addressMergeGap = 5)
    {
        InitializeComponent();
        DataContext = this;
        _dialogService = dialogService;
        _addressMergeGap = addressMergeGap;

        foreach (var group in existingGroups)
            Groups.Add(group);

        // 无任何分组时自动创建默认分组，保证右侧变量表始终可编辑
        if (Groups.Count == 0)
            Groups.Add(new TagGroup { Name = ExcelExportService.DefaultGroupName });

        SelectedGroup = Groups[0];

        // 构建设备下拉列表：真实 PLC 设备 + 末尾追加本机内存（ModbusPro）
        DeviceIds.Clear();
        _devices.Clear();
        foreach (var dev in devices)
        {
            DeviceIds.Add(new DeviceOption(dev.Id, dev.Id));
            _devices.Add(dev);
        }
        DeviceIds.Add(new DeviceOption(LocalMemory.DeviceId, LocalMemory.DisplayName));

        // 填充下拉列枚举值
        TypeCol.ItemsSource = Enum.GetValues<DataType>();
        ScanCol.ItemsSource = Enum.GetValues<ScanClass>();
        AccessCol.ItemsSource = Enum.GetValues<AccessMode>();

        RefreshLoadHint();
    }

    /// <summary>
    /// 配置期负载提示：按当前变量表估算每轮协议往返数与耗时。
    /// 估算直接复用运行时的地址合并逻辑（<see cref="ScanBudgetAdvisor"/>），只提示、不改运行时行为。
    /// </summary>
    public void RefreshLoadHint()
    {
        if (LoadHintText == null) return;

        var allTags = Groups.SelectMany(g => g.Tags).ToList();
        if (allTags.Count == 0)
        {
            LoadHintText.Text = "";
            return;
        }

        var report = ScanBudgetAdvisor.Analyze(allTags, _devices, _addressMergeGap);
        if (report.Items.Count == 0)
        {
            LoadHintText.Text = $"本机内存/未配置设备共 {allTags.Count} 个变量，不产生 PLC 协议往返";
            LoadHintText.Foreground = System.Windows.Media.Brushes.Gray;
            return;
        }

        if (report.HasOverBudget)
        {
            var worst = report.OverBudgetItems.First();
            LoadHintText.Text = $"⚠ 扫描负载超预算：{worst.Suggestions[0]}";
            LoadHintText.Foreground = System.Windows.Media.Brushes.OrangeRed;
            return;
        }

        var heaviest = report.Items.First();
        LoadHintText.Text =
            $"扫描负载：{report.Items.Count} 组 / {allTags.Count} 个变量，最重一组 " +
            $"{heaviest.DeviceId} [{heaviest.Scan}] 预估 {heaviest.EstimatedRequests} 次往返 / {heaviest.EstimatedMs:F0} ms" +
            $"（预算 {heaviest.BudgetMs:F0} ms）";
        LoadHintText.Foreground = System.Windows.Media.Brushes.Gray;
    }

    public List<TagGroup> GetResult() => _committed ? Groups.ToList() : new List<TagGroup>();

    // ─── 分组操作 ───

    private void GroupList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 通过绑定 SelectedGroup 自动触发 RefreshTags
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = new TagGroup { Name = $"变量组{Groups.Count + 1}" };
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
    private TagGroup? GetContextMenuTarget(object sender)
    {
        var menuItem = sender as MenuItem;
        var listBox = (menuItem?.Parent as ContextMenu)?.PlacementTarget as ListBox ?? GroupList;
        var pos = Mouse.GetPosition(listBox);
        var hit = listBox.InputHitTest(pos) as DependencyObject;
        var item = ItemsControl.ContainerFromElement(listBox, hit) as ListBoxItem;
        return item?.DataContext as TagGroup;
    }

    private void RefreshTags()
    {
        Tags.Clear();
        if (SelectedGroup != null)
        {
            foreach (var tag in SelectedGroup.Tags)
                Tags.Add(tag);
        }
        OnPropertyChanged(nameof(GroupTagCount));
    }

    /// <summary>失焦校验：统一走 CommitGroupName。</summary>
    private void GroupNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitGroupName();
    }

    /// <summary>回车提交分组名并移焦到变量表，触发随后的失焦校验。</summary>
    private void GroupNameBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            CommitGroupName();
            TagGrid.Focus();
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

    // ─── 分组内变量操作 ───

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;

        var tag = new Tag
        {
            Name = $"Tag{SelectedGroup.Tags.Count + 1}",
            // 新增变量默认指向本机内存（ModbusPro），便于离线开发与本机互通
            DeviceId = LocalMemory.DeviceId,
            Address = $"D{SelectedGroup.Tags.Count * 10}",
            DataType = DataType.Int16,
            Access = AccessMode.ReadWrite,
            Scan = ScanClass.Normal
        };
        SelectedGroup.Tags.Add(tag);
        Tags.Add(tag);
        OnPropertyChanged(nameof(GroupTagCount));
        RefreshLoadHint();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;
        var selected = TagGrid.SelectedItems.Cast<Tag>().ToList();
        foreach (var tag in selected)
        {
            SelectedGroup.Tags.Remove(tag);
            Tags.Remove(tag);
        }
        OnPropertyChanged(nameof(GroupTagCount));
        RefreshLoadHint();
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
        // 变量名合法性（C# 变量命名规则，空名/非法名均拦截），按分组提示便于定位
        var invalidTags = new List<string>();
        foreach (var g in Groups)
        {
            var bad = g.Tags.Where(t => !CSharpIdentifier.IsValidCSharpIdentifier(t.Name)).Select(t => t.Name).ToList();
            if (bad.Count > 0)
                invalidTags.Add($"{g.Name} 分组: {string.Join(", ", bad)}");
        }
        if (invalidTags.Count > 0)
        {
            _dialogService.ShowWarning($"变量名不符合 C# 变量命名规则: {string.Join("；", invalidTags)}", "校验错误");
            return;
        }
        // 变量名分组内去重（同一分组内变量名不重名即可；不同分组允许同名，运行时以"分组.变量名"区分）
        var dupesByGroup = new List<string>();
        foreach (var g in Groups)
        {
            var groupDupNames = g.Tags.GroupBy(t => t.Name).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
            if (groupDupNames.Count > 0)
                dupesByGroup.Add($"{g.Name} 分组: {string.Join(", ", groupDupNames)}");
        }
        if (dupesByGroup.Count > 0)
        {
            _dialogService.ShowWarning($"同一变量表内变量名重复: {string.Join("；", dupesByGroup)}", "校验错误");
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

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
