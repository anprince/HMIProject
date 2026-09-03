using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>工具箱 ViewModel —— 管理控件分类列表和拖拽/双击创建</summary>
public partial class ToolboxViewModel : ObservableObject
{
    private readonly WidgetRegistry _registry;
    private List<ToolboxCategory> _allCategories = new();

    private bool _reloading;

    public ToolboxViewModel(WidgetRegistry registry)
    {
        _registry = registry;
        LoadAll();
        ApplyFilter();

        // Prism 顺序是 RegisterTypes → CreateShell → InitializeModules，本 VM 在 Shell 构造时就已快照了控件列表，
        // 插件在 IModule.OnInitialized（Shell 之后）注册的控件必须靠此事件通知才能进入工具箱。
        _registry.SchemasChanged += (_, _) => Reload();
    }

    /// <summary>
    /// 按注册表当前内容重建工具箱（供 <see cref="WidgetRegistry.SchemasChanged"/> 事件与宿主兜底调用）。
    /// 防重入：重建期间不会再次进入。
    /// </summary>
    public void Reload()
    {
        if (_reloading) return;
        _reloading = true;
        try
        {
            // 插件若在后台线程注册，需切回 UI 线程再改 ObservableCollection
            if (System.Windows.Application.Current?.Dispatcher is { } d && !d.CheckAccess())
            {
                d.Invoke(Rebuild);
                return;
            }
            Rebuild();
        }
        finally
        {
            _reloading = false;
        }
    }

    private void Rebuild()
    {
        LoadAll();
        ApplyFilter();
    }

    /// <summary>控件分类分组（用于 TreeView/ListBox 分组显示）</summary>
    public ObservableCollection<ToolboxCategory> Categories { get; } = new();

    /// <summary>平铺列表——所有控件按分类排序后的扁平列表（用于拖拽选择）</summary>
    public ObservableCollection<WidgetSchema> FlatItems { get; } = new();

    [ObservableProperty]
    private WidgetSchema? _selectedItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultCountText))]
    private string _filterText = "";

    /// <summary>搜索结果统计文本</summary>
    public string ResultCountText =>
        string.IsNullOrEmpty(FilterText) ? "" : $"{FlatItems.Count} 个匹配";

    partial void OnFilterTextChanged(string value)
    {
        ApplyFilter();
    }

    private void LoadAll()
    {
        _allCategories.Clear();
        var grouped = _registry.GetAllSchemas().GroupBy(s => s.Category).OrderBy(g => g.Key);
        foreach (var group in grouped)
        {
            var cat = new ToolboxCategory { Name = group.Key };
            foreach (var schema in group.OrderBy(s => s.DisplayName))
                cat.Items.Add(schema);
            _allCategories.Add(cat);
        }
    }

    /// <summary>根据 FilterText 重建 Categories/FlatItems</summary>
    private void ApplyFilter()
    {
        Categories.Clear();
        FlatItems.Clear();

        var filter = FilterText?.Trim() ?? "";
        var hasFilter = !string.IsNullOrEmpty(filter);

        foreach (var cat in _allCategories)
        {
            var filtered = hasFilter
                ? cat.Items.Where(s => s.DisplayName?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true
                    || s.Category?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true
                    || s.WidgetType?.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
                    .ToList()
                : cat.Items.ToList();

            if (filtered.Count == 0) continue;

            var newCat = new ToolboxCategory { Name = cat.Name };
            foreach (var schema in filtered)
            {
                newCat.Items.Add(schema);
                FlatItems.Add(schema);
            }
            Categories.Add(newCat);
        }
    }
}

public sealed class ToolboxCategory
{
    public string Name { get; set; } = "";
    public ObservableCollection<WidgetSchema> Items { get; } = new();
}
