using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Hmi.Plugins.Sample;

/// <summary>MES 报表示例 ViewModel —— 插件面板的数据源</summary>
public partial class MesReportViewModel : ObservableObject
{
    [ObservableProperty]
    private string _statusText = "MES 报表面板已就绪（示例插件）";

    [ObservableProperty]
    private ObservableCollection<string> _items = new()
    {
        "工单：WO-20260813-001",
        "工序：贴标",
        "良品数：980 / 1000",
        "不良数：20",
    };
}
