using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse; // 避免与 System.IO.Path 冲突，仅别名导入所需 Shape 类型
using Polygon = System.Windows.Shapes.Polygon; // 同上：仪表指针用的多边形类型
using System.Runtime.CompilerServices;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Runtime.Views.Controls;
using Hmi.Scripting;
using Hmi.Storage;

namespace Hmi.Runtime.Views;

public partial class MainWindow : Window, IDisposable
{
    private static readonly NLog.ILogger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly IProjectService _projectService;
    private readonly DeviceManager _dm;
    private readonly Hmi.Core.IDeviceDriverFactory _driverFactory;
    private readonly TagCache _cache;
    private readonly PollEngine _engine;
    private readonly IAlarmService _alarmService;
    private readonly TrendBuffer _trendBuffer;
    private readonly ScreenRenderer _renderer;

    /// <summary>控件注册表——与 ScreenRenderer 共用同一实例；运行时刷新插件控件时按它查 ValueUpdater</summary>
    private readonly WidgetRegistry _widgetRegistry;

    private readonly IAuthService _auth;
    private readonly IDataRecordRepository _auditRepo;
    private readonly ILocalizationService _localizer;
    private readonly PerformanceMonitor _perf;
    private readonly CSharpScriptEngine _scriptEngine;
    private readonly ScriptExecutor _scriptExecutor;
    private readonly ScriptScheduler _scriptScheduler;
    private readonly EventLogBuffer _eventBuffer = new();

    // ─── 分层画面引用（底层 / 中层 / 顶层）───
    private Screen _currentMainScreen;
    private Screen? _currentBottomScreen;
    private Screen? _currentMiddleScreen;
    private Screen? _currentTopScreen;
    private Project? _project;
    private string? _projectDirectory;
    private string? _projectSourcePath; // 原始加载路径（.hproj 或工程目录），用于退出时回写单文件
    private bool _alarmActive;
    private bool _needsFullRender = true; // 导航后需要重建
    private readonly DispatcherTimer _uiTimer = new();
    private int _idleSeconds;
    private readonly DispatcherTimer _idleTimer = new();

    // 动画定时器（独立 50ms，驱动管道流动/鼓风机旋转/传送带运动，与 200ms 数据刷新解耦）
    private readonly DispatcherTimer _animTimer = new();
    private DateTime _lastAnimTick = DateTime.UtcNow;










    // SHModbusPro 生命周期服务（实现在 Hmi.Drivers.ShModbusProService，本窗口仅 Start/Stop）
    private readonly Hmi.Core.IShModbusProService _modbus;

    /// <summary>数字小键盘会话宿主（视图 + 编辑器 + 定位/就地编辑）。</summary>
    private readonly NumericKeypadPresenter _keypad;

    /// <summary>标题栏+状态栏高度补偿（px）</summary>
    private const double ChromeHeight = 60; // 32 title + 28 status

    public MainWindow(
        IProjectService projectService,
        DeviceManager deviceManager,
        Hmi.Core.IDeviceDriverFactory driverFactory,
        Hmi.Core.IShModbusProService modbusService,
        TagCache tagCache,
        PollEngine pollEngine,
        IAlarmService alarmService,
        TrendBuffer trendBuffer,
        ScreenRenderer renderer,
        WidgetRegistry widgetRegistry,
        IAuthService authService,
        IDataRecordRepository auditRepository,
        ILocalizationService localizer,
        PerformanceMonitor perfMonitor,
        CSharpScriptEngine scriptEngine,
        ScriptExecutor scriptExecutor,
        ScriptScheduler scriptScheduler)
    {
        InitializeComponent();

        _keypad = new NumericKeypadPresenter(
            FloatingKeypadHost, ScreenHost,
            new ProjectKeypadSurfaceFactory(NumericKeypad, () => _project, renderer),
            message => StatusMessageText.Text = message,
            FontFamily);

        _projectService = projectService;
        _dm = deviceManager;
        _driverFactory = driverFactory;
        _modbus = modbusService;
        _modbus.Degraded += OnModbusDegraded;
        _cache = tagCache;
        _engine = pollEngine;
        _alarmService = alarmService;
        _trendBuffer = trendBuffer;
        _renderer = renderer;
        // 弹窗元件的占位文案需要「画面 Id → 画面名」；渲染器不持有工程，用闭包取当前工程（工程可重复加载）
        _renderer.ScreenNameResolver = id => _project?.FindScreen(id)?.Name;
        _widgetRegistry = widgetRegistry;
        _auth = authService;
        _auditRepo = auditRepository;
        _localizer = localizer;
        _perf = perfMonitor;
        _scriptEngine = scriptEngine;
        _scriptExecutor = scriptExecutor;
        _scriptScheduler = scriptScheduler;

        _currentMainScreen = new Screen { Name = "Screen1", Width = 1024, Height = 768 };

        SetupLanguage();
        SetupAuthEvents();
        SetupIdleDetection();
        SetupAlarmEvents();
        SetupSoundPlayer();
        SetupEventDisplay();

        // 关闭兜底：无论从哪条路径关闭窗口，都保证服务被停止（ShutdownServices 幂等）。
        // 主路径 Exit_Click 已显式调用；此处覆盖非正常关闭路径，补齐原先只是注释承诺的兜底。
        Closed += (_, _) => Dispose();
    }

