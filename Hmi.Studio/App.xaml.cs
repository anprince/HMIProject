// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using System.Windows;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;
using Hmi.Agent.Services;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Scripting.Editor;
using Hmi.Storage;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels;
using Hmi.Studio.ViewModels.Commands;
using NLog;

namespace Hmi.Studio;

public partial class App : PrismApplication
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private StudioAutomationHost? _automationHost;

    /// <summary>
    /// 启动参数里是否带了有效工程路径。
    /// </summary>
    /// <remarks>
    /// 无人值守启动（命令行/自动化指定工程）时不再弹「方案列表」——那个窗口是模态的，
    /// 会一直挡在界面前等用户点，而无人值守场景下没有人去点它。
    /// </remarks>
    internal static bool HasStartupProjectPath { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 必须在 base.OnStartup 之前判定：Shell 的 Loaded 处理要用这个标志决定弹不弹窗
        HasStartupProjectPath = e.Args.Length > 0
            && (File.Exists(e.Args[0]) || Directory.Exists(e.Args[0]));

        base.OnStartup(e);
        WidgetTypeRegistration.EnsureRegistered();
        ThemeManager.ApplySavedTheme();

        // 初始化脚本编辑器语法高亮主题（需在 ThemeManager 之后）
        EditorThemeManager.Initialize();

        StartAutomationService();
        OpenProjectFromCommandLine(e);
    }

    /// <summary>
    /// 支持 <c>Hmi.Studio.exe &lt;工程路径&gt;</c> 直接打开工程（.hproj 文件或开发模式目录），
    /// 与 Runtime 的启动约定保持一致；同时让「自动化联机验证」能在无人值守下进行。
    /// </summary>
    private async void OpenProjectFromCommandLine(StartupEventArgs e)
    {
        var path = e.Args.Length > 0 ? e.Args[0] : null;
        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            return;

        try
        {
            var shell = (Views.MainWindow)MainWindow!;
            var vm = (MainWindowViewModel)shell.DataContext;
            await vm.OpenProjectFromPathAsync(path);
            Logger.Info("[Startup] 命令行打开工程: {Path}", path);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[Startup] 命令行打开工程失败: {Path}", path);
        }
    }

    /// <summary>
    /// 启动本机自动化（MCP）端点。默认关闭——需在「参数配置 → 自动化服务」里开启并存盘，
    /// 下次启动才生效（端口/权限变更同理）。设置按角色分文件，这里只读 Studio 那份，
    /// 因此勾写工程权限不会再连带影响运行端。
    /// </summary>
    private void StartAutomationService()
    {
        try
        {
            _automationHost = Container.Resolve<StudioAutomationHost>();
            _automationHost.Start(AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio));

            Exit += async (_, _) =>
            {
                if (_automationHost != null) await _automationHost.StopAsync();
            };
        }
        catch (Exception ex)
        {
            // 自动化服务故障绝不能拖垮 Studio 启动
            Logger.Error(ex, "[Automation] Studio 自动化服务启动失败");
        }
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

        // 多语言：设计器要靠它把 @lang:key 解析成中文再画到画布上，
        // 否则设计预览里显示的是键本身（如 @lang:no_alarm）。
        // 与运行端共用同一套实现与内建语言包，设计预览才与运行表现一致。
        containerRegistry.RegisterSingleton<IResourceManager, ResourceManager>();
        containerRegistry.RegisterSingleton<ILocalizationService, LocalizationService>();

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
        // 工程格式不兼容的统一呈现（诊断窗口 + 复制摘要/AI 指令/导出诊断包）+ 内置 AI 升级向导
        containerRegistry.RegisterSingleton<IProjectUpgradeAssistant, LlmProjectUpgradeAssistant>();
        containerRegistry.RegisterSingleton<ProjectUpgradeAiService>();
        containerRegistry.RegisterSingleton<IProjectFormatErrorPresenter, ProjectFormatErrorPresenter>();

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

        // ─── 自动化（MCP）服务 ───
        // 必须从 Shell 的 DataContext 取 ViewModel：MainWindowViewModel 注册为 transient，
        // 若用 Container.Resolve<MainWindowViewModel>() 会拿到另一个实例（Project 恒为 null），
        // 表现为所有工具都报「Studio 当前没有打开工程」。工厂是延迟执行的，此时 Shell 已创建。
        containerRegistry.RegisterSingleton<StudioAutomationHost>(sp =>
        {
            var shell = (Views.MainWindow)System.Windows.Application.Current.MainWindow;
            var vm = (MainWindowViewModel)shell.DataContext;
            return new StudioAutomationHost(vm, System.Windows.Application.Current.Dispatcher);
        });
        // StudioMcpTools 不在此注册：它由 StudioAutomationHost.Start 注入 MCP 宿主自己的容器
        // （MCP 宿主用的是独立的 WebApplication ServiceCollection，Prism 容器里的注册对它不可见）。
    }
}
