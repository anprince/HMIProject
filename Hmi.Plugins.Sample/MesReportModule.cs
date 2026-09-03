using Hmi.Controls;
using Prism.Ioc;
using Prism.Modularity;

namespace Hmi.Plugins.Sample;

/// <summary>
/// MES 报表演示模块 —— 演示如何以 Prism <see cref="IModule"/> 形式
/// 向 Studio 注册一个可停靠功能面板。
/// </summary>
public class MesReportModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        // 模块初始化完成后，把面板插件注册到宿主的 IPanelRegistry
        var panels = containerProvider.Resolve<IPanelRegistry>();
        panels.Register(new MesReportPanelPlugin());
    }
}
