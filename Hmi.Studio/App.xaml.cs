using System.Windows;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;
using Hmi.Agent.Services;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Scripting.Editor;
using Hmi.Storage;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels;
using Hmi.Studio.ViewModels.Commands;

namespace Hmi.Studio;

public partial class App : PrismApplication
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WidgetTypeRegistration.EnsureRegistered();
        ThemeManager.ApplySavedTheme();

        // 初始化脚本编辑器语法高亮主题（需在 ThemeManager 之后）
        EditorThemeManager.Initialize();
    }

    protected override Window CreateShell() => Container.Resolve<Views.MainWindow>();

    protected override void ConfigureModuleCatalog(IModuleCatalog moduleCatalog)
    {
        // 插件功能模块在此追加（模块的 RegisterTypes/OnInitialized 在 Shell 创建之后执行，
        // 因此模块内只应注册插件面板等非 Shell 依赖的内容）
        moduleCatalog.AddModule<Hmi.Plugins.Sample.MesReportModule>();

        // 插件控件模块：注册第三方控件（渲染工厂 + 运行时刷新委托 + 属性清单）。
        // 工具箱会在 WidgetRegistry.SchemasChanged 事件驱动下重建，故此处注册晚于 Shell 也能显示。
        moduleCatalog.AddModule<Hmi.Plugins.Sample.SampleWidgetModule>();
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        // 注意：Prism 的初始化顺序是 RegisterTypes → CreateShell → InitializeModules。
        // Shell（MainWindow）依赖的服务必须在宿主 RegisterTypes 里注册，
        // 不能放入 IModule.RegisterTypes（那会在 Shell 之后才执行）。

        // 可停靠面板注册表（插件通过它注册面板）
        containerRegistry.RegisterSingleton<IPanelRegistry, PanelRegistry>();

        // 存储服务
        containerRegistry.RegisterSingleton<IProjectService, ProjectService>();
        containerRegistry.RegisterSingleton<IRecentProjectRepository, RecentProjectRepository>();

        // 引擎核心服务
        containerRegistry.RegisterSingleton<DeviceManager>();
        containerRegistry.RegisterSingleton<TagCache>();
        containerRegistry.RegisterSingleton<RecipeManager>();

        // 控件注册表和 Schema（单例）。
        // 插件可在 IModule.OnInitialized 中 Resolve<WidgetRegistry>() 调用 RegisterWidget<T>() 注册自己的控件；
        // 由于 ScreenRenderer 持有的是同一实例引用，注册后画布与工具箱立即可见。
        containerRegistry.RegisterSingleton<WidgetRegistry>(_ => WidgetRegistry.CreateDefault());

        // Undo/Redo——每个视图有自己的实例
        containerRegistry.Register<UndoRedoManager>();

        // UI 服务抽象层（解耦 ViewModel 对 WPF View 类型的直接依赖）
        containerRegistry.RegisterSingleton<IMessageDialogService, WpfDialogService>();
        containerRegistry.RegisterSingleton<IFileDialogService, WpfFileDialogService>();
        containerRegistry.RegisterSingleton<IProcessService, SystemProcessService>();
        containerRegistry.RegisterSingleton<IStudioDialogService, StudioDialogService>();

        // 画布交互服务（每个 View 独立实例，因为持有画布状态）
        containerRegistry.Register<IDesignCanvasService, DesignCanvasService>();

        // 窗口布局服务（每个 View 独立实例）
        containerRegistry.Register<IWindowLayoutService, WindowLayoutService>();

        // ViewModel 注册
        containerRegistry.Register<MainWindowViewModel>();
        containerRegistry.Register<ToolboxViewModel>();
        containerRegistry.Register<PropertyPanelViewModel>();
        containerRegistry.Register<ProjectTreeViewModel>();
        containerRegistry.Register<BindingPanelViewModel>();

        // AI Agent 服务
        containerRegistry.RegisterSingleton<WidgetSchemaExporter>();
        containerRegistry.RegisterSingleton<IAgentService, LlmAgentService>();
        containerRegistry.RegisterSingleton<StudioAgentService>();
    }
}
