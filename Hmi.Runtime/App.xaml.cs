using System.IO;
using System.Windows;
using System.Windows.Threading;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Runtime.Services;
using Hmi.Scripting;
using Hmi.Storage;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Hmi.Runtime;

public partial class App : PrismApplication
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>启动窗口选择的工程路径（null = Demo 模式或未设置）</summary>
    public static string? StartupProjectPath { get; private set; }
    /// <summary>是否为 Demo 启动模式</summary>
    public static bool StartupDemoMode { get; private set; }

    /// <summary>
    /// 程序化配置 NLog 文件日志（Runtime 无静态 nlog.config，若不在此初始化，
    /// 所有 Logger 都不会落盘，导致崩溃时零日志、无法定位）。
    /// </summary>
    private static void ConfigureLogging()
    {
        if (LogManager.Configuration != null) return;

        var cfg = new LoggingConfiguration();
        var fileTarget = new FileTarget("file")
        {
            FileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs", "Runtime-${shortdate}.log"),
            Layout = "${longdate}|${level:uppercase=true}|${logger}|${message:withexception=true}",
            MaxArchiveFiles = 30,
            ArchiveAboveSize = 10_000_000,
            ArchiveEvery = FileArchivePeriod.Day,
            Encoding = System.Text.Encoding.UTF8
        };
        var asyncFile = new AsyncTargetWrapper(fileTarget, 100, AsyncTargetWrapperOverflowAction.Discard);
        cfg.AddRule(LogLevel.Info, LogLevel.Fatal, asyncFile);
        LogManager.Configuration = cfg;
    }

    /// <summary>
    /// 安装 3 个全局异常处理，确保任何未捕获异常都落盘记录而非静默崩溃。
    /// UI 线程异常设 Handled=true 阻止进程退出；后台/Task 异常记日志但不吞（保留现场）。
    /// </summary>
    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error(args.Exception, "[DispatcherUnhandledException]");
            args.Handled = true; // 阻止 UI 线程未处理异常直接终止进程
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Logger.Fatal(args.ExceptionObject as Exception, "[AppDomain.UnhandledException] IsTerminating={IsTerminating}", args.IsTerminating);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error(args.Exception, "[TaskScheduler.UnobservedTaskException]");
            args.SetObserved(); // 防止未观察异常触发进程终止
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 必须先初始化日志，确保后续任何异常都能落盘
        ConfigureLogging();
        RegisterGlobalExceptionHandlers();

        var args = Environment.GetCommandLineArgs();
        var projectPath = args.Length > 1 ? args[1] : null;

        // 目录同样合法：ProjectService.LoadAsync 支持开发模式目录，
        // 此前只判 File.Exists 会让目录工程被静默忽略并回退到起始窗口（无人值守启动会卡住）
        if (!string.IsNullOrEmpty(projectPath)
            && (File.Exists(projectPath) || Directory.Exists(projectPath)))
        {
            // 命令行指定工程路径 → 直接加载
            StartupProjectPath = projectPath;
            StartupDemoMode = false;
        }
        else
        {
            // 显示起始窗口
            var startupWin = new Views.StartupWindow();
            var result = startupWin.ShowDialog();
            if (result == true)
            {
                StartupProjectPath = startupWin.SelectedProjectPath;
                StartupDemoMode = startupWin.IsDemoMode;
            }
            else
            {
                // 用户关闭起始窗口 → 退出应用
                Shutdown();
                return;
            }
        }

        try
        {
            // ⚡ 确定工程后立即显示启动窗口，替代主窗口加载期间的空白期；
            // 主窗口在工程加载完成、首帧就绪后才显示（见 RunStartupSequenceAsync）
            var splash = new Views.SplashWindow();
            splash.Show();
            _ = RunStartupSequenceAsync(splash, e);
        }
        catch (Exception ex)
        {
            Logger.Fatal(ex, "[Startup] App startup failed");
            System.Diagnostics.Debug.WriteLine($"App startup failed: {ex}");
            MessageBox.Show($"启动失败: {ex.Message}", "HMI Runtime",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    /// <summary>
    /// 启动序列：等启动窗口首帧上屏 → Prism 初始化（主窗口保持隐藏）→ 加载工程 →
    /// 显示主窗口，等其首帧渲染完成后关闭启动窗口（Splash → 主界面无缝切换）。
    /// </summary>
    private async Task RunStartupSequenceAsync(Views.SplashWindow splash, StartupEventArgs e)
    {
        try
        {
            splash.Report("正在初始化…");
            // 先让启动窗口完整上屏，之后 UI 线程的同步阻塞（SQLite 初始化、ZIP 解压等）
            // 期间用户看到的都是启动画面而非空白
            await splash.WaitForFirstRenderAsync();

            // ⚡ 先加载主题资源，确保 MainWindow 创建时 DynamicResource 可用
            ThemeManager.ApplySavedTheme();
            WidgetTypeRegistration.EnsureRegistered();

            base.OnStartup(e);  // Prism 初始化 → 创建 MainWindow（OnInitialized 已重写为不立即显示）

            var shell = (Views.MainWindow)MainWindow;  // InitializeShell 已设置 Application.MainWindow

            await shell.RunStartupAsync(new Progress<string>(splash.Report));

            // 主窗口在启动窗口之下渲染首帧，渲染完成后再撤掉启动窗口，避免任何空白闪烁
            shell.Show();
            await WaitForFirstRenderAsync(shell, TimeSpan.FromSeconds(3));
            splash.Close();

            // 自动化（MCP）服务：默认关闭，须在 Studio 的「参数配置 → 自动化服务」里开启
            StartAutomationService(shell);
        }
        catch (Exception ex)
        {
            Logger.Fatal(ex, "[Startup] App startup failed");
            System.Diagnostics.Debug.WriteLine($"App startup failed: {ex}");
            splash.Close();
            MessageBox.Show($"启动失败: {ex.Message}", "HMI Runtime",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    /// <summary>等待窗口首帧渲染完成（ContentRendered）；超时兜底防止极少数情况事件不触发。</summary>
    private static async Task WaitForFirstRenderAsync(Window window, TimeSpan timeout)
    {
        var rendered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? s, EventArgs args) => rendered.TrySetResult(true);
        window.ContentRendered += Handler;
        try
        {
            await Task.WhenAny(rendered.Task, Task.Delay(timeout));
        }
        finally
        {
            window.ContentRendered -= Handler;
        }
    }

    private RuntimeAutomationHost? _automationHost;

    /// <summary>
    /// 启动运行端自动化（MCP）端点。配置在 <c>%APPDATA%\HmiStudio\automation-settings.runtime.json</c>：
    /// 默认开启且只读（产线机通常只装运行端，默认关闭会让自动化永远开不起来）。
    /// 运行端**没有设置界面**，要放开写权限需手改该文件的 permissions，改完重启运行端生效。
    /// </summary>
    private void StartAutomationService(Views.MainWindow shell)
    {
        try
        {
            // 角色由存储层按参数注入（连接信息与设置都按角色分文件，与 Studio 互不覆盖）
            var options = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);
            options.ProjectPath = StartupProjectPath;

            _automationHost = new RuntimeAutomationHost(shell, Dispatcher);
            _automationHost.Start(options);

            Exit += async (_, _) =>
            {
                if (_automationHost != null) await _automationHost.StopAsync();
            };
        }
        catch (Exception ex)
        {
            // 自动化故障绝不能拖垮运行端启动（它连着产线设备）
            Logger.Error(ex, "[Automation] Runtime 自动化服务启动失败");
        }
    }

    /// <summary>base 实现仅设置 Application.MainWindow = shell，不显示窗口，照常调用。</summary>
    protected override void InitializeShell(Window shell)
    {
        base.InitializeShell(shell);
    }

    /// <summary>
    /// 不调用 base（base 会立即 MainWindow.Show()，导致加载期间主窗口带空白画面出现）。
    /// 主窗口由 RunStartupSequenceAsync 在工程加载完成、首帧就绪后显式 Show，
    /// 加载期间的视觉空白由 SplashWindow 覆盖。
    /// </summary>
    protected override void OnInitialized()
    {
    }

    protected override Window CreateShell() => Container.Resolve<Views.MainWindow>();

    protected override void ConfigureModuleCatalog(IModuleCatalog moduleCatalog)
    {
        // 只挂载「控件注册模块」：它不依赖可停靠面板体系，Runtime 同样适用。
        // 注意 MesReportModule 会 Resolve<IPanelRegistry>，Runtime 没有该服务，故不可挂载。
        moduleCatalog.AddModule<Hmi.Plugins.Sample.SampleWidgetModule>();
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        // 存储服务
        containerRegistry.RegisterSingleton<IProjectService, ProjectService>();

        // 数据记录仓储（SQLite 持久化）
        // 报警/趋势/日志库按方案隔离存放到 Data\RuntimeData\<方案标识>\runtime.db，
        // 与 modbuspro.dat/delta 同级，替换方案文件不丢历史记录。
        // Demo 模式（StartupProjectPath 为 null）回退到 default 方案目录。
        containerRegistry.RegisterSingleton<Hmi.Core.IDataRecordRepository>(sp =>
        {
            var dbDir = RuntimePaths.GetDataDirectory(App.StartupProjectPath);
            var dbPath = Path.Combine(dbDir, "runtime.db");
            Directory.CreateDirectory(dbDir);
            // 不在此处建表：仓储在首次数据操作时惰性完成初始化（建表 + WAL/busy_timeout），
            // 避免在 DI 解析期同步阻塞启动流程。
            return new SqlSugarRecordRepository($"Data Source={dbPath}");
        });

        // 引擎核心服务（单例，全局共享）
        containerRegistry.RegisterSingleton<DeviceManager>();
        containerRegistry.RegisterSingleton<TagCache>();

        // 驱动工厂：Runtime 只依赖接口，具体驱动类型（HslDeviceDriver/SimDriver）由 Hmi.Drivers 提供
        containerRegistry.RegisterSingleton<Hmi.Core.IDeviceDriverFactory, Hmi.Drivers.DefaultDriverFactory>();

        // SHModbusPro 生命周期（数据池 + 本地驱动 + 外部 Server）也收口到 Hmi.Drivers
        containerRegistry.RegisterSingleton<Hmi.Core.IShModbusProService, Hmi.Drivers.ShModbusProService>();

        // 本地化服务（包裹 IResourceManager）
        containerRegistry.RegisterSingleton<ILocalizationService>(sp =>
        {
            var rm = new ResourceManager();
            // 默认加载内建语言包
            var svc = new LocalizationService(rm);
            return svc;
        });

        // 控件注册表（渲染分派与插件控件注册的统一入口；必须与 ScreenRenderer 共用同一实例）
        containerRegistry.RegisterSingleton<WidgetRegistry>(_ => WidgetRegistry.CreateDefault());

        // ScreenRenderer（注入注册表 + 文本解析器）
        containerRegistry.RegisterSingleton<ScreenRenderer>(sp =>
        {
            var localizer = sp.Resolve<ILocalizationService>();
            return new ScreenRenderer(sp.Resolve<WidgetRegistry>(), text => localizer.GetString(text));
        });

        // PollEngine（单例，提供 Channel 订阅能力）
        containerRegistry.RegisterSingleton<PollEngine>();

        // 性能监控（订阅 Channel 收集指标，M4-1）
        containerRegistry.RegisterSingleton<PerformanceMonitor>(sp =>
        {
            var engine = sp.Resolve<PollEngine>();
            var reader = engine.Subscribe();
            var monitor = new PerformanceMonitor(reader);
            monitor.Start();
            return monitor;
        });

        // 用户认证服务（单例，PBKDF2 验证 + 会话超时 + 审计日志）
        containerRegistry.RegisterSingleton<Hmi.Engine.IAuthService>(sp =>
        {
            var repo = sp.Resolve<Hmi.Core.IDataRecordRepository>();
            return new AuthService();
        });

        // 报警服务（包装 AlarmEvaluator + 持久化 + 声光调度）
        containerRegistry.RegisterSingleton<IAlarmService>(sp =>
        {
            var engine = sp.Resolve<PollEngine>();
            var reader = engine.Subscribe();
            var repo = sp.Resolve<Hmi.Core.IDataRecordRepository>();
            return new AlarmService(reader, Array.Empty<AlarmDef>(), repository: repo);
        });

        // 保留 AlarmEvaluator 直接注册（向后兼容）
        containerRegistry.RegisterSingleton<AlarmEvaluator>(sp =>
        {
            var engine = sp.Resolve<PollEngine>();
            var reader = engine.Subscribe();
            return new AlarmEvaluator(reader, Array.Empty<AlarmDef>());
        });

        // 趋势缓冲：订阅推迟到 TrendBuffer.Start()。
        // 不能在此处 engine.Subscribe()——运行端目前并不启动 TrendBuffer，
        // 提前订阅会让通道无人读取，随轮询无上限堆积。
        containerRegistry.RegisterSingleton<TrendBuffer>(sp =>
        {
            var engine = sp.Resolve<PollEngine>();
            var repo = sp.Resolve<Hmi.Core.IDataRecordRepository>();
            return new TrendBuffer(engine, 3600, repo);
        });

        // ─── 脚本引擎 ───

        // CSharpScriptEngine（单例，编译缓存全局共享）
        containerRegistry.RegisterSingleton<CSharpScriptEngine>();

        // ScriptExecutor（通过 PollEngine.Subscribe() 获取独立 Channel，对标 AlarmEvaluator）
        containerRegistry.RegisterSingleton<ScriptExecutor>(sp =>
        {
            var engine = sp.Resolve<PollEngine>();
            var reader = engine.Subscribe();
            var scriptEngine = sp.Resolve<CSharpScriptEngine>();
            // ScriptHost 由 MainWindow 注入（需要画面导航等上下文），此处先创建占位 host
            var host = new ScriptContext();
            return new ScriptExecutor(reader, scriptEngine, host);
        });

        // ScriptScheduler（OnTimer 脚本调度器）
        containerRegistry.RegisterSingleton<ScriptScheduler>(sp =>
        {
            var scriptEngine = sp.Resolve<CSharpScriptEngine>();
            var host = new ScriptContext();
            return new ScriptScheduler(scriptEngine, host);
        });
    }
}
