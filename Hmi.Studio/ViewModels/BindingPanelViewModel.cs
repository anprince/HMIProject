using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>变量绑定面板 ViewModel —— 将变量绑定到选中控件的属性</summary>
public partial class BindingPanelViewModel : ObservableObject
{
    private readonly WidgetRegistry _registry;

    [ObservableProperty] private Widget? _widget;
    [ObservableProperty] private WidgetSchema? _schema;
    [ObservableProperty] private string _selectedTagName = "";
    [ObservableProperty] private string _selectedProperty = "";
    [ObservableProperty] private string _selectedBindingMode = "Read";
    [ObservableProperty] private string _statusText = "";

    public ObservableCollection<TagItem> TagItems { get; } = new();
    public ObservableCollection<PropertyDef> BindableProperties { get; } = new();
    public ObservableCollection<string> BindingModes { get; } = new() { "Read", "ReadWrite" };
    public ObservableCollection<TagBinding> Bindings { get; } = new();

    public BindingPanelViewModel(WidgetRegistry registry)
    {
        _registry = registry;
    }

    /// <summary>设置当前编辑的 Widget</summary>
    public void SetWidget(Widget? widget, WidgetSchema? schema)
    {
        Widget = widget;
        Schema = schema;
        BindableProperties.Clear();

        if (schema != null)
        {
            foreach (var p in schema.Properties.Where(p => !string.IsNullOrEmpty(p.Name)))
                BindableProperties.Add(p);
        }

        LoadBindings();
    }

    /// <summary>加载变量列表（按分组生成 TagItem，显示"分组.变量名"）</summary>
    public void LoadTags(IEnumerable<TagGroup> groups)
    {
        TagItems.Clear();
        if (groups == null) return;
        foreach (var g in groups)
        {
            foreach (var item in TagItem.FromGroup(g))
                TagItems.Add(item);
        }
    }

    /// <summary>应用绑定——将选中的变量绑定到选中控件的指定属性</summary>
    [RelayCommand]
    private void ApplyBinding()
    {
        if (Widget == null)
        {
            StatusText = "请先选中一个控件";
            return;
        }
        if (string.IsNullOrEmpty(SelectedTagName))
        {
            StatusText = "请在下拉框中选择一个变量";
            return;
        }
        if (string.IsNullOrEmpty(SelectedProperty))
        {
            StatusText = "请选择要绑定的控件属性";
            return;
        }

        // 移除同属性已有的绑定
        var existing = Widget.Bindings.FirstOrDefault(b => b.Property == SelectedProperty);
        if (existing != null)
            Widget.Bindings.Remove(existing);

        var mode = SelectedBindingMode == "ReadWrite" ? BindingMode.ReadWrite : BindingMode.Read;
        Widget.Bindings.Add(new TagBinding
        {
            Property = SelectedProperty,
            TagName = SelectedTagName,
            Mode = mode
        });

        LoadBindings();
        StatusText = $"已将 {SelectedTagName} 绑定到 {SelectedProperty}";
    }

    /// <summary>移除选中绑定</summary>
    [RelayCommand]
    private void RemoveBinding(object? parameter)
    {
        if (Widget == null || parameter is not TagBinding binding) return;
        Widget.Bindings.Remove(binding);
        LoadBindings();
        StatusText = $"已移除绑定 {binding.TagName} → {binding.Property}";
    }

    /// <summary>刷新绑定列表</summary>
    private void LoadBindings()
    {
        Bindings.Clear();
        if (Widget == null) return;
        foreach (var b in Widget.Bindings)
            Bindings.Add(b);
    }
}
