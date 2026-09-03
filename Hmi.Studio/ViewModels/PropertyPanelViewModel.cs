using CommunityToolkit.Mvvm.ComponentModel;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>属性面板 ViewModel —— 通过 PropertyGrid 的 TargetObject 直接绑定 Widget，反射驱动属性显示</summary>
public partial class PropertyPanelViewModel : ObservableObject
{
    /// <summary>当前编辑的 Widget（PropertyGrid 通过 TargetObject 绑定）</summary>
    [ObservableProperty]
    private Widget? _currentWidget;

    /// <summary>当前 Widget 的 Schema（PropertyGrid 通过 Schema 绑定）</summary>
    [ObservableProperty]
    private WidgetSchema? _currentSchema;

    /// <summary>刷新触发器（撤销/重做后 ++，触发 PropertyGrid.Refresh() 只读值不重建属性列表）</summary>
    [ObservableProperty]
    private int _refreshCounter;

    /// <summary>当前选中的控件名称</summary>
    [ObservableProperty]
    private string _widgetTitle = "";

    /// <summary>选中控件的类型名</summary>
    [ObservableProperty]
    private string _widgetTypeName = "";

    /// <summary>属性搜索过滤文本（实时过滤 PropertyGrid 中显示的属性行）</summary>
    [ObservableProperty]
    private string _filterText = "";

    /// <summary>设置要编辑的控件（直接赋值，单次 RebuildProperties）</summary>
    public void SetWidget(Widget? widget, WidgetSchema? schema)
    {
        CurrentWidget = widget;
        CurrentSchema = schema;
        WidgetTitle = widget?.Name ?? "";
        WidgetTypeName = schema?.DisplayName ?? "";
        // 切换控件时清空搜索过滤
        FilterText = "";
    }
}