    /// <summary>
    /// 启动加载序列（由 App 在启动窗口显示后调用；此时窗口尚未 Show，加载完成后由 App 显式显示）。
    /// 原 Loaded 事件逻辑迁移至此：按启动模式加载工程/Demo → 启动定时器 → 首次渲染。
    /// 加载失败完整回退 Demo 模式，异常不外抛，保证主窗口总能进入可交互状态。
    /// </summary>
    public async Task RunStartupAsync(IProgress<string>? progress = null)
    {
        try
        {
            if (!string.IsNullOrEmpty(App.StartupProjectPath))
            {
                await LoadProjectAsync(App.StartupProjectPath, progress);
            }
            else
            {
                // Demo 模式或未选择工程 → 默认 Demo
                progress?.Report("正在准备界面…");
                await Task.Yield();
                BuildDemoScreen();
                StartEngine();
            }
            _perf.SetTotalTags(_engine.TagCount);
            progress?.Report("正在准备界面…");
            await Task.Yield();
            SetupUITimer();
            RefreshScreen();

            // 诊断：首帧渲染后确认界面语种（现场排查"为什么还是中文"）
            Logger.Info("[Language] 首帧渲染完成: 当前={Lang}", _localizer.CurrentLanguage);
        }
        catch (ProjectFormatException formatEx)
        {
            // 工程结构与当前程序不兼容：这不是"读文件出错"，而是"版本不对"。
            // 现场必须拿到可操作的诊断（哪一屏、哪个控件、哪个字段），并把报告落盘以便回传。
            var reportPath = WriteProjectFormatReport(formatEx.Report);
            Logger.Error(formatEx, "工程格式与当前程序不兼容，已回退 Demo 模式");

            progress?.Report("工程格式不兼容，已回退 Demo 模式");
            MessageBox.Show(
                "工程与当前版本不兼容，已回退 Demo 模式。\n\n" +
                formatEx.Report.ToSummaryText(maxIssues: 6) + "\n\n" +
                (reportPath != null ? $"完整诊断已保存：\n{reportPath}\n\n" : "") +
                "请用 Hmi.ProjectDoctor 升级该工程后再试。",
                "HMI Runtime - 工程格式不兼容",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            FallbackToDemo();
        }
        catch (Exception ex)
        {
            // 加载失败 → 完整回退到 Demo 模式
            System.Diagnostics.Debug.WriteLine($"Runtime startup failed: {ex}");
            progress?.Report("加载失败，已回退 Demo 模式");
            MessageBox.Show(
                $"加载工程失败: {ex.Message}\n将启动 Demo 模式。",
                "HMI Runtime",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            FallbackToDemo();
        }
    }

    /// <summary>加载/格式失败后的统一回退：进入 Demo 模式，保证窗口始终可交互。</summary>
    private void FallbackToDemo()
    {
        BuildDemoScreen();
        StartEngine();
        _perf.SetTotalTags(_engine.TagCount);
        SetupUITimer();
        RefreshScreen();
    }

    /// <summary>
    /// 把脱敏后的格式诊断写到 Logs 目录，便于现场把文件发回来定位。
    /// 返回实际写出的路径；写失败时返回 null（不影响回退流程）。
    /// </summary>
    private static string? WriteProjectFormatReport(ProjectFormatReport report)
    {
        try
        {
            var directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, $"project-format-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(file, report.Redacted().ToJson(), new System.Text.UTF8Encoding(false));
            return file;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "写入工程格式诊断报告失败");
            return null;
        }
    }

    // ─── 标题栏拖动 ───

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private LanguageSelector? _langSelector;

    private void SetupLanguage()
    {
        // 语言下拉挂到状态栏。词条要等工程加载后才可用，所以这里只建控件，
        // 列表与选中项统一在 ApplyStartupLanguage() 里刷新（否则下拉永远是空的）。
        _langSelector = new LanguageSelector(_localizer);
        LangSelectorHost.Content = _langSelector;

        // 语言切换：默认语种记忆 + 增量刷文本（不再无条件整屏重建，避免丢输入焦点/滚动位置）
        _localizer.LanguageChanged += () =>
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // 只改内存；退出时由 KickOffRepackageAndShutdown 随工程一起写回 .hproj
                if (_project != null && !string.IsNullOrEmpty(_localizer.CurrentLanguage))
                    _project.Runtime.LastLanguage = _localizer.CurrentLanguage;

                RefreshLocalizedTextsOnLanguageChange();
            }));
        };
    }

    /// <summary>
    /// 语言切换后的重绘：纯文本控件原地改文案，渲染期生成表头的复杂控件按元素替换；
    /// 只有拿不到父容器或重建抛异常时才退回整屏重建。
    /// </summary>
    private void RefreshLocalizedTextsOnLanguageChange()
    {
        // 首屏还没渲染（启动时 ApplyStartupLanguage 会触发一次）：交给随后的首次渲染，
        // 渲染器本来就会按当前语言解析。
        if (ScreenHost.Children.Count == 0) return;

        // 弹窗里的文案也是渲染期生成的，先关掉（用户切完语言需要时重新打开）
        CloseAllPopups(PopupCloseReason.LanguageSwitch, rebuildPolling: false);

        // 键盘画面/标题也是渲染期生成的：收起，下次打开按新语言重建
        CloseNumericInput();

        foreach (var (widget, element) in _renderer.RefreshLocalizedTexts(ScreenHost))
        {
            var parent = element.Parent as Panel;
            var index = parent?.Children.IndexOf(element) ?? -1;
            if (parent == null || index < 0)
            {
                _needsFullRender = true;
                break;
            }

            try
            {
                var fresh = _renderer.Render(widget, false);
                parent.Children[index] = fresh;
                RegisterWidgetEventsFor(fresh, widget);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[Language] 控件按元素重建失败，回退整屏重建: widget={Widget}",
                    widget.GetType().Name);
                _needsFullRender = true;
                break;
            }
        }

        RefreshScreen();
    }

    /// <summary>
    /// 启动/加载工程后确定界面语言：上次选择的语种 → 工程默认语言 → 第一个可用语言。
    /// 同时刷新语言下拉的列表与选中项（词条此时才加载完成）。
    /// </summary>
    private void ApplyStartupLanguage()
    {
        var available = _localizer.GetLanguages().ToList();
        if (available.Count == 0)
        {
            Logger.Warn("[Language] 工程没有可用语言表，界面语种保持默认（{Lang}）", _localizer.CurrentLanguage);
            return;
        }

        var preferred = LanguageResolver.Resolve(available, _project?.Runtime.LastLanguage,
            _project?.DefaultLanguage);
        if (preferred == null) return;

        Logger.Info("[Language] 可用={Available} 上次={Last} 工程默认={Default} → 选中={Chosen}",
            string.Join(",", available), _project?.Runtime.LastLanguage ?? "(无)",
            _project?.DefaultLanguage ?? "(无)", preferred);

        if (!string.Equals(_localizer.CurrentLanguage, preferred, StringComparison.Ordinal))
            _localizer.SetLanguage(preferred);

        _langSelector?.RefreshList();
    }

    /// <summary>写审计日志（fire-and-forget）：同时推入内存缓冲供 EventDisplay 实时显示，并落库持久化</summary>
    private void Audit(string action, string message)
    {
        try
        {
            var entry = new EventLogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = "Audit",
                Module = "Runtime",
                Message = message,
                Operator = _auth.CurrentUser?.Username,
                Detail = action
            };
            _eventBuffer.Add(entry);
            _ = _auditRepo.InsertEventLogAsync(entry);
        }
        catch { /* 审计日志失败不影响主流程 */ }
    }

    private void SetupAuthEvents()
    {
        _auth.OnUserChanged += user =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateUserDisplay(user);
                // 同步回填画面上的「当前用户」显示元件（UserLoginWidget.DisplayMode=CurrentUser）
                RefreshUserDisplays();
            }));
        };

        _auth.OnSessionTimeout += () =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                MessageBox.Show("会话已超时，请重新登录", "HMI Runtime",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }));
        };
    }

    private void UpdateUserDisplay(UserInfo? user)
    {
        if (user != null)
        {
            LoginBtn.Content = "👤 " + (string.IsNullOrEmpty(user.DisplayName) ? user.Username : user.DisplayName);
            LoginBtn.SetResourceReference(Control.BackgroundProperty, "ThemeSuccessColor");
            LoginBtn.ToolTip = $"权限: {user.Permissions}, 安全级别: {user.SecurityLevel}";
        }
        else
        {
            LoginBtn.Content = "登录";
            LoginBtn.SetResourceReference(Control.BackgroundProperty, "ThemeControlBackground");
            LoginBtn.ToolTip = "点击登录";
        }
    }

    private async Task LoadProjectAsync(string path, IProgress<string>? progress = null)
    {
        // TODO(运行内切换方案): 支持运行时加载指定新方案文件后重启 Runtime（未实现）。
        // 当前"更新方案"方式为：把 Studio 输出的新 .hproj 覆盖到 Runtime 指定位置后重启加载，
        // 数据（modbuspro.dat/delta、runtime.db）按方案名隔离保留在 Data\RuntimeData\<方案名>\。
        // 异常向上传播到 RunStartupAsync 统一处理
        _projectSourcePath = path;
        // 数据工作目录 = 加载源所在目录（.hproj 同级，dat/delta 与其共存；目录模式即工程目录）
        _projectDirectory = Path.GetDirectoryName(path) ?? path;

        // 兜底：上次退出时若后台打包未完成（如用户关机），可能残留 .tmp 文件。
        // 检测到残留 .tmp 且大小超过 hproj 50% → 用它原子替换破损的 hproj（更接近完整版）。
        await RecoverFromPendingRepackageAsync(path);

        progress?.Report("正在加载工程…");
        await Task.Yield();
        _project = await _projectService.LoadAsync(path);
        if (_project?.Screens.Count > 0)
        {
            // 查找起始画面：优先 StartScreenId，否则取第一个画面
            var startScreen = (string.IsNullOrEmpty(_project.StartScreenId)
                    ? null
                    : _project.FindScreen(_project.StartScreenId))
                ?? _project.Screens.OrderBy(s => s.ScreenNumber).FirstOrDefault()
                ?? _project.Screens[0];

            _currentMainScreen = startScreen;
            ResolveLayers(startScreen);
            await SetupProjectEngine(progress);

            // 根据工程分辨率调整窗口尺寸（加上标题栏+状态栏的高度补偿）
            var res = _project.BaseResolution;
            if (res.Width > 0 && res.Height > 0)
            {
                Width = Math.Max(res.Width, 400);
                Height = res.Height + ChromeHeight;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            // 更新标题栏和状态栏的项目名称
            var projName = _project.Name ?? "Untitled";
            TitleText.Text = $"HMI Runtime - {projName}";
            ProjectNameText.Text = projName;
        }
    }

    private async Task SetupProjectEngine(IProgress<string>? progress = null)
    {
        if (_project == null) return;

        // 注册设备（使用 GetOrCreateAsync 自动管理 _configs/连接/重连）
        var devices = _project.Devices;
        for (var i = 0; i < devices.Count; i++)
        {
            var dev = devices[i];
            progress?.Report(devices.Count > 1
                ? $"正在连接设备 ({i + 1}/{devices.Count})：{dev.Name}"
                : $"正在连接设备：{dev.Name}");
            await Task.Yield();
            await _dm.GetOrCreateAsync(dev, _driverFactory.Create);
        }

        // SHModbusPro：每个 HMI 工程默认带一个内存区间，按配置启动 Server 并注册本地驱动。
        // 本地驱动与外部主站共享同一数据池，Tag 地址（X/Y/M/D）即内存区间地址。
        progress?.Report("正在启动通讯服务…");
        await Task.Yield();
        _modbus.Start(_project.Runtime.ModbusPro, GetModbusDataDir(), d => _dm.Register(d));

        // 构建 FullName(分组.变量名)→DeviceId 映射（按钮写入时需要查找目标设备）
        _tagDeviceMap = _project.AllTags.ToDictionary(t => t.FullName, t => t.DeviceId);

        // 构建 FullName→Address 与 FullName→DataType 映射（变量模式下写入需解析变量名到实际 PLC 地址/类型）
        _tagAddressMap = _project.AllTags
            .Where(t => !string.IsNullOrEmpty(t.Address))
            .ToDictionary(t => t.FullName, t => t.Address!);
        _tagDataTypeMap = _project.AllTags.ToDictionary(t => t.FullName, t => t.DataType);

        // 配置地址合并参数（对齐威纶通"PLC地址整段间隔"）
        _engine.MergeGap = _project.Runtime.AddressMergeGap;

        // 按需轮询：收集当前可见画面的 TagName/DirectAddress + 报警常驻引用的变量/直接地址，重建扫描组
        progress?.Report("正在重建扫描组…");
        await Task.Yield();

        // 换工程：变量名解析缓存与偏移解析状态（上次索引值）都属于旧工程，必须先清
        _cacheKeyByTypedName.Clear();
        ResetAddressOffsetState();

        // 偏移要在收集之前解析：CollectVisibleTagNames 收的是控件的生效地址
        SyncAddressOffsets(rebuildIfChanged: false);

        var visibleTags = CollectVisibleTagNames();
        CollectAlarmRefs(visibleTags, out var alarmNames);
        visibleTags.UnionWith(alarmNames);
        var directAddressMeta = CollectDirectAddressMeta();
        directAddressMeta.AddRange(CollectAlarmDirectAddressMeta());
        var resolvedTags = ResolveVisibleTags(visibleTags, directAddressMeta);
        _engine.RebuildScanGroups(resolvedTags);

        // 趋势缓冲：按**全部画面**的趋势控件变量配置并启动（不只是当前画面）——
        // 采样只覆盖当前扫描组内的变量（RebuildPolling 随画面切换更新），但缓冲追踪全集，
        // 这样切到别的画面时缓冲里已有近期历史，曲线一出现就是满的。
        //
        // 变量名必须**先经 ResolveVisibleTags 解析**再配置：TrendBuffer 的键是引擎推送的 TagId
        // （= 变量 FullName，如 "数值.Speed"），直接拿用户填的字面名当键会永远匹配不上。
        // 实测踩到过：tracked=true 但 sampleCount 恒为 0，曲线一直"等待采样"——
        // 因为控件里填的是裸名 "Speed"，而真实变量全名是"分组.变量名"。
        // 解析不到的变量会被丢弃，于是 tracked=false 正好成为"变量名不对"的明确信号。
        //
        // 必须判空再启动：追踪集为空时 TrendBuffer 会记录**所有**变量（见其 Configure 注释）。
        // 图表控件（历史趋势 / 饼图）的"用户填的变量名 → 缓存键"解析缓存已在上面（换工程时）清空，
        // 这里不能再清：偏移解析刚用它建好索引变量映射，清掉只会让下一帧重算。
        var trendTags = Screen.GetTrendTagNames(_project.Screens);
        var trendKeys = ResolveVisibleTags(trendTags)
            .Select(t => string.IsNullOrEmpty(t.FullName) ? t.Name : t.FullName)
            .ToHashSet(StringComparer.Ordinal);

        if (trendKeys.Count > 0)
        {
            _trendBuffer.Configure(trendKeys);
            _trendBuffer.Start();
            Logger.Info("[Trend] 趋势缓冲已启动，追踪 {Count} 个变量: {Tags}",
                trendKeys.Count, string.Join(", ", trendKeys));
        }
        else
        {
            Logger.Info("[Trend] 工程内没有绑定变量的趋势控件，趋势缓冲未启动");
        }

        // 采样保留期清理：启动时执行一次（采样每 5 秒一批落盘，长期不清理数据库会无上限膨胀）
        await CleanupSampleRetentionAsync();

        // 配置报警服务（报警数据为后台常驻评估，加载全部扁平定义）
        if (_project.AllAlarms.Any())
        {
            _alarmService.LoadDefinitions(_project.AllAlarms);
        }

        // 初始化多语言：内建词条打底 + 工程语言表按 key 覆盖。
        // 不能二选一：老工程的 .hproj 里存着它保存当时的语言表，新增控件文案会查不到而显示出键名
        //（实测：历史报警控件的表头显示 history_col_time）。合并后老工程自动拿到新词条，用户改过的翻译仍然优先。
        _localizer.Initialize(Hmi.Core.BuiltInLanguagePack.Merge(_project.Languages), _project.DefaultLanguage);

        // 词条就绪后才能决定界面语种并刷新下拉（构造期调用时列表还是空的）
        ApplyStartupLanguage();

        // 初始化用户认证（从工程加载用户列表）
        InitializeAuth(_project.Users, _project.Runtime.SessionTimeoutMinutes);

        // 安装 Kiosk 锁定
        InstallKioskIfNeeded();

        // 启动引擎和报警服务
        progress?.Report("正在启动引擎…");
        await Task.Yield();
        _engine.Start();
        _alarmService.Start();

        // ─── 初始化脚本引擎 ───
        progress?.Report("正在加载脚本…");
        await Task.Yield();
        await InitScriptEngineAsync();
    }

    /// <summary>脚本被隔离的操作员警示（去重挂接：工程可重载，避免重复订阅弹多次框）</summary>
    private Action<string, string>? _scriptQuarantineHandler;

    /// <summary>SHModbusPro 持久化目录（按方案隔离）；Demo 模式 null 不持久化</summary>
    private string? GetModbusDataDir()
        => string.IsNullOrEmpty(_projectSourcePath) ? null : RuntimePaths.GetDataDirectory(_projectSourcePath);

    private void OnModbusDegraded(string message)
        => MessageBox.Show(message, "HMI Runtime", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>统一 Auth 初始化：有用户列表则加载，否则创建默认 admin</summary>
    private void InitializeAuth(IReadOnlyList<User> users, int timeoutMinutes = 30)
    {
        if (users.Count > 0)
        {
            // 直接透传：<=0 = 不自动登出（此前 0 会被兜成 30，导致想禁用都禁不掉）
            _auth.Initialize(users, timeoutMinutes, _auditRepo);
        }
        else
        {
            var defaultAdmin = new User
            {
                Username = "admin",
                DisplayName = "管理员",
                PasswordHash = UserAuth.HashPassword("admin"),
                SecurityLevel = 10,
                Permissions = Permission.ViewScreen | Permission.WriteTag
                    | Permission.AckAlarm | Permission.ManageRecipe
                    | Permission.SystemConfig | Permission.ExitKiosk
            };
            _auth.Initialize(new[] { defaultAdmin }, 30);
        }
    }

    /// <summary>初始化脚本引擎：创建真实 ScriptContext → 更新 Host → 后台预编译脚本 → 编译完成后启动执行器。
    /// Roslyn 编译是 CPU 密集操作，全部移出 UI 线程——脚本多时启动不再卡界面。</summary>
    private async Task InitScriptEngineAsync()
    {
        if (_project == null) return;

        // 创建真实 Host 上下文（注入 TagCache、DeviceManager、导航委托、Tag 定义）
        var host = new ScriptContext(
            tagCache: _cache,
            deviceManager: _dm,
            navigateAction: async (screenId) => await Dispatcher.InvokeAsync(() => NavigateTo(screenId)),
            currentScreenGetter: () => _currentMainScreen?.Id,
            tagDeviceMap: _tagDeviceMap,
            tagDefs: _project.AllTags.ToList(),
            // 脚本写入成功后注入更新通道：与操作员写入走同一条路，
            // 否则报警评估与其他脚本的 OnTagChange 看不到脚本写入（脚本联动链是断的）
            publishAction: _engine.PublishValue,
            // 弹窗：脚本在后台队列执行，建窗口必须回 UI 线程（与 navigateAction 同款编组）
            popupOpenAction: screenId => Dispatcher.InvokeAsync(() => AutomationOpenPopupForScript(screenId)).Task,
            popupCloseAction: screenId => Dispatcher.InvokeAsync(() => AutomationClosePopupForScript(screenId)).Task);

        // 更新占位 Host 为真实上下文
        _scriptExecutor.SetHost(host);
        _scriptScheduler.SetHost(host);

        // 脚本被隔离（超时未完成，疑似死循环）时向操作员警示：这是运行期大事，只进日志会被淹没
        _scriptQuarantineHandler ??= (scriptId, reason) => Dispatcher.InvokeAsync(() =>
        {
            var name = _project?.Scripts.FirstOrDefault(s => s.Id == scriptId)?.Name ?? scriptId;
            MessageBox.Show(
                $"脚本「{name}」已被隔离：{reason}\n\n该脚本在重新编译或重新加载工程前不会被执行，请修正后重载工程。",
                "HMI Runtime", MessageBoxButton.OK, MessageBoxImage.Error);
        });
        _scriptEngine.ScriptQuarantined -= _scriptQuarantineHandler;
        _scriptEngine.ScriptQuarantined += _scriptQuarantineHandler;

        // 加载脚本（传递工程目录、引用路径和 Tags 定义）；预编译在后台进行
        if (_project.Scripts.Count > 0)
        {
            _scriptExecutor.LoadScripts(_project.Scripts, _projectDirectory, _project.ScriptReferences, _project.AllTags.ToList());
            await _scriptExecutor.WhenScriptsCompiledAsync(); // await 挂起即让出 UI 线程，界面保持响应

            _scriptExecutor.Start();
            _scriptScheduler.LoadAndStart(_project.Scripts);

            // 触发 OnProjectLoad 全局脚本
            _ = _scriptExecutor.ExecuteGlobalTriggerAsync(ScriptTriggerType.OnProjectLoad);
        }
    }

    private void BuildDemoScreen()
    {
        _currentMainScreen.BackgroundColor = new ColorArgb(255, 26, 26, 46);
        _currentBottomScreen = null;
        _currentMiddleScreen = null;
        _currentTopScreen = null;

        TitleText.Text = "HMI Runtime - Demo";
        ProjectNameText.Text = "Demo";

        // Title
        _currentMainScreen.Widgets.Add(new TextLabelWidget
        {
            X = 50, Y = 20, Width = 400, Height = 40,
            Text = "HMI Runtime Demo", FontColor = ColorArgb.White, FontSize = 24
        });

        // Temperature display
        _currentMainScreen.Widgets.Add(new NumericWidget
        {
            X = 80, Y = 100, Width = 200, Height = 60,
            TagName = "Temperature", Decimals = 1, Unit = " C", FontColor = new ColorArgb(255, 255, 102, 0)
        });
        _currentMainScreen.Widgets.Add(new TextLabelWidget
        {
            X = 80, Y = 80, Width = 100, Height = 20,
            Text = "Temperature", FontColor = new ColorArgb(255, 170, 170, 170), FontSize = 12
        });

        // Motor bargraph
        _currentMainScreen.Widgets.Add(new BarGraphWidget
        {
            X = 80, Y = 200, Width = 300, Height = 40,
            TagName = "Motor_Speed", Min = 0, Max = 2000, FillColor = new ColorArgb(255, 33, 150, 243)
        });
        _currentMainScreen.Widgets.Add(new TextLabelWidget
        {
            X = 80, Y = 180, Width = 100, Height = 20,
            Text = "Motor Speed", FontColor = new ColorArgb(255, 170, 170, 170), FontSize = 12
        });

        // Buttons
        _currentMainScreen.Widgets.Add(new ButtonWidget
        {
            X = 500, Y = 100, Width = 120, Height = 50,
            Text = "START MOTOR", BackColor = new ColorArgb(255, 76, 175, 80), TagName = "Motor_Run",
            WriteMode = ButtonWriteMode.SetTrue
        });
        _currentMainScreen.Widgets.Add(new ButtonWidget
        {
            X = 640, Y = 100, Width = 120, Height = 50,
            Text = "STOP MOTOR", BackColor = new ColorArgb(255, 244, 67, 54), TagName = "Motor_Run",
            WriteMode = ButtonWriteMode.SetFalse
        });

        // Lamp
        _currentMainScreen.Widgets.Add(new LampWidget
        {
            X = 900, Y = 100, Width = 40, Height = 40,
            TagName = "Motor_Run", OnColor = ColorArgb.Green, OffColor = new ColorArgb(255, 68, 68, 68), Blink = true
        });
        _currentMainScreen.Widgets.Add(new TextLabelWidget
        {
            X = 950, Y = 100, Width = 100, Height = 40,
            Text = "Motor Status", FontColor = new ColorArgb(255, 170, 170, 170), FontSize = 12
        });

        // Flow
        _currentMainScreen.Widgets.Add(new NumericWidget
        {
            X = 500, Y = 200, Width = 200, Height = 60,
            TagName = "Flow_Rate", Decimals = 1, Unit = " L/min", FontColor = new ColorArgb(255, 0, 188, 212)
        });

        // Screen jump button (demo)
        _currentMainScreen.Widgets.Add(new ScreenJumpWidget
        {
            X = 800, Y = 650, Width = 180, Height = 40, TargetScreenId = "Screen2"
        });

        // Clock
        _currentMainScreen.Widgets.Add(new ClockWidget
        {
            X = 1100, Y = 20, Width = 200, Height = 40
        });

        // Alarm bar
        _currentMainScreen.Widgets.Add(new AlarmBarWidget { X = 80, Y = 650, Width = 600, Height = 30 });
    }

    private void StartEngine()
    {
        // 初始化认证（Demo 模式使用默认管理员）
        InitializeAuth(Array.Empty<User>());

        // Setup SimDriver
        var sim = (SimDriver)_driverFactory.CreateSimulator("Sim1");
        sim.ConnectAsync().Wait();
        sim.Register("Temperature", 25.0, new RandomWalkBehavior(0, 80, 1.5));
        sim.Register("Motor_Run", 0, new FixedBehavior(0));
        sim.Register("Motor_Speed", 0.0);
        sim.Register("Flow_Rate", 0.0);
        sim.AddLink(new SimLink
        {
            SourceTag = "Motor_Run",
            Targets = new Dictionary<string, object> { ["Motor_Speed"] = 1500.0, ["Flow_Rate"] = 80.0 }
        });

        _dm.Register(sim);

        _engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1", PeriodMs = 100,
                RefList =
                {
                    new TagRef("Temperature", "Temp", DataType.Double),
                    new TagRef("Motor_Run", "M_Run", DataType.Int16),
                    new TagRef("Motor_Speed", "M_Speed", DataType.Double),
                    new TagRef("Flow_Rate", "Flow", DataType.Double)
                }
            }
        });
        _engine.Start();

        // 启动报警服务
        _alarmService.Start();
    }





















    // ─── 新增工控控件值刷新辅助方法 ───










    private sealed class ThermoRefs
    {
        public Border? Column;
        public Ellipse? BulbLiquid;
        public TextBlock? Text;
        public Color? LastMercury;   // 缓存上一次液柱色，避免每次刷新都 new Brush（P2-7）
    }


    private sealed class GaugeRefs
    {
        public Polygon? Needle;
        public Ellipse? CenterCap;
        public TextBlock? Value;
        public Color? LastAlarm;   // 缓存上一次报警色，避免每次刷新都 new Brush（P2-7）
    }


    // ─── 动画驱动 ───





    // FindTaggedChild 已统一移至 ScreenRenderer（public static，视觉树遍历，穿透 Viewbox 等
    // 任意单子元素容器）。旧私有实现只递归 Panel.Children 与 Border.Child，导致 RenderLed 的
    // Border→Viewbox→StackPanel(Tag=LedPanel) 结构查找失败、LED 运行时永不刷新（2026-09-02）。










    // ─── 按需轮询辅助 ───








    // ─── 触摸事件 ───





    // ─── 画布软键盘（ScreenKeyboardWidget）按键处理 ───


    // ─── 软键盘事件 ───






    // ─── 数字小键盘（威纶通 EBPro 风格：浮动跟随 + 全选覆盖/插入编辑 + 外接键鼠直通）───


    // ─── 按键处理：统一驱动 NumericKeypadEditor ───















    // ─── 浮动定位与拖动 ───

    /// <summary>窗口尺寸变化：委托小键盘宿主重新跟随/夹取。</summary>
    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_keypad is null) return; // 构造期间 XAML 解析可能先触发一次
        _keypad.OnHostSizeChanged();
    }







    // ─── 外接键盘 / 鼠标：就地编辑 ───









    // ─── 物理键盘接管 ───





    // ─── 窗口事件 ───








    /// <summary>
    /// 启动时检测上次未完成的回写包（path.tmp）是否更接近完整版。
    /// 上次退出时若后台打包未完成（用户关机/杀进程），hproj 可能比 tmp 老旧。
    /// 约定：tmp 大小 >= hproj 大小 + 1KB 时，认为 tmp 更新，原子替换。
    /// </summary>
    private async Task RecoverFromPendingRepackageAsync(string path)
    {
        try
        {
            var tmp = path + ".tmp";
            if (!System.IO.File.Exists(tmp)) return;

            var tmpInfo = new System.IO.FileInfo(tmp);
            var hprojInfo = new System.IO.FileInfo(path);

            if (tmpInfo.Length >= hprojInfo.Length + 1024)
            {
                // 等待文件句柄释放（后台打包已结束但 OS 缓存可能还在写）
                await Task.Delay(200);
                System.IO.File.Move(tmp, path, overwrite: true);
                System.Diagnostics.Debug.WriteLine(
                    $"[SingleFile] 启动恢复：从上次未完成回写恢复 hproj ({tmpInfo.Length} 字节)");
            }
            else
            {
                // tmp 不完整，删除避免污染
                try { System.IO.File.Delete(tmp); } catch { }
            }

            // 清理上次失败日志（已无关）
            var failLog = path + ".writefail.log";
            if (System.IO.File.Exists(failLog))
            {
                try { System.IO.File.Move(failLog, failLog + ".prev"); } catch { }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SingleFile] 启动恢复失败: {ex.Message}");
        }
    }








}
