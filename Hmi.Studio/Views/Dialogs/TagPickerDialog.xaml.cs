using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Core;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>变量(Tag)搜索选择弹窗：先按变量表（分组）筛选，再在分组内搜索/选择变量。</summary>
public partial class TagPickerDialog : Window
{
    private readonly List<TagGroup> _groups;
    private string _selectedTag = "";

    /// <summary>选中的变量 FullName（分组.变量名；用户确认后有效；取消则保持初始值）</summary>
    public string SelectedTag => _selectedTag;

    public TagPickerDialog(IEnumerable<TagGroup> groups, string? currentFullName)
    {
        InitializeComponent();
        _groups = groups?.Where(g => g != null && g.Tags != null).ToList() ?? new List<TagGroup>();
        _selectedTag = currentFullName ?? "";

        // 顶部分组下拉：预置全部分组，默认选中第一个分组
        GroupBox.ItemsSource = _groups;
        GroupBox.DisplayMemberPath = "Name";

        // 若当前已绑定变量（FullName）存在，定位其所在分组并回填选中
        var initialGroup = ResolveCurrentGroup();
        GroupBox.SelectedItem = initialGroup ?? _groups.FirstOrDefault();
        RefreshGroupTags(GroupBox.SelectedItem as TagGroup);

        SearchBox.Focus();
    }

    /// <summary>根据当前已绑定 FullName 反查所属分组（匹配前缀"分组名."），无则返回 null。</summary>
    private TagGroup? ResolveCurrentGroup()
    {
        if (string.IsNullOrEmpty(_selectedTag)) return null;
        var dot = _selectedTag.LastIndexOf('.');
        if (dot <= 0) return null;
        var groupName = _selectedTag[..dot];
        return _groups.FirstOrDefault(g => string.Equals(g.Name, groupName, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>切换分组 → 刷新当前分组内的变量列表。</summary>
    private void GroupBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshGroupTags(GroupBox.SelectedItem as TagGroup);
    }

    /// <summary>按当前选中分组刷新变量列表（含搜索过滤）。</summary>
    private void RefreshGroupTags(TagGroup? group)
    {
        var groupTags = group == null
            ? new List<TagItem>()
            : TagItem.FromGroup(group).ToList();
        _groupTags = groupTags;
        RefreshList(SearchBox.Text);
    }

    private List<TagItem> _groupTags = new();

    /// <summary>搜索框文本变化 → 实时过滤当前分组变量列表（按 FullName 子串匹配、大小写不敏感）</summary>
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshList(SearchBox.Text);
    }

    /// <summary>按关键字刷新列表并维护选中/计数</summary>
    private void RefreshList(string? keyword)
    {
        keyword = keyword?.Trim();
        List<TagItem> shown;
        if (string.IsNullOrEmpty(keyword))
        {
            shown = _groupTags;
        }
        else
        {
            shown = _groupTags.Where(t =>
                t.FullName.Contains(keyword, System.StringComparison.OrdinalIgnoreCase)).ToList();
        }

        TagList.ItemsSource = shown;
        CountText.Text = shown.Count == 0
            ? "无匹配变量"
            : $"共 {_groupTags.Count} 个变量，匹配 {shown.Count} 个";

        // 保留当前已选变量高亮（按 FullName 匹配）
        if (shown.Count > 0)
        {
            var selectIndex = shown.FindIndex(t => string.Equals(t.FullName, _selectedTag, System.StringComparison.OrdinalIgnoreCase));
            if (selectIndex < 0) selectIndex = 0;
            TagList.SelectedIndex = selectIndex;
            OkButton.IsEnabled = true;
        }
        else
        {
            TagList.SelectedIndex = -1;
            OkButton.IsEnabled = false;
        }
    }

    private void TagList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TagList.SelectedItem is TagItem tag)
            Confirm(tag.FullName);
    }

    private void TagList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && TagList.SelectedItem is TagItem tag)
        {
            Confirm(tag.FullName);
            e.Handled = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (TagList.SelectedItem is TagItem tag)
            Confirm(tag.FullName);
    }

    private void Confirm(string fullName)
    {
        _selectedTag = fullName;
        DialogResult = true;
        Close();
    }
}
