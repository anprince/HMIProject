using Hmi.Controls;
using Hmi.Plugins.Sample.Views;

namespace Hmi.Plugins.Sample;

/// <summary>MES 报表面板插件 —— 实现 <see cref="IDockablePanelPlugin"/> 契约</summary>
public class MesReportPanelPlugin : IDockablePanelPlugin
{
    public string ContentId => "MesReport";
    public string Title => "MES 报表";
    public string? MenuLabel => "MES 报表";

    public object CreateContent()
    {
        var view = new MesReportView { DataContext = new MesReportViewModel() };
        return view;
    }
}
