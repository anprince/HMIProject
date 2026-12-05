using Hmi.Controls;
using Hmi.Plugins.Sample.Widgets;
using Prism.Ioc;
using Prism.Modularity;

namespace Hmi.Plugins.Sample;

/// <summary>
/// 插件控件注册模块 —— 演示第三方如何向宿主登记自己的控件。
/// <para>
/// 与 <see cref="MesReportModule"/> 职责分离：本模块<b>只注册控件</b>，不碰
/// <c>IPanelRegistry</c>，因此 Studio 与 Runtime 两个宿主都能安全挂载
/// （Runtime 没有可停靠面板体系，挂载 MesReportModule 会解析失败）。
/// </para>
/// 注册时机说明：Prism 顺序为 <c>RegisterTypes → CreateShell → InitializeModules</c>，
/// 本模块的 <see cref="OnInitialized"/> 在 Shell 之后执行，因此：
/// <list type="bullet">
/// <item>渲染不受影响 —— <c>ScreenRenderer</c> 持有的是 registry 实例的引用而非快照；</item>
/// <item>工具箱靠 <see cref="WidgetRegistry.SchemasChanged"/> 事件重建，故也能显示出来。</item>
/// </list>
/// </summary>
public class SampleWidgetModule : IModule
{
    /// <summary>示例控件的类型鉴别名（注册表主键）</summary>
    public const string OutputCounterDiscriminator = "OutputCounter";

    /// <summary>气缸操作控件的类型鉴别名（注册表主键）</summary>
    public const string CylinderDiscriminator = "Cylinder";

    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        RegisterWidgets(containerProvider.Resolve<WidgetRegistry>());
    }

    /// <summary>
    /// 注册本插件的全部控件。与 Prism 解耦，便于非 Prism 宿主复用、也便于测试直接调用。
    /// </summary>
    public static void RegisterWidgets(WidgetRegistry registry)
    {
        // 一次调用完成四件事：多态 JSON 注册 + Schema（属性清单）+ 渲染工厂 + 运行时刷新委托
        registry.RegisterWidget<OutputCounterWidget>(
            OutputCounterDiscriminator,
            "产出计数",
            "插件示例",
            "TachometerAlt",
            OutputCounterRenderer.Render,
            OutputCounterRenderer.Update);

        // 气缸操作：点击写值由 IWriteActionSource 通用接线（Runtime 按 ElementTag 定位挂事件），
        // 两个到位信号经 IExtraTagNamesSource 进入画面级轮询，ValueUpdater 刷新活塞与指示灯
        registry.RegisterWidget<CylinderWidget>(
            CylinderDiscriminator,
            "气缸",
            "插件示例",
            "Sliders",
            CylinderRenderer.Render,
            CylinderRenderer.Update);
    }
}
