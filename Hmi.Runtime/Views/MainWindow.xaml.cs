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
using Hmi.Scripting;
using Hmi.Storage;
using HslCommunication.ShModbusPro;

namespace Hmi.Runtime.Views;

public partial class MainWindow : Window
{
    private static readonly NLog.ILogger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly IProjectService _projectService;
    private readonly DeviceManager _dm;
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

    // ─── 三层画面引用 ───
    private Screen _currentMainScreen;
    private Screen? _currentBottomScreen;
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

    // 波形缓冲：bindingKey → 采样点队列（供 WaveWidget 滚动刷新）
    private readonly Dictionary<string, Queue<double>> _waveBuffers = new();

    // 软键盘状态
    private TextBox? _activeInput;
    private string _keyboardBuffer = "";
    private bool _keyboardShift; // ScreenKeyboard 大小写状态（true=小写）

    // ─── 数字小键盘状态（威纶通 EBPro 风格：浮动跟随 + 全选覆盖/插入编辑）───
    private NumericWidget? _numericWidget;
    private FrameworkElement? _numericOwner;   // 触发控件（浮动定位与就地编辑的宿主）
    private readonly NumericKeypadEditor _numEditor = new();
    private bool _syncingNumericInput;         // 程序同步预览框时抑制 SelectionChanged 回写
    private bool _keypadUserMoved;             // 用户拖过键盘后本次不再自动重定位
    private bool _keypadDragging;
    private Point _keypadDragStart;
    private double _keypadOriginX;
    private double _keypadOriginY;

    // ─── 就地编辑状态（外接键鼠在控件上直接输入）───
    private NumericWidget? _editingWidget;
    private FrameworkElement? _editingOwner;
    private Border? _inlineHost;
    private TextBox? _inlineEditor;
    private bool _inlineCommitting;            // 提交/取消过程中抑制 LostFocus 递归

    // Slider 防抖
    private DispatcherTimer? _sliderDebounceTimer;
    private string? _pendingSliderBindingKey;
    private double _pendingSliderValue;
    private DataBoundWidget? _pendingSliderWidget;

    // Tag名 → DeviceId 映射（用于按钮写入时查找目标设备）
    private Dictionary<string, string> _tagDeviceMap = new();

    // Tag名 → PLC 地址 映射（变量模式下写入需把变量名解析为实际地址，如 D100）
    private Dictionary<string, string> _tagAddressMap = new();

    // Tag名 → DataType 映射（变量模式下写入需用变量表声明的数据类型，避免字节错位）
    private Dictionary<string, DataType> _tagDataTypeMap = new();

    // 绑定 Key 未命中缓存的一次性告警去重（控件类型+Key），防止 200ms 刷新热路径刷屏
    private readonly HashSet<(Type WidgetType, string Key)> _bindingMissWarned = new();

    // SHModbusPro 内存区间（默认启用；生命周期由本窗口管理）
    private ShModbusProDataPool? _modbusPool;
    private ShModbusProServer? _modbusServer;

    // SHModbusPro 增量持久化（防抖 + 周期兜底 + 退出全量）
    private readonly object _modbusSaveLock = new();
    private CancellationTokenSource? _modbusFlushCts;
    private System.Threading.Timer? _modbusSaveTimer;

    /// <summary>标题栏+状态栏高度补偿（px）</summary>
    private const double ChromeHeight = 60; // 32 title + 28 status

    public MainWindow(
        IProjectService projectService,
        DeviceManager deviceManager,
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

        _projectService = projectService;
        _dm = deviceManager;
        _cache = tagCache;
        _engine = pollEngine;
        _alarmService = alarmService;
        _trendBuffer = trendBuffer;
        _renderer = renderer;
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

        // 根据 App 启动结果决定加载工程或 Demo
        Loaded += async (s, e) =>
        {
            try
            {
                if (!string.IsNullOrEmpty(App.StartupProjectPath))
                {
                    await LoadProjectAsync(App.StartupProjectPath);
                }
                else if (App.StartupDemoMode)
                {
                    BuildDemoScreen();
                    StartEngine();
                }
                else
                {
                    // 无启动参数且未选择 Demo → 默认 Demo
                    BuildDemoScreen();
                    StartEngine();
                }
                _perf.SetTotalTags(_engine.TagCount);
                SetupUITimer();
                RefreshScreen();
            }
            catch (Exception ex)
            {
                // 加载失败 → 完整回退到 Demo 模式
                System.Diagnostics.Debug.WriteLine($"Runtime startup failed: {ex}");
                MessageBox.Show(
                    $"加载工程失败: {ex.Message}\n将启动 Demo 模式。",
                    "HMI Runtime",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                BuildDemoScreen();
                StartEngine();
                _perf.SetTotalTags(_engine.TagCount);
                SetupUITimer();
                RefreshScreen();
            }
        };
    }

    // ─── 标题栏拖动 ───

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void SetupLanguage()
    {
        // 将 LanguageSelector 添加到状态栏
        var selector = new LanguageSelector(_localizer);
        LangSelectorHost.Content = selector;

        // 语言切换时重新刷新画面
        _localizer.LanguageChanged += () =>
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _needsFullRender = true;
                RefreshScreen();
            }));
        };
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

    private async Task LoadProjectAsync(string path)
    {
        // TODO(运行内切换方案): 支持运行时加载指定新方案文件后重启 Runtime（未实现）。
        // 当前"更新方案"方式为：把 Studio 输出的新 .hproj 覆盖到 Runtime 指定位置后重启加载，
        // 数据（modbuspro.dat/delta、runtime.db）按方案名隔离保留在 Data\RuntimeData\<方案名>\。
        // 异常向上传播到 Loaded handler 统一处理
        _projectSourcePath = path;
        // 数据工作目录 = 加载源所在目录（.hproj 同级，dat/delta 与其共存；目录模式即工程目录）
        _projectDirectory = Path.GetDirectoryName(path) ?? path;

        // 兜底：上次退出时若后台打包未完成（如用户关机），可能残留 .tmp 文件。
        // 检测到残留 .tmp 且大小超过 hproj 50% → 用它原子替换破损的 hproj（更接近完整版）。
        await RecoverFromPendingRepackageAsync(path);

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
            await SetupProjectEngine();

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

    private async Task SetupProjectEngine()
    {
        if (_project == null) return;

        // 注册设备（使用 GetOrCreateAsync 自动管理 _configs/连接/重连）
        foreach (var dev in _project.Devices)
        {
            await _dm.GetOrCreateAsync(dev, cfg => new HslDeviceDriver(cfg));
        }

        // SHModbusPro：每个 HMI 工程默认带一个内存区间，按配置启动 Server 并注册本地驱动。
        // 本地驱动与外部主站共享同一数据池，Tag 地址（X/Y/M/D）即内存区间地址。
        StartShModbusPro();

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
        var visibleTags = CollectVisibleTagNames();
        CollectAlarmRefs(visibleTags, out var alarmNames);
        visibleTags.UnionWith(alarmNames);
        var directAddressMeta = CollectDirectAddressMeta();
        directAddressMeta.AddRange(CollectAlarmDirectAddressMeta());
        var resolvedTags = ResolveVisibleTags(visibleTags, directAddressMeta);
        _engine.RebuildScanGroups(resolvedTags);

        // 配置报警服务（报警数据为后台常驻评估，加载全部扁平定义）
        if (_project.AllAlarms.Any())
        {
            _alarmService.LoadDefinitions(_project.AllAlarms);
        }

        // 初始化多语言（从工程加载语言包）
        if (_project.Languages != null && _project.Languages.Count > 0)
        {
            _localizer.Initialize(_project.Languages);
        }
        else
        {
            // 加载默认内建语言包（中英双语）
            var rm = new ResourceManager();
            rm.Load("zh", "{\"title\":\"HMI 运行系统\",\"alarm_title\":\"报警\",\"no_alarm\":\"无报警\",\"alarm_time\":\"时间\",\"alarm_message\":\"报警消息\",\"alarm_priority\":\"优先级\",\"alarm_demo_1\":\"温度过高警告\",\"alarm_demo_2\":\"压力偏低\",\"alarm_demo_3\":\"通讯正常\",\"login\":\"登录\",\"recipe\":\"配方\",\"sound_player\":\"声音\",\"video_player\":\"视频\",\"web_browser\":\"网页\",\"pie_chart\":\"饼图\"}");
            rm.Load("en", "{\"title\":\"HMI Runtime\",\"alarm_title\":\"Alarm\",\"no_alarm\":\"No Alarm\",\"alarm_time\":\"Time\",\"alarm_message\":\"Message\",\"alarm_priority\":\"Priority\",\"alarm_demo_1\":\"High Temperature\",\"alarm_demo_2\":\"Low Pressure\",\"alarm_demo_3\":\"Comm OK\",\"login\":\"Login\",\"recipe\":\"Recipe\",\"sound_player\":\"Sound\",\"video_player\":\"Video\",\"web_browser\":\"Web\",\"pie_chart\":\"Pie\"}");
            var langs = new Dictionary<string, string>
            {
                ["zh"] = "{\"title\":\"HMI 运行系统\",\"alarm_title\":\"报警\",\"no_alarm\":\"无报警\",\"alarm_time\":\"时间\",\"alarm_message\":\"报警消息\",\"alarm_priority\":\"优先级\",\"alarm_demo_1\":\"温度过高警告\",\"alarm_demo_2\":\"压力偏低\",\"alarm_demo_3\":\"通讯正常\",\"login\":\"登录\",\"recipe\":\"配方\",\"sound_player\":\"声音\",\"video_player\":\"视频\",\"web_browser\":\"网页\",\"pie_chart\":\"饼图\"}",
                ["en"] = "{\"title\":\"HMI Runtime\",\"alarm_title\":\"Alarm\",\"no_alarm\":\"No Alarm\",\"alarm_time\":\"Time\",\"alarm_message\":\"Message\",\"alarm_priority\":\"Priority\",\"alarm_demo_1\":\"High Temperature\",\"alarm_demo_2\":\"Low Pressure\",\"alarm_demo_3\":\"Comm OK\",\"login\":\"Login\",\"recipe\":\"Recipe\",\"sound_player\":\"Sound\",\"video_player\":\"Video\",\"web_browser\":\"Web\",\"pie_chart\":\"Pie\"}"
            };
            _localizer.Initialize(langs);
        }

        // 初始化用户认证（从工程加载用户列表）
        InitializeAuth(_project.Users, _project.Runtime.SessionTimeoutMinutes);

        // 安装 Kiosk 锁定
        InstallKioskIfNeeded();

        // 启动引擎和报警服务
        _engine.Start();
        _alarmService.Start();

        // ─── 初始化脚本引擎 ───
        InitScriptEngine();
    }

    /// <summary>
    /// 启动 SHModbusPro：内存区间 + 本地驱动始终启用（Runtime 本机 Tag 读写，无需端口）。
    /// 仅当配置 Enabled=true 时额外启动 Server 开放端口供外部主站访问。
    /// 本地驱动与外部主站共享同一数据池，Tag 地址（X/Y/M/D）即内存区间地址。
    /// </summary>
    private void StartShModbusPro()
    {
        if (_modbusPool != null) return; // 已启动

        var cfg = _project?.Runtime.ModbusPro ?? new ModbusProSettings();

        try
        {
            _modbusPool = new ShModbusProDataPool();
            Logger.Info("[SHModbusPro] 数据池已创建, Enabled={Enabled}, Port={Port}, Station={Station}",
                cfg.Enabled, cfg.Port, cfg.Station);

            // 从持久化文件恢复上次保存的内存区间（基线 dat + 增量 delta，掉电保持）
            TryLoadShModbusPro();

            // 注册本地驱动：本机 Tag 读写内存区间（始终启用，不依赖端口）
            // 驱动 ID 复用 Core 常量 LocalMemory.DeviceId，与 Studio 设备选择保持一致
            var driver = new ModbusProDriver(_modbusPool, driverId: LocalMemory.DeviceId);
            _dm.Register(driver);

            // 写操作产生脏块 → 防抖落盘（数据变化即写）
            _modbusPool.DirtyChanged = ScheduleShModbusFlush;

            // 周期兜底：每 30s 若有未 flush 脏块则补一次（防防抖被持续写入饿死/漏写）
            _modbusSaveTimer = new System.Threading.Timer(
                _ => { try { FlushShModbusDelta(); } catch { } },
                null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
            // 数据池/驱动注册失败：这是本地内存核心，失败无法降级，彻底清理并记录
            Logger.Error(ex, "[SHModbusPro] 数据池初始化失败，本地内存驱动不可用");
            StopShModbusPro();
            return;
        }

        // 开放端口给外部主站（由 Enabled 控制，默认开放）。
        // ⚠ 外部 ModbusTCP 设备（如 Dev1/Dev2 连 127.0.0.1:502）与本机 Server 端口冲突时，
        //   ServerStart 抛 SocketException(10048) 端口占用。此时只降级为"仅本地内存、不开外部端口"，
        //   绝不能 StopShModbusPro()——那会连本地驱动正在使用的数据池一起释放，导致本机 Tag 读写全失效。
        if (cfg.Enabled)
        {
            try
            {
                _modbusServer = new ShModbusProServer(_modbusPool, cfg.Station);
                _modbusServer.ServerStart(cfg.Port, modeTcp: true);
                Logger.Info("[SHModbusPro] 外部访问端口已开启, Port={Port}, Station={Station}", cfg.Port, cfg.Station);
            }
            catch (Exception ex)
            {
                // 仅关闭 Server，保留数据池与本地驱动（本机读写不受影响）
                try { _modbusServer?.ServerClose(); } catch { }
                _modbusServer = null;
                Logger.Warn(ex, "[SHModbusPro] 外部端口 {Port} 启动失败，已降级为仅本地内存模式（本机 Tag 读写不受影响）", cfg.Port);

                // 弹窗提示用户：端口被占用，已降级为仅本地内存模式，本机 Tag 读写不受影响
                string hint = ex is SocketException
                    ? $"[SHModbusPro] 外部端口 {cfg.Port} 已被占用，无法开放给外部主站。\n已降级为仅本地内存模式，本机 Tag 读写不受影响。\n\n请释放端口 {cfg.Port} 或修改 SHModbusPro 端口配置后重启。"
                    : $"[SHModbusPro] 外部端口 {cfg.Port} 启动失败：{ex.Message}\n已降级为仅本地内存模式，本机 Tag 读写不受影响。";
                MessageBox.Show(hint, "HMI Runtime", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        else
        {
            Logger.Info("[SHModbusPro] 仅本地内存模式，未开放外部端口");
        }
    }

    /// <summary>关闭 SHModbusPro Server，保存内存区间到文件并释放数据池</summary>
    private void StopShModbusPro()
    {
        _modbusSaveTimer?.Dispose();
        _modbusSaveTimer = null;
        _modbusFlushCts?.Cancel();
        _modbusFlushCts = null;

        try
        {
            _modbusServer?.ServerClose();
        }
        catch { /* 忽略关闭异常 */ }

        // 掉电保持：退出前全量落盘（写基线 + 清空 delta）
        TrySaveShModbusPro();

        _modbusServer = null;
        _modbusPool?.Dispose();
        _modbusPool = null;
    }

    /// <summary>SHModbusPro 基线文件路径（Runtime 数据目录下，按方案隔离，全量）</summary>
    private string? GetModbusProPersistPath()
    {
        if (string.IsNullOrEmpty(_projectSourcePath)) return null;
        return System.IO.Path.Combine(RuntimePaths.GetDataDirectory(_projectSourcePath), "modbuspro.dat");
    }

    /// <summary>SHModbusPro 增量日志路径（Runtime 数据目录下，按方案隔离，追加式）</summary>
    private string? GetModbusProDeltaPath()
    {
        if (string.IsNullOrEmpty(_projectSourcePath)) return null;
        return System.IO.Path.Combine(RuntimePaths.GetDataDirectory(_projectSourcePath), "modbuspro.delta");
    }

    /// <summary>从持久化文件加载内存区间：先载入基线 dat，再叠加 delta 增量日志</summary>
    private void TryLoadShModbusPro()
    {
        if (_modbusPool == null) return;
        var basePath = GetModbusProPersistPath();
        var deltaPath = GetModbusProDeltaPath();
        try
        {
            if (basePath != null && System.IO.File.Exists(basePath))
            {
                byte[] data = System.IO.File.ReadAllBytes(basePath);
                if (_modbusPool.Deserialize(data))
                    System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已恢复基线 ({data.Length} 字节)");
                else
                    System.Diagnostics.Debug.WriteLine("[SHModbusPro] 基线文件无效，忽略基线");
            }

            if (deltaPath != null && System.IO.File.Exists(deltaPath))
            {
                foreach (var seg in SplitDeltaSegments(System.IO.File.ReadAllBytes(deltaPath)))
                {
                    if (!_modbusPool.DeserializeIncremental(seg))
                    {
                        System.Diagnostics.Debug.WriteLine("[SHModbusPro] delta 段无效，忽略后续增量");
                        break;
                    }
                }
                System.Diagnostics.Debug.WriteLine("[SHModbusPro] 已叠加增量日志");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 恢复失败: {ex.Message}");
        }
    }

    /// <summary>把内存区间全量保存到基线文件，并清空 delta 日志</summary>
    private void TrySaveShModbusPro()
    {
        if (_modbusPool == null) return;
        var basePath = GetModbusProPersistPath();
        if (basePath == null) return;
        try
        {
            byte[] data = _modbusPool.Serialize();
            System.IO.File.WriteAllBytes(basePath, data);
            var deltaPath = GetModbusProDeltaPath();
            if (deltaPath != null && System.IO.File.Exists(deltaPath))
                System.IO.File.Delete(deltaPath);
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已保存基线 ({data.Length} 字节)");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 保存失败: {ex.Message}");
        }
    }

    // ───────────── 增量落盘：防抖 + 周期兜底 + 基线重建 ─────────────

    /// <summary>写操作产生脏块后调用：防抖 ~500ms 后追加写 delta</summary>
    private void ScheduleShModbusFlush()
    {
        _modbusFlushCts?.Cancel();
        _modbusFlushCts = new CancellationTokenSource();
        var token = _modbusFlushCts.Token;
        _ = Task.Delay(500, token).ContinueWith(t =>
        {
            if (!t.IsCanceled) { try { FlushShModbusDelta(); } catch { } }
        }, token);
    }

    /// <summary>把当前脏块追加写入 delta；delta 过大则重建基线。返回是否发生了写盘。</summary>
    private bool FlushShModbusDelta()
    {
        if (_modbusPool == null) return false;
        var deltaPath = GetModbusProDeltaPath();
        var basePath = GetModbusProPersistPath();
        if (deltaPath == null || basePath == null) return false;

        lock (_modbusSaveLock)
        {
            byte[]? delta = _modbusPool.SerializeIncremental();
            if (delta == null || delta.Length == 0) return false; // 无脏块

            try
            {
                // 追加写入 delta 日志
                using (var fs = new System.IO.FileStream(deltaPath, FileMode.Append, FileAccess.Write))
                    fs.Write(delta, 0, delta.Length);

                // 若 delta 过大（超过基线一半），重建基线并清空 delta，防止日志无限膨胀
                long baseLen = System.IO.File.Exists(basePath) ? new System.IO.FileInfo(basePath).Length : 0;
                if (System.IO.File.Exists(deltaPath) && new System.IO.FileInfo(deltaPath).Length > baseLen / 2)
                    RebuildShModbusBaseline(basePath, deltaPath);

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 增量保存失败: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>重建基线（全量写 dat）并清空 delta</summary>
    private void RebuildShModbusBaseline(string basePath, string deltaPath)
    {
        if (_modbusPool == null) return;
        try
        {
            byte[] full = _modbusPool.Serialize();
            System.IO.File.WriteAllBytes(basePath, full);
            if (System.IO.File.Exists(deltaPath))
                System.IO.File.Delete(deltaPath);
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已重建基线 ({full.Length} 字节)，清空 delta");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 重建基线失败: {ex.Message}");
        }
    }

    /// <summary>把 delta 追加日志按段切分（每段以 DeltaMagic 开头，顺序扫描）</summary>
    private static IEnumerable<byte[]> SplitDeltaSegments(byte[] raw)
    {
        const int magic = 0x44534D50; // 与数据池 DeltaMagic 一致
        var list = new List<byte[]>();
        int i = 0;
        while (i + 12 <= raw.Length)
        {
            if (ReadI32(raw, i) != magic) break;
            int spanCount = ReadI32(raw, i + 8);
            int pos = i + 12;
            bool ok = true;
            for (int s = 0; s < spanCount; s++)
            {
                if (pos + 9 > raw.Length) { ok = false; break; }
                int len = ReadI32(raw, pos + 5);
                pos += 9 + len;
                if (pos > raw.Length) { ok = false; break; }
            }
            if (!ok) break;
            byte[] seg = new byte[pos - i];
            Buffer.BlockCopy(raw, i, seg, 0, seg.Length);
            list.Add(seg);
            i = pos;
        }
        return list;
    }

    private static int ReadI32(byte[] b, int idx)
        => (b[idx] << 24) | (b[idx + 1] << 16) | (b[idx + 2] << 8) | b[idx + 3];

    /// <summary>统一 Auth 初始化：有用户列表则加载，否则创建默认 admin</summary>
    private void InitializeAuth(IReadOnlyList<User> users, int timeoutMinutes = 30)
    {
        if (users.Count > 0)
        {
            var timeout = timeoutMinutes > 0 ? timeoutMinutes : 30;
            _auth.Initialize(users, timeout, _auditRepo);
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

    /// <summary>初始化脚本引擎：创建真实 ScriptContext → 更新 Host → 加载脚本 → 启动执行器</summary>
    private void InitScriptEngine()
    {
        if (_project == null) return;

        // 创建真实 Host 上下文（注入 TagCache、DeviceManager、导航委托、Tag 定义）
        var host = new ScriptContext(
            tagCache: _cache,
            deviceManager: _dm,
            navigateAction: async (screenId) => await Dispatcher.InvokeAsync(() => NavigateTo(screenId)),
            currentScreenGetter: () => _currentMainScreen?.Id,
            tagDeviceMap: _tagDeviceMap,
            tagDefs: _project.AllTags.ToList());

        // 更新占位 Host 为真实上下文
        _scriptExecutor.SetHost(host);
        _scriptScheduler.SetHost(host);

        // 加载脚本（传递工程目录、引用路径和 Tags 定义）
        if (_project.Scripts.Count > 0)
        {
            _scriptExecutor.LoadScripts(_project.Scripts, _projectDirectory, _project.ScriptReferences, _project.AllTags.ToList());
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
        var sim = new SimDriver("Sim1");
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

    private void SetupAlarmEvents()
    {
        _alarmService.OnAlarmChanged += e =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                _alarmActive = e.Type == AlarmEventType.Raised;
                RefreshAlarmWidgets();
            }));
        };
    }

    /// <summary>订阅事件流缓冲，新事件到达时刷新 EventDisplay 控件</summary>
    private void SetupEventDisplay()
    {
        _eventBuffer.EntryAdded += _ =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(RefreshEventDisplays));
        };
    }

    /// <summary>刷新当前画面上的 AlarmBar 和 AlarmDisplay 控件</summary>
    private void RefreshAlarmWidgets()
    {
        if (_currentMainScreen == null) return;
        var activeAlarms = _alarmService.GetActiveAlarms();
        var blink = _alarmService.IsBlinkActive;

        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            switch (w)
            {
                case AlarmBarWidget abw:
                    UpdateAlarmBar(actual, activeAlarms, blink, abw);
                    break;
                case AlarmDisplayWidget adw:
                    UpdateAlarmDisplay(actual, activeAlarms, adw);
                    break;
                case EventDisplayWidget edw:
                    UpdateEventDisplay(actual, edw);
                    break;
            }
        }
    }

    /// <summary>仅刷新 EventDisplayWidget（事件流更新时调用）</summary>
    private void RefreshEventDisplays()
    {
        if (_currentMainScreen == null) return;
        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            if (w is EventDisplayWidget edw)
                UpdateEventDisplay(actual, edw);
        }
    }

    /// <summary>ColorArgb → WPF Color</summary>
    private static Color ToMediaColor(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>更新 AlarmBarWidget 显示</summary>
    private void UpdateAlarmBar(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, bool blink, AlarmBarWidget w)
    {
        if (fe is not Border { Child: TextBlock tb } || tb.Tag?.ToString() != "AlarmBarText") return;

        if (activeAlarms.Count == 0)
        {
            tb.Text = _localizer.GetString("no_alarm", "无报警");
            tb.Foreground = Brushes.LimeGreen;
        }
        else
        {
            // 取最高优先级报警
            var topAlarm = activeAlarms.OrderByDescending(a => a.Priority).First();
            tb.Text = $"[{topAlarm.Timestamp:HH:mm:ss}] {topAlarm.Message}";
            if (activeAlarms.Count > 1)
                tb.Text += $"  (+{activeAlarms.Count - 1})";

            // 根据报警项自定义颜色着色，否则按优先级
            var defColor = _project.AllAlarms.FirstOrDefault(d => d.Id == topAlarm.AlarmId)?.DisplayColor;
            var color = defColor.HasValue ? ToMediaColor(defColor.Value)
                : topAlarm.Priority >= 8 ? Colors.Red
                : topAlarm.Priority >= 5 ? Colors.Orange
                : Colors.Yellow;

            // 闪烁效果
            if (w.Blink && topAlarm.Type == AlarmEventType.Raised)
                color = blink ? color : Colors.DimGray;

            tb.Foreground = new SolidColorBrush(color);
        }
    }

    /// <summary>更新 AlarmDisplayWidget 显示</summary>
    private void UpdateAlarmDisplay(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, AlarmDisplayWidget w)
    {
        var grid = fe as Grid ?? (fe as Border)?.Child as Grid;
        if (grid == null) return;

        // 查找 ListBox
        System.Windows.Controls.ListBox? listBox = null;
        foreach (var child in grid.Children)
        {
            if (child is System.Windows.Controls.ListBox lb && lb.Tag?.ToString() == "AlarmList")
            {
                listBox = lb;
                break;
            }
        }
        if (listBox == null) return;

        // 过滤
        var filtered = activeAlarms.AsEnumerable();
        if (!w.ShowAcked)
            filtered = filtered.Where(a => a.Type != AlarmEventType.Acknowledged);
        if (w.MinPriority.HasValue)
            filtered = filtered.Where(a => a.Priority >= w.MinPriority.Value);

        var alarms = filtered.OrderByDescending(a => a.Priority).ToList();

        // 更新列表：与设计模式共用 BuildAlarmRow，保证列式结构一致
        listBox.Items.Clear();
        foreach (var alarm in alarms)
        {
            var isAcked = alarm.Type == AlarmEventType.Acknowledged;
            var displayColor = _project.AllAlarms.FirstOrDefault(d => d.Id == alarm.AlarmId)?.DisplayColor;
            var row = ScreenRenderer.BuildAlarmRow(
                alarm.Timestamp.ToString("HH:mm:ss"),
                alarm.Message,
                alarm.Priority,
                w.FontSize,
                isAcked,
                ackAction: isAcked ? null : () => _alarmService.Ack(alarm.AlarmId, _auth.CurrentUser?.Username ?? "Operator"),
                displayColor);

            var item = new System.Windows.Controls.ListBoxItem
            {
                Content = row,
                Background = isAcked
                    ? new SolidColorBrush(Color.FromRgb(30, 30, 30))
                    : Brushes.Transparent,
                Tag = alarm.AlarmId,
                Padding = new Thickness(0)
            };
            if (w.RowHeight > 0)
                item.Height = w.RowHeight;
            listBox.Items.Add(item);
        }
    }

    /// <summary>更新 EventDisplayWidget 显示（从事件缓冲按 LevelFilter 过滤）</summary>
    private void UpdateEventDisplay(FrameworkElement fe, EventDisplayWidget w)
    {
        var listBox = UnwrapBorderRadius(fe) as System.Windows.Controls.ListBox
            ?? (fe as Border)?.Child as System.Windows.Controls.ListBox;
        if (listBox?.Tag?.ToString() != "EventList") return;

        // 按级别过滤（All 显示全部，其余忽略大小写精确匹配）
        IEnumerable<EventLogEntry> events = _eventBuffer.Snapshot();
        if (!string.IsNullOrEmpty(w.LevelFilter) && !w.LevelFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var level = w.LevelFilter;
            events = events.Where(e => e.Level.Equals(level, StringComparison.OrdinalIgnoreCase));
        }
        var sorted = events.OrderByDescending(e => e.Timestamp).ToList();

        listBox.Items.Clear();
        foreach (var e in sorted)
        {
            listBox.Items.Add(ScreenRenderer.BuildEventRow(
                e.Timestamp.ToLocalTime().ToString("HH:mm:ss"),
                e.Level,
                e.Message,
                w.FontSize > 0 ? w.FontSize : 11));
        }
    }

    private void SetupSoundPlayer()
    {
        // 注册声音事件回调
        _alarmService.OnSoundRequested += soundFile =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 如果有自定义声音文件则播放，否则用默认 Beep
                if (!string.IsNullOrEmpty(soundFile) && File.Exists(soundFile))
                {
                    try
                    {
                        var player = new MediaPlayer();
                        player.Open(new Uri(soundFile));
                        player.Play();
                    }
                    catch { /* 忽略播放失败 */ }
                }
            }));
        };

        _alarmService.OnSoundStopRequested += () =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 声音停止由 AlarmService 状态控制
            }));
        };
    }

    private void SetupIdleDetection()
    {
        _idleTimer.Interval = TimeSpan.FromSeconds(1);
        _idleTimer.Tick += (_, _) =>
        {
            _idleSeconds++;
            if (_idleSeconds > 600)
                ScreenHost.Opacity = 0.1;
            if (_idleSeconds > 605) ScreenHost.Opacity = 1;
        };
        _idleTimer.Start();
        MouseMove += (_, _) => { _idleSeconds = 0; ScreenHost.Opacity = 1; _kiosk?.Touch(); };
        TouchDown += (_, _) => { _idleSeconds = 0; ScreenHost.Opacity = 1; _kiosk?.Touch(); };
    }

    private void SetupUITimer()
    {
        _uiTimer.Interval = TimeSpan.FromMilliseconds(200);
        _uiTimer.Tick += (_, _) =>
        {
            UpdateStatusBar();
            RefreshScreen();
            // 周期兜底刷新报警条/报警列表：与 OnAlarmChanged 事件并行，
            // 确保冷启动后 PLC 已产生的报警（TagCache 收第一条 BatchUpdate 后）
            // 能在下一个 200ms tick 内显示，避免 AlarmBar/AlarmDisplay 停在初始"无报警"状态。
            RefreshAlarmWidgets();
            TimeText.Text = DateTime.Now.ToString("HH:mm:ss");
        };
        _uiTimer.Start();

        SetupAnimTimer();
    }

    /// <summary>独立 50ms 动画定时器：驱动管道流动 / 鼓风机旋转 / 传送带运动。</summary>
    private void SetupAnimTimer()
    {
        _animTimer.Interval = TimeSpan.FromMilliseconds(50);
        _animTimer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            var dt = (now - _lastAnimTick).TotalSeconds;
            _lastAnimTick = now;
            // 防御：首次 tick 或系统休眠导致 dt 异常时跳过，避免跳变
            if (dt <= 0 || dt > 1.0) return;

            UpdateAnimations(dt);
        };
        _animTimer.Start();
    }

    private void UpdateStatusBar()
    {
        var stats = _alarmService.GetStats();
        _alarmActive = stats.UnackedCount > 0;

        if (_alarmService.IsBlinkActive)
        {
            ConnStatusText.Text = $"ALARM! ({stats.UnackedCount} unacked)";
            ConnStatusText.Foreground = Brushes.OrangeRed;
            ConnStatusText.ToolTip = "未确认报警";
        }
        else if (!_alarmActive)
        {
            var states = _dm.GetConnectionStates();

            if (states.Count == 0)
            {
                // 无设备: Demo 模式或工程未配置设备
                ConnStatusText.Text = "NO DEV";
                ConnStatusText.Foreground = Brushes.Gray;
                ConnStatusText.ToolTip = "未配置任何设备（检查工程设备列表）";
            }
            else
            {
                int total = states.Count;
                int connected = states.Values.Count(v => v);
                int offline = total - connected;

                if (offline == 0)
                {
                    ConnStatusText.Text = $"LIVE ({total})";
                    ConnStatusText.Foreground = Brushes.LimeGreen;
                    ConnStatusText.ToolTip = $"所有 {total} 个设备已连接";
                }
                else
                {
                    ConnStatusText.Text = $"LIVE {connected}/{total}";
                    ConnStatusText.Foreground = connected > 0
                        ? Brushes.Orange      // 部分在线
                        : Brushes.Red;        // 全部离线

                    // 列出每个设备的状态
                    var detail = string.Join("\n", states.Select(kv =>
                        kv.Value
                            ? $"  ✓ {kv.Key}"
                            : $"  ✗ {kv.Key} - {_dm.GetLastError(kv.Key) ?? "未知错误"}"));
                    ConnStatusText.ToolTip = $"设备连接状态 ({connected}/{total}):\n{detail}";
                }
            }
        }
    }

    private void RefreshScreen()
    {
        // 仅在导航或首次渲染时重建整个视觉树
        if (_needsFullRender)
        {
            // 重建视觉树前先收起数字键盘/就地编辑框：就地编辑框挂在 ScreenHost 上，
            // 若被 Clear 掉而状态未复位，会残留 _editingWidget 引用导致控件永久隐藏。
            CloseNumericInput();

            var layered = _renderer.RenderLayered(_currentBottomScreen, _currentMainScreen, _currentTopScreen, false);
            ScreenHost.Children.Clear();
            ScreenHost.Width = _currentMainScreen.Width;
            ScreenHost.Height = _currentMainScreen.Height;
            ScreenHost.Children.Add(layered);

            // 注册控件的交互事件（仅重建时执行一次，避免重复注册）
            RegisterWidgetEvents(ScreenHost);

            _needsFullRender = false;
        }

        // 每周期更新数据绑定
        UpdateDisplayValues(ScreenHost, _cache.Snapshot());
    }

    /// <summary>
    /// 穿透 ScreenRenderer.EnsureBorderRadius 产生的圆角包裹 Border，
    /// 获取内部实际交互控件（Button/TextBox/ProgressBar 等）。
    /// 自然 Border（如 TextLabel 外层）不会被误穿透，因为其内部子元素不带 Widget Tag。
    /// </summary>
    private static FrameworkElement UnwrapBorderRadius(FrameworkElement fe)
    {
        if (fe is Border border
            && border.Child is FrameworkElement inner
            && inner.Tag is Widget)
            return inner;
        return fe;
    }

    /// <summary>
    /// DFS 递归遍历渲染树，枚举所有 Tag=Widget 的交互节点。
    /// 仅递归 Panel 子节点，叶元素（TextBlock 等）跳过。
    /// Runtime 用 RenderLayered 把多层画面塞进单个 rootGrid，直接遍历 ScreenHost.Children
    /// 只会命中根节点而漏掉内部控件，因此必须递归到每一层。
    /// </summary>
    private static IEnumerable<(FrameworkElement actual, Widget w)> EnumerateWidgets(FrameworkElement root)
    {
        if (root is not Panel panel) yield break;

        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement fe) continue;

            var actual = UnwrapBorderRadius(fe);
            if (actual.Tag is Widget w)
            {
                yield return (actual, w);
            }
            else if (actual is Panel inner)
            {
                foreach (var it in EnumerateWidgets(inner))
                    yield return it;
            }
        }
    }

    private void UpdateDisplayValues(Panel root, IReadOnlyDictionary<string, TagValue> values)
    {
        foreach (var child in root.Children)
        {
            if (child is FrameworkElement fe && fe.Tag is Widget w)
            {
                // 编辑中的控件暂停刷新：否则 200ms 轮询会用 PLC 值覆盖用户正在输入的内容
                if (!ReferenceEquals(w, _numericWidget) && !ReferenceEquals(w, _editingWidget))
                {
                    var actual = UnwrapBorderRadius(fe);
                    // 权限灰显：用户安全级别低于控件要求时禁用
                    ApplySecurityLevel(actual, w);
                    UpdateWidgetValue(actual, w, values);
                }
            }
            if (child is Panel panel)
                UpdateDisplayValues(panel, values);
        }
    }

    /// <summary>根据当前用户安全级别灰显/禁用控件</summary>
    private void ApplySecurityLevel(FrameworkElement fe, Widget w)
    {
        if (w.MinSecurityLevel <= 0) return; // 无限制

        bool hasAccess = _auth.HasSecurityLevel(w.MinSecurityLevel);

        if (!hasAccess)
        {
            fe.Opacity = 0.3;
            fe.IsEnabled = false;
            if (fe is Control ctrl)
                ctrl.IsEnabled = false;
        }
        else
        {
            fe.Opacity = w.Opacity;
            fe.IsEnabled = true;
            if (fe is Control ctrl)
                ctrl.IsEnabled = true;
        }
    }

    /// <summary>
    /// 绑定 Key 非空但缓存快照未命中时输出一次性告警（按 控件类型+Key 去重，不刷屏）。
    /// 常见根因：控件的「数据来源/直接地址/目标设备」与画面轮询的虚拟 Tag 不一致——
    /// 例如漏选目标设备（key=D20，实际轮询的是 ModbusPro|D20），或绑定了不存在的变量。
    /// values 为空（冷启动尚无任何轮询结果）时跳过，避免全员误报。
    /// </summary>
    private void WarnIfBindingKeyMissing(Widget w, string? bindingKey, IReadOnlyDictionary<string, TagValue> values)
    {
        if (string.IsNullOrEmpty(bindingKey) || values.Count == 0 || values.ContainsKey(bindingKey)) return;

        if (!_bindingMissWarned.Add((w.GetType(), bindingKey))) return;

        if (w is not IHasDataBinding d) return;
        Logger.Warn("[Bind] 控件绑定未命中缓存快照（运行时将读不到值）: widget={Widget}, key={Key}, dataSource={Source}, directAddress={Addr}, device={Device}。" +
                    "请核对控件的数据来源/直接地址/目标设备与画面轮询虚拟 Tag 是否一致",
            w.GetType().Name, bindingKey, d.DataSource, d.DirectAddress, d.DirectDeviceId);
    }

    private void UpdateWidgetValue(FrameworkElement fe, Widget w,
        IReadOnlyDictionary<string, TagValue> values)
    {
        var bindingKey = (w as IHasDataBinding)?.GetBindingKey();
        WarnIfBindingKeyMissing(w, bindingKey, values);

        switch (w)
        {
            case NumericWidget nw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var ntv):
                // 数值控件：AllowInput=false 渲染为 Border+TextBlock；AllowInput=true 渲染为 Button(Content=TextBlock)
                var numVal = RawValue.ToDouble(ntv.Raw);
                var numText = numVal.ToString($"F{nw.Decimals}");
                numText = string.IsNullOrEmpty(nw.Unit) ? numText : $"{numText} {nw.Unit}";
                if (fe is TextBlock ntb)
                {
                    ntb.Text = numText;
                }
                else if (fe is System.Windows.Controls.Button nbtn && nbtn.Content is TextBlock ntb2)
                {
                    ntb2.Text = numText;
                }
                break;

            case BarGraphWidget bg when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var bv):
                if (fe is ProgressBar pb)
                    pb.Value = Math.Clamp(RawValue.ToDouble(bv.Raw), bg.Min, bg.Max);
                break;

            case LampWidget lw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var lv):
                var lampValue = RawValue.ToBool(lv.Raw);
                if (fe is System.Windows.Shapes.Ellipse ell)
                {
                    var c = lampValue ? lw.OnColor : lw.OffColor;
                    ell.Fill = new SolidColorBrush(new Color { A = c.A, R = c.R, G = c.G, B = c.B });
                }
                break;

            case NumStateLampWidget nsl when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var nslv):
                if (fe is Border { Child: Grid nslGrid })
                {
                    // 无值(Raw 为 null)时按 0 处理，文本显示 0 而非空白
                    var val = RawValue.ToDouble(nslv.Raw);
                    var matchedColor = nsl.DefaultColor;
                    foreach (var (min, max, color) in nsl.Thresholds)
                    {
                        if (val >= min && val <= max)
                        {
                            matchedColor = color;
                            break;
                        }
                    }
                    foreach (var child in nslGrid.Children)
                    {
                        switch (child)
                        {
                            case System.Windows.Shapes.Ellipse nslEll:
                                nslEll.Fill = new SolidColorBrush(new Color { A = matchedColor.A, R = matchedColor.R, G = matchedColor.G, B = matchedColor.B });
                                break;
                            case TextBlock nslTb:
                                nslTb.Text = val.ToString();
                                break;
                        }
                    }
                }
                break;

            case DynamicTextWidget dt when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var dtv):
                if (fe is Border { Child: TextBlock dtTb })
                {
                    var rawVal = RawValue.ToDouble(dtv.Raw);
                    dtTb.Text = string.IsNullOrEmpty(dt.Format)
                        ? rawVal.ToString()
                        : string.Format($"{{0:{dt.Format}}}", rawVal);
                }
                break;

            case ScrollLabelWidget st when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var stv):
                if (fe is Border { Child: TextBlock stTb })
                    stTb.Text = stv.Raw?.ToString() ?? "";
                break;

            case LiquidLevelWidget ll when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var llv):
                if (fe is ProgressBar llPb)
                    llPb.Value = Math.Clamp(RawValue.ToDouble(llv.Raw), ll.Min, ll.Max);
                break;

            case StateImageWidget si when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var siv):
                if (fe is Image siImg)
                {
                    var val = RawValue.ToInt(siv.Raw);
                    var matched = si.States.FirstOrDefault(s => s.Value == val);
                    if (!string.IsNullOrEmpty(matched.Image))
                    {
                        try
                        {
                            var resolvedPath = System.IO.Path.IsPathRooted(matched.Image)
                                ? matched.Image : System.IO.Path.GetFullPath(matched.Image);
                            siImg.Source = ImageCache.GetOrLoad(resolvedPath);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"[StateImageWidget] 加载图片失败: {ex.Message}");
                        }
                    }
                }
                break;

            case ToggleSwitchWidget ts when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var sv):
                var switchOn = RawValue.ToBool(sv.Raw);
                if (fe is Button btn)
                    btn.Content = switchOn ? ts.OnText : ts.OffText;
                break;

            case ClockWidget cw:
                // 时钟渲染为 Border→TextBlock；fe 可能是 Border（非 BorderRadius 包裹时）
                var clockTb = (fe as Border)?.Child as TextBlock ?? fe as TextBlock;
                if (clockTb == null) break;

                if (cw.Mode != ClockMode.System && !string.IsNullOrEmpty(bindingKey)
                    && values.TryGetValue(bindingKey, out var cv))
                {
                    var secs = RawValue.ToDouble(cv.Raw);
                    clockTb.Text = ClockWidget.FormatSeconds(secs, cw.TimeFormat, cw.BlinkColon);
                }
                else
                {
                    clockTb.Text = ClockWidget.GetDisplayText(cw);
                }
                break;

            case AnalogClockWidget acw:
                // 表盘时钟指针与星期/日期随系统时间刷新；仿真/离线无需绑定变量
                ScreenRenderer.ApplyAnalogClockAngles(fe, acw, acw.GetNow());
                break;

            case TextInputWidget ti when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var tv):
                if (fe is TextBox textTb) textTb.Text = tv.Raw?.ToString() ?? "";
                break;

            case SliderWidget sl when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var sv):
                if (fe is System.Windows.Controls.Slider sld)
                    sld.Value = Math.Clamp(RawValue.ToDouble(sv.Raw), sl.Min, sl.Max);
                break;

            case DropdownSelectWidget ds when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var dv):
                if (fe is ComboBox cb)
                {
                    var idx = RawValue.ToInt(dv.Raw);
                    if (idx >= 0 && idx < cb.Items.Count)
                        cb.SelectedIndex = idx;
                }
                break;

            case BitStateSetWidget bss when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var bv):
                if (fe is Button bssBtn)
                {
                    var currentWord = RawValue.ToInt(bv.Raw);
                    var bitOn = (currentWord & (1 << bss.Bit)) != 0;
                    bssBtn.Background = bitOn ? Brushes.LightGreen : Brushes.LightGoldenrodYellow;
                }
                break;

            case ProgressWidget pw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var pv):
                UpdateProgressValue(fe, pw, RawValue.ToDouble(pv.Raw));
                break;

            case LedWidget led when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var ledv):
                UpdateLedValue(fe, led, RawValue.ToDouble(ledv.Raw));
                break;

            case WaveWidget ww when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var wv):
                UpdateWaveValue(fe, ww, bindingKey, RawValue.ToDouble(wv.Raw));
                break;

            case PipeWidget pipe when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var pipev):
                SetPipeFlowing(fe, RawValue.ToBool(pipev.Raw));
                break;

            case ValveWidget valve when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var valvev):
                UpdateValveValue(fe, valve, RawValue.ToBool(valvev.Raw));
                break;

            case BlowerWidget blw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var blwv):
                SetWidgetRunning(fe, blw, RawValue.ToBool(blwv.Raw));
                break;

            case ConveyorWidget cw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var cwv):
                SetWidgetRunning(fe, cw, RawValue.ToBool(cwv.Raw));
                break;

            case BottleWidget bottle when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var botv):
                UpdateBottleValue(fe, bottle, RawValue.ToDouble(botv.Raw));
                break;

            case ThermometerWidget thermo when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var thv):
                UpdateThermometerValue(fe, thermo, RawValue.ToDouble(thv.Raw), thv.DataType);
                break;

            case GaugeWidget gauge when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var gv):
                UpdateGaugeValue(fe, gauge, RawValue.ToDouble(gv.Raw), gv.DataType);
                break;

            // 以上 case 覆盖全部内置控件；未命中的即第三方插件控件，
            // 回退到 Schema 上登记的 ValueUpdater，使插件无需修改本类即可参与运行时刷新。
            default:
                var updater = _widgetRegistry.GetSchema(w)?.ValueUpdater;
                if (updater != null)
                    updater(fe, w, bindingKey, values);
                break;
        }
    }

    // ─── 新增工控控件值刷新辅助方法 ───

    /// <summary>进度条：Bar 形态更新 ProgressBar.Value，Ring 形态重建填充弧，并刷新百分比文本。</summary>
    private void UpdateProgressValue(FrameworkElement fe, ProgressWidget w, double val)
    {
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var percent = Math.Clamp((val - w.Min) / range, 0, 1);
        var percent100 = percent * 100;
        var text = $"{percent100.ToString($"F{w.Decimals}")}%";

        // Bar 形态：无 ShowText 时 fe 直接是 ProgressBar；有 ShowText 时 fe 是 Grid
        if (w.Shape == ProgressShape.Bar)
        {
            var bar = fe as ProgressBar ?? ScreenRenderer.FindTaggedChild<ProgressBar>(fe, "ProgressBar");
            if (bar != null) bar.Value = percent100;

            var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "ProgressText");
            if (textBlock != null) textBlock.Text = text;
            return;
        }

        // Ring 形态：更新填充弧 Path.Data 与文本
        UpdateProgressRing(fe, w, percent, text);
    }

    private void UpdateProgressRing(FrameworkElement fe, ProgressWidget w, double percent, string text)
    {
        var size = Math.Min(w.Width, w.Height);
        if (size <= 0) size = 50;
        var r = size / 2 * 0.8;
        var cx = w.Width / 2;
        var cy = w.Height / 2;

        var arc = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Path>(fe, "ProgressRingArc");
        if (arc != null)
        {
            var startAngle = -90.0;
            var sweep = 360.0 * percent;
            if (sweep > 0.001)
            {
                var fig = new PathFigure { StartPoint = PointOnCircle(cx, cy, r, startAngle) };
                fig.Segments.Add(new ArcSegment(PointOnCircle(cx, cy, r, startAngle + sweep),
                    new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, false));
                var geom = new PathGeometry();
                geom.Figures.Add(fig);
                arc.Data = geom;
                arc.Visibility = Visibility.Visible;
            }
            else
            {
                arc.Visibility = Visibility.Collapsed;
            }
        }

        var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "ProgressText");
        if (textBlock != null) textBlock.Text = text;
    }

    private static Point PointOnCircle(double cx, double cy, double r, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180;
        return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }

    /// <summary>LED 数码管：定位 Tag=LedPanel 的 StackPanel，重绘七段。</summary>
    private void UpdateLedValue(FrameworkElement fe, LedWidget w, double val)
    {
        var panel = ScreenRenderer.FindTaggedChild<StackPanel>(fe, "LedPanel");
        if (panel == null) return;

        var text = ScreenRenderer.FormatLedText(val, w.Digits, w.Decimals);
        var onBrush = new SolidColorBrush(ToMediaColor(w.OnColor));
        var offBrush = new SolidColorBrush(ToMediaColor(w.OffColor));
        ScreenRenderer.PopulateLedPanel(panel, text, w.SegmentRatio, onBrush, offBrush);
    }

    /// <summary>波形图：维护每控件 FIFO 采样缓冲，追加新点并滚动平移 Polyline.Points。</summary>
    private void UpdateWaveValue(FrameworkElement fe, WaveWidget w, string bindingKey, double val)
    {
        var line = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Polyline>(fe, "WaveLine");
        if (line == null) return;

        var count = Math.Max(10, w.SampleCount);
        if (!_waveBuffers.TryGetValue(bindingKey, out var buffer))
        {
            buffer = new Queue<double>(count);
            _waveBuffers[bindingKey] = buffer;
        }

        // 归一化到 0~1
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var norm = Math.Clamp((val - w.Min) / range, 0, 1);

        buffer.Enqueue(norm);
        while (buffer.Count > count) buffer.Dequeue();

        // 用当前缓冲重建 Points（滚动效果）
        var pts = new PointCollection();
        var samples = buffer.ToArray();
        int n = samples.Length;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Math.Max(n - 1, 1);
            double y = w.Height - samples[i] * w.Height;
            pts.Add(new Point(t * w.Width, y));
        }
        line.Points = pts;
    }

    /// <summary>管道：切换 PipeFlow 元素可见性（流动动画由 _animTimer 驱动平移）。</summary>
    private void SetPipeFlowing(FrameworkElement fe, bool flowing)
    {
        var flow = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "PipeFlow");
        if (flow != null) flow.Visibility = flowing ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>阀门：更新手柄角度（开=0°/关=90°）与状态指示环颜色。</summary>
    private void UpdateValveValue(FrameworkElement fe, ValveWidget w, bool isOpen)
    {
        var handle = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "ValveHandle");
        if (handle != null && handle.RenderTransform is RotateTransform rt)
            rt.Angle = isOpen ? 0 : 90;

        var ring = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, "ValveStateRing");
        if (ring != null)
        {
            var c = isOpen ? w.OpenColor : w.ClosedColor;
            ring.Stroke = new SolidColorBrush(ToMediaColor(c));
        }
    }

    /// <summary>鼓风机/传送带：更新控件 Running 状态（动画由 _animTimer 依据 Running 驱动）。</summary>
    private static void SetWidgetRunning(FrameworkElement fe, DataBoundWidget w, bool running)
    {
        // Running 状态直接写入控件模型，动画定时器读取它决定是否运动。
        // 控件模型由 EnumerateWidgets 枚举，与渲染树节点一一对应。
        switch (w)
        {
            case BlowerWidget bw: bw.Running = running; break;
            case ConveyorWidget cw: cw.Running = running; break;
        }
    }

    /// <summary>瓶子：液位 Border 高度按 Min/Max 归一化 + 数值文本刷新。</summary>
    private void UpdateBottleValue(FrameworkElement fe, BottleWidget w, double val)
    {
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((val - w.Min) / range, 0, 1);

        var liquid = ScreenRenderer.FindTaggedChild<Border>(fe, "BottleLiquid");
        if (liquid != null) liquid.Height = w.Height * level;

        var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "BottleText");
        if (textBlock != null) textBlock.Text = val.ToString("F0");
    }

    // 温度计子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找液柱/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, ThermoRefs> _thermoRefs = new();
    private sealed class ThermoRefs
    {
        public Border? Column;
        public Ellipse? BulbLiquid;
        public TextBlock? Text;
        public Color? LastMercury;   // 缓存上一次液柱色，避免每次刷新都 new Brush（P2-7）
    }

    /// <summary>温度计：液柱 Border 高度按 Min/Max 归一化（从底部向上生长）+ 数值文本刷新。
    /// dataType 为绑定 Tag 的数据类型：整数族强制 0 位小数，浮点族按 DecimalPlaces 显示。</summary>
    private void UpdateThermometerValue(FrameworkElement fe, ThermometerWidget w, double val, DataType dataType)
    {
        const double MIN_W = 40, MIN_H = 80;
        var width = Math.Max(w.Width, MIN_W);
        var height = Math.Max(w.Height, MIN_H);

        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((val - w.Min) / range, 0, 1);

        // 与渲染共用同一套几何，保证运行时液柱与设计态玻璃管/球泡对齐
        var g = ThermometerGeometry.Compute(width, height, w.Min, w.Max);
        var liquidH = Math.Max(0, g.TubeAvailH * level);

        // 缓存子元素引用，避免每次刷新都遍历可视化树（P1-5）
        var refs = _thermoRefs.GetValue(fe, f =>
        {
            var r = new ThermoRefs();
            r.Column = ScreenRenderer.FindTaggedChild<Border>(f, "ThermometerColumn");
            r.BulbLiquid = ScreenRenderer.FindTaggedChild<Ellipse>(f, "ThermometerBulbLiquid");
            r.Text = ScreenRenderer.FindTaggedChild<TextBlock>(f, "ThermometerText");
            return r;
        });

        if (refs.Column != null)
        {
            refs.Column.Height = liquidH;
            // Canvas 子元素定位只认 Canvas.Top/Left（Margin 无效）；改用 Canvas.SetTop 让液柱自底向上生长
            Canvas.SetTop(refs.Column, g.TubeBottom - liquidH);
        }

        // 越界变色：仅在颜色变化时重建 Brush（高频刷新下避免无谓分配，P2-7）
        ScreenRenderer.ResolveThermometerMercury(w, val, out var mercury, out var light);
        if (refs.LastMercury != mercury)
        {
            refs.LastMercury = mercury;
            var brush = new LinearGradientBrush(light, mercury, 90.0);
            if (refs.Column != null) refs.Column.Background = brush;
            if (refs.BulbLiquid != null) refs.BulbLiquid.Fill = brush; // Ellipse 继承 Shape，用 Fill 而非 Background
        }

        if (refs.Text != null)
        {
            // 运行时按绑定 Tag 数据类型决定小数位：整数强制 0 位；float/double 用 DecimalPlaces
            var decimals = ScreenRenderer.ResolveDecimals(dataType, w.DecimalPlaces);
            refs.Text.Text = ScreenRenderer.FormatNumericText(val, decimals, w.Unit, string.Empty);
        }
    }

    // 仪表盘子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找指针/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, GaugeRefs> _gaugeRefs = new();
    private sealed class GaugeRefs
    {
        public Polygon? Needle;
        public Ellipse? CenterCap;
        public TextBlock? Value;
        public Color? LastAlarm;   // 缓存上一次报警色，避免每次刷新都 new Brush（P2-7）
    }

    /// <summary>仪表盘：指针角度按 Min/Max 归一化旋转 + 中央数值文本刷新 + 越限变色。
    /// dataType 为绑定 Tag 的数据类型：整数族强制 0 位小数；float/double 用 DecimalPlaces。
    /// 几何与配色分别取自 GaugeGeometry.Compute / ScreenRenderer.ResolveGaugeValueColor，
    /// 与 RenderGauge 共用同一套计算，保证设计态与运行态完全一致。</summary>
    private void UpdateGaugeValue(FrameworkElement fe, GaugeWidget w, double val, DataType dataType)
    {
        var g = GaugeGeometry.Compute(w.Width, w.Height, w.ArcAngle);

        var refs = _gaugeRefs.GetValue(fe, f => new GaugeRefs
        {
            Needle = ScreenRenderer.FindTaggedChild<Polygon>(f, "GaugeNeedle"),
            CenterCap = ScreenRenderer.FindTaggedChild<Ellipse>(f, "GaugeCenterCap"),
            Value = ScreenRenderer.FindTaggedChild<TextBlock>(f, "GaugeValue"),
        });

        // 指针：只改 Angle，保留渲染时设定的旋转中心（局部坐标 halfW, len），确保绕圆心旋转
        if (refs.Needle?.RenderTransform is RotateTransform rt)
            rt.Angle = g.AngleFor(val, w.Min, w.Max);

        // 越限变色：仅在报警色变化时重建 Brush（高频刷新下避免无谓分配，P2-7）。
        // 报警时指针、中心圆帽、中央数值统一切换为报警色；恢复常态则回到各自配置色。
        var alarm = ScreenRenderer.ResolveGaugeValueColor(w, val);
        if (refs.LastAlarm != alarm)
        {
            refs.LastAlarm = alarm;
            var needleColor = alarm ?? ToMediaColor(w.NeedleColor);
            if (refs.Needle != null) refs.Needle.Fill = new SolidColorBrush(needleColor);
            if (refs.CenterCap != null) refs.CenterCap.Fill = new SolidColorBrush(needleColor);
            if (refs.Value != null)
                refs.Value.Foreground = new SolidColorBrush(alarm ?? ToMediaColor(w.ValueColor));
        }

        if (refs.Value != null)
        {
            var decimals = ScreenRenderer.ResolveDecimals(dataType, w.DecimalPlaces);
            refs.Value.Text = ScreenRenderer.FormatNumericText(val, decimals, null);
        }
    }

    // ─── 动画驱动 ───

    /// <summary>
    /// 每 50ms 依据控件 Running/Flowing 状态做增量动画：
    /// 管道流动（平移 PipeFlow）、鼓风机扇叶旋转（累加 BlowerBlades 角度）、传送带滚轮旋转。
    /// </summary>
    private void UpdateAnimations(double dt)
    {
        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            switch (w)
            {
                case PipeWidget pipe when pipe.Flowing:
                    AnimatePipe(actual, pipe, dt);
                    break;
                case BlowerWidget blower when blower.Running:
                    AnimateBlower(actual, blower, dt);
                    break;
                case ConveyorWidget conveyor when conveyor.Running:
                    AnimateConveyor(actual, conveyor, dt);
                    break;
            }
        }
    }

    private void AnimatePipe(FrameworkElement fe, PipeWidget w, double dt)
    {
        var flow = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "PipeFlow");
        if (flow == null) return;

        var delta = w.FlowSpeed * dt;
        // 累计偏移，超出一个周期后回卷，形成连续流动
        var existing = flow.RenderTransform as TranslateTransform;
        var offset = existing?.X ?? 0;
        offset += delta;

        var cycle = w.Direction == PipeDirection.Horizontal ? w.Width : w.Height;
        if (cycle > 0) offset %= cycle;

        flow.RenderTransform = new TranslateTransform(offset, 0);
    }

    private void AnimateBlower(FrameworkElement fe, BlowerWidget w, double dt)
    {
        var blades = ScreenRenderer.FindTaggedChild<Canvas>(fe, "BlowerBlades");
        if (blades == null) return;

        var existing = blades.RenderTransform as RotateTransform;
        var angle = existing?.Angle ?? 0;
        angle = (angle + w.Speed * dt) % 360;

        // 围绕扇叶面板中心旋转
        blades.RenderTransform = new RotateTransform(angle, blades.Width / 2, blades.Height / 2);
        blades.RenderTransformOrigin = new Point(0.5, 0.5);
    }

    private void AnimateConveyor(FrameworkElement fe, ConveyorWidget w, double dt)
    {
        var rollers = ScreenRenderer.FindTaggedChild<Canvas>(fe, "ConveyorRollers");
        if (rollers == null) return;

        var delta = w.Speed * dt;
        // 平移滚轮面板，模拟皮带前进；累计偏移按滚轮间距回卷
        var existing = rollers.RenderTransform as TranslateTransform;
        var offset = existing?.X ?? 0;
        offset += delta;

        var count = Math.Max(2, w.RollerCount);
        var spacing = w.Width * 0.8 / (count - 1);
        if (spacing > 0) offset %= spacing;

        rollers.RenderTransform = new TranslateTransform(offset, 0);
    }

    // FindTaggedChild 已统一移至 ScreenRenderer（public static，视觉树遍历，穿透 Viewbox 等
    // 任意单子元素容器）。旧私有实现只递归 Panel.Children 与 Border.Child，导致 RenderLed 的
    // Border→Viewbox→StackPanel(Tag=LedPanel) 结构查找失败、LED 运行时永不刷新（2026-09-02）。

    /// <summary>
    /// 执行写入：乐观更新缓存 + 启动写入抑制窗口 + 后台线程下发 PLC。
    /// 写入抑制窗口防止轮询在 PLC 尚未处理完写入时读回旧值覆盖 UI。
    /// ⚠ 写入必须放到后台线程执行：HslDeviceDriver 的 WriteAsync 是同步网络调用，
    ///   在 UI 线程直接 await/fire-and-forget 会阻塞界面甚至卡死。包裹 try/catch 并记录
    ///   命中驱动的 deviceId，便于确认是本地内存还是真实 PLC 驱动。
    /// </summary>
    private void PerformWrite(string cacheKey, object value, DataType dataType, string deviceId, string? rawAddress = null)
    {
        // 0. 解析实际写入地址与数据类型：
        //    变量模式下 cacheKey 是变量名，驱动需要的是 PLC 地址（如 D100），且需用变量表声明的 DataType，
        //    否则 ModbusPro 等驱动无法解析地址导致写入失败、或字节错位导致读回乱值。
        //    直接地址模式下 cacheKey 是 "deviceId|address" 复合 key，rawAddress 是驱动层的真实 PLC 地址。
        var writeAddress = rawAddress
            ?? (_tagAddressMap.TryGetValue(cacheKey, out var resolvedAddress) ? resolvedAddress : cacheKey);
        if (_tagDataTypeMap.TryGetValue(cacheKey, out var resolvedType))
            dataType = resolvedType;

        // ⚠ 关键清洗：控件 object 属性（如 ButtonWidget.WriteValue）经工程 JSON 反序列化
        //   会被还原成 System.Text.Json.JsonElement。直接写入会污染 TagCache 的 Raw 为
        //   JsonElement，导致画面刷新 Convert.ToInt32(JsonElement) 抛 InvalidCastException。
        //   这里按目标 dataType 强制转换为真实 CLR 类型后再写缓存与驱动。
        //   RawValue.Coerce 仅对 DataType.Raw 且 value 为 null 时可能返回 null，这里显式回退。
        object coerced = RawValue.Coerce(value, dataType) ?? value;

        // 1. 乐观更新缓存（UI 即时反馈）+ 启动写入抑制窗口
        var suppressMs = _project?.Runtime.WriteSuppressWindowMs ?? 300;
        if (suppressMs > 0)
            _cache.SetWithSuppress(cacheKey, coerced, TimeSpan.FromMilliseconds(suppressMs));
        else
            _cache.Set(cacheKey, coerced);

        // 2. 本机内存设备归一化：绑定 ModbusPro 的变量永远走本地驱动，
        //    避免误命中同名/未连接的真实 HslDeviceDriver 触发同步网络阻塞。
        if (LocalMemory.IsLocalMemory(deviceId))
            deviceId = LocalMemory.DeviceId;

        // 数据来源：显式传入 rawAddress 视为直接地址模式，否则视为变量模式。
        // 记录到日志便于复现时确认写入路径（驱动选错/地址错位/类型错都是常见根因）。
        var sourceMode = rawAddress != null ? "DirectAddress" : "Variable";

        // 3. 后台线程下发 PLC，避免 UI 线程被同步网络调用阻塞
        _ = Task.Run(async () =>
        {
            try
            {
                var driver = _dm.Get(deviceId);
                if (driver == null)
                {
                    Logger.Warn("[Write] 驱动未注册: sourceMode={SourceMode}, deviceId={DeviceId}, tag={Tag}, addr={Addr}, type={Type}, value={Value}",
                        sourceMode, deviceId, cacheKey, writeAddress, dataType, coerced);
                    return;
                }
                Logger.Info("[Write] Begin: sourceMode={SourceMode}, deviceId={DeviceId}({DriverType}, connected={Connected}), tag={Tag}, addr={Addr}, type={Type}, value={Value}({ValueType})",
                    sourceMode, deviceId, driver.GetType().Name, driver.IsConnected, cacheKey, writeAddress, dataType, coerced, coerced.GetType().Name);
                await driver.WriteAsync(writeAddress, coerced, dataType);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[Write] Failed: sourceMode={SourceMode}, deviceId={DeviceId}, tag={Tag}, addr={Addr}, type={Type}, value={Value}",
                    sourceMode, deviceId, cacheKey, writeAddress, dataType, coerced);
            }
        });
    }

    /// <summary>按按钮绑定变量/地址写入一个 bool 值，写前清洗并后台下发。</summary>
    private void WriteButtonValue(ButtonWidget btn, bool value)
    {
        var bindingKey = btn.GetBindingKey();
        if (string.IsNullOrEmpty(bindingKey)) return;
        var deviceId = ResolveDeviceId(btn);
        var dataType = btn.DirectDataType ?? DataType.Bool;
        var rawAddress = btn.DataSource == DataSourceType.DirectAddress ? btn.DirectAddress : null;
        PerformWrite(bindingKey, value, dataType, deviceId, rawAddress);
    }

    /// <summary>
    /// 解析控件的目标设备ID。
    /// 优先级：控件 DirectDeviceId → 变量表映射 → 工程首个设备 → 任意已连接设备 → 本机内存（恒注册）
    /// </summary>
    private string ResolveDeviceId(DataBoundWidget w)
    {
        var id = w.DirectDeviceId
            ?? (_tagDeviceMap.TryGetValue(w.TagName ?? "", out var tagId) ? tagId : null)
            ?? _project?.Devices.FirstOrDefault()?.Id
            ?? _dm.GetConnectionStates().Keys.FirstOrDefault()
            ?? LocalMemory.DeviceId;

        // 本机内存设备一律归一化，命中本地驱动
        if (LocalMemory.IsLocalMemory(id))
            return LocalMemory.DeviceId;
        return id;
    }

    /// <summary>注册控件交互事件（仅在画面重建时调用一次，避免重复绑定）</summary>
    private void RegisterWidgetEvents(Panel root)
    {
        foreach (var (actual, w) in EnumerateWidgets(root))
        {
            switch (w)
            {
                    case ButtonWidget btn when actual is Button button:
                        // 自复位模式：按下写 true，松开（或移出）写 false
                        if (btn.WriteMode == ButtonWriteMode.Momentary)
                        {
                            button.PreviewMouseDown += (_, _) => WriteButtonValue(btn, true);
                            button.PreviewMouseUp += (_, _) => WriteButtonValue(btn, false);
                            button.MouseLeave += (_, _) => WriteButtonValue(btn, false);
                        }

                        button.Click += (_, _) =>
                        {
                            switch (btn.WriteMode)
                            {
                                case ButtonWriteMode.SetTrue:
                                    WriteButtonValue(btn, true);
                                    break;
                                case ButtonWriteMode.SetFalse:
                                    WriteButtonValue(btn, false);
                                    break;
                                case ButtonWriteMode.Toggle:
                                    var toggleKey = btn.GetBindingKey();
                                    if (!string.IsNullOrEmpty(toggleKey))
                                    {
                                        var currentVal = RawValue.ToInt(_cache.Get(toggleKey).Raw);
                                        WriteButtonValue(btn, currentVal == 0);
                                    }
                                    break;
                                case ButtonWriteMode.Momentary:
                                    // Click 由 PressMouseDown/Up 处理，此处仅触发脚本
                                    break;
                            }

                            // 触发绑定的脚本（ButtonWidget.ScriptTriggers）
                            if (btn.ScriptTriggers.Count > 0)
                            {
                                foreach (var scriptId in btn.ScriptTriggers)
                                {
                                    _ = _scriptExecutor.ExecuteTriggerAsync(
                                        ScriptTriggerType.OnButtonClick, btn.Id);
                                }
                            }
                        };
                        break;

                    case ScreenJumpWidget jump when actual is Button jumpBtn:
                        var targetId = jump.TargetScreenId;
                        jumpBtn.Click += (_, _) => this.NavigateTo(targetId);
                        break;

                    case ToggleSwitchWidget ts when actual is Button toggleBtn:
                        toggleBtn.Click += (_, _) =>
                        {
                            var bindingKey = ts.GetBindingKey();
                            if (!string.IsNullOrEmpty(bindingKey))
                            {
                                var deviceId = ResolveDeviceId(ts);
                                var dataType = ts.DirectDataType ?? DataType.Int16;
                                // 取反: 0→1, 非0→0
                                var currentVal = RawValue.ToInt(_cache.Get(bindingKey).Raw);
                                var toggledVal = currentVal != 0 ? 0 : 1;
                                var rawAddr = ts.DataSource == DataSourceType.DirectAddress ? ts.DirectAddress : null;
                                PerformWrite(bindingKey, toggledVal, dataType, deviceId, rawAddr);
                            }
                        };
                        break;

                    case NumericWidget nw when nw.AllowInput && actual is System.Windows.Controls.Button nb:
                        // 允许输入时点击弹出数字小键盘（nb 用于浮动定位与就地编辑），确认后写回 PLC
                        nb.Click += (_, _) => ShowNumericKeypad(nw, nb);
                        break;

                    case TextInputWidget tiw when actual is TextBox tb:
                        tb.GotFocus += (_, _) => ShowKeyboard(tb);
                        tb.LostFocus += (_, _) =>
                        {
                            var bindingKey = tiw.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey)) return;
                            var deviceId = ResolveDeviceId(tiw);
                            var dataType = tiw.DirectDataType ?? DataType.String;
                            var rawAddr = tiw.DataSource == DataSourceType.DirectAddress ? tiw.DirectAddress : null;
                            PerformWrite(bindingKey, tb.Text, dataType, deviceId, rawAddr);
                        };
                        break;

                    case DropdownSelectWidget ds when actual is ComboBox cb:
                        cb.SelectionChanged += (_, _) =>
                        {
                            var bindingKey = ds.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey) || cb.SelectedIndex < 0) return;
                            var deviceId = ResolveDeviceId(ds);
                            var dataType = ds.DirectDataType ?? DataType.Int16;
                            var rawAddr = ds.DataSource == DataSourceType.DirectAddress ? ds.DirectAddress : null;
                            PerformWrite(bindingKey, cb.SelectedIndex, dataType, deviceId, rawAddr);
                        };
                        break;

                    case SliderWidget sw when actual is System.Windows.Controls.Slider sld:
                        sld.ValueChanged += (_, _) =>
                        {
                            var bindingKey = sw.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey)) return;

                            _pendingSliderBindingKey = bindingKey;
                            _pendingSliderValue = sld.Value;
                            _pendingSliderWidget = sw;

                            if (_sliderDebounceTimer == null)
                            {
                                _sliderDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                                _sliderDebounceTimer.Tick += (_, _) =>
                                {
                                    _sliderDebounceTimer.Stop();
                                    if (_pendingSliderWidget == null || string.IsNullOrEmpty(_pendingSliderBindingKey)) return;
                                    var deviceId = ResolveDeviceId(_pendingSliderWidget);
                                    var dataType = _pendingSliderWidget.DirectDataType ?? DataType.Double;
                                    var rawAddr = _pendingSliderWidget.DataSource == DataSourceType.DirectAddress ? _pendingSliderWidget.DirectAddress : null;
                                    PerformWrite(_pendingSliderBindingKey, _pendingSliderValue, dataType, deviceId, rawAddr);
                                };
                            }
                            else
                            {
                                _sliderDebounceTimer.Stop();
                            }
                            _sliderDebounceTimer.Start();
                        };
                        break;

                    case BitStateSetWidget bss when actual is Button bssBtn:
                        bssBtn.Click += (_, _) =>
                        {
                            var bindingKey = bss.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey)) return;
                            var deviceId = ResolveDeviceId(bss);
                            var dataType = bss.DirectDataType ?? DataType.UInt16;

                            // 读当前字 → 修改指定位 → 写回
                            var cached = _cache.Get(bindingKey);
                            var currentVal = RawValue.ToInt(cached.Raw);
                            var bitMask = 1 << bss.Bit;
                            var bitValue = RawValue.ToInt(bss.Value);
                            var newVal = bitValue != 0
                                ? (currentVal | bitMask)
                                : (currentVal & ~bitMask);
                            var rawAddr = bss.DataSource == DataSourceType.DirectAddress ? bss.DirectAddress : null;
                            PerformWrite(bindingKey, newVal, dataType, deviceId, rawAddr);
                        };
                        break;

                    case AlarmDisplayWidget adw:
                        // 注册双击确认报警事件
                        if (actual is Grid grid)
                        {
                            System.Windows.Controls.ListBox? listBox = null;
                            foreach (var gridChild in grid.Children)
                            {
                                if (gridChild is System.Windows.Controls.ListBox lb && lb.Tag?.ToString() == "AlarmList")
                                {
                                    listBox = lb;
                                    break;
                                }
                            }
                            if (listBox != null)
                            {
                                listBox.MouseDoubleClick += (_, _) =>
                                {
                                    if (listBox.SelectedItem is System.Windows.Controls.ListBoxItem item
                                        && item.Tag is string alarmId)
                                    {
                                        var operatorName = _auth.CurrentUser?.Username ?? "Operator";
                                        _alarmService.Ack(alarmId, operatorName);
                                    }
                                };
                            }
                        }
                        break;

                    case ScreenKeyboardWidget skw:
                        // 捕获画布软键盘按键点击（按键 Tag=KeyboardKey，键值存 CommandParameter）
                        System.Windows.Controls.Panel? skGrid =
                            actual is System.Windows.Controls.Panel skp ? skp : (actual as Border)?.Child as System.Windows.Controls.Panel;
                        if (skGrid != null)
                        {
                            foreach (var k in skGrid.Children)
                            {
                                if (k is Button keyBtn && keyBtn.Tag?.ToString() == "KeyboardKey")
                                {
                                    keyBtn.Click += (_, _) =>
                                    {
                                        var key = keyBtn.CommandParameter?.ToString() ?? keyBtn.Content?.ToString() ?? "";
                                        HandleScreenKeyboardKey(key, skw);
                                    };
                                }
                            }
                        }
                        break;
                }
            }
    }

    /// <summary>在状态栏显示一条短消息（3秒后自动清除）</summary>
    private void ShowStatus(string message)
    {
        StatusMessageText.Text = message;
        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Normal,
            (_, _) =>
            {
                StatusMessageText.Text = "";
                timer?.Stop();
            }, Dispatcher);
        timer.Start();
    }

    /// <summary>画面跳转导航（仅切换中层画面，自动解析底/上层引用 + 按需重建扫描组）</summary>
    private void NavigateTo(string screenId)
    {
        if (_project == null) return;

        var target = _project.FindScreen(screenId);
        if (target == null)
        {
            ShowStatus($"目标画面不存在: {screenId}");
            return;
        }

        var oldScreenId = _currentMainScreen?.Id;

        _currentMainScreen = target;
        ResolveLayers(target);
        RebuildPolling();
        _needsFullRender = true;
        RefreshScreen();

        // 触发脚本钩子：旧画面卸载 / 新画面加载
        if (!string.IsNullOrEmpty(oldScreenId))
            _ = _scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenUnload, oldScreenId);
        _ = _scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenLoad, screenId);

        System.Diagnostics.Debug.WriteLine($"Navigated to screen: {target.Name}");
    }

    /// <summary>解析中层画面对应的底层/上层引用（含三级降级链）</summary>
    private void ResolveLayers(Screen mainScreen)
    {
        if (_project == null) return;

        // 底层：自身引用 → RuntimeSettings 降级 → null
        var bottomId = mainScreen.BottomScreenId ?? _project.Runtime.DefaultBottomScreenId;
        _currentBottomScreen = _project.FindScreen(bottomId);
        if (bottomId != null && _currentBottomScreen == null)
            System.Diagnostics.Debug.WriteLine($"[WARN] BottomScreenId '{bottomId}' not found, layer disabled");

        // 上层：自身引用 → RuntimeSettings 降级 → null
        var topId = mainScreen.TopScreenId ?? _project.Runtime.DefaultTopScreenId;
        _currentTopScreen = _project.FindScreen(topId);
        if (topId != null && _currentTopScreen == null)
            System.Diagnostics.Debug.WriteLine($"[WARN] TopScreenId '{topId}' not found, layer disabled");
    }

    /// <summary>动态弹出上层画面（如报警弹窗）+ 按需重建扫描组</summary>
    public void ShowTopScreen(string? screenId)
    {
        if (_project == null) return;
        _currentTopScreen = _project.FindScreen(screenId);
        RebuildPolling();
        _needsFullRender = true;
        RefreshScreen();
    }

    /// <summary>隐藏上层画面 + 按需重建扫描组</summary>
    public void HideTopScreen()
    {
        _currentTopScreen = null;
        RebuildPolling();
        _needsFullRender = true;
        RefreshScreen();
    }

    // ─── 按需轮询辅助 ───

    /// <summary>收集当前三层可见画面的所有 TagName / DirectAddress / Bindings 引用</summary>
    private HashSet<string> CollectVisibleTagNames()
    {
        var screens = new List<Screen> { _currentMainScreen };
        if (_currentBottomScreen != null) screens.Add(_currentBottomScreen);
        if (_currentTopScreen != null) screens.Add(_currentTopScreen);
        return Screen.GetAllReferencedTagNames(screens);
    }

    /// <summary>按当前可见 TagName 集合 + 报警常驻引用过滤变量表并重建扫描组</summary>
    private void RebuildPolling()
    {
        if (_project == null) return;
        var visibleNames = CollectVisibleTagNames();

        // 报警引用（变量名 + 直接地址）常驻加入轮询，不随画面切换丢失
        CollectAlarmRefs(visibleNames, out var alarmNames);
        visibleNames.UnionWith(alarmNames);

        // 从可见画面控件中收集 DirectAddress → (DirectDeviceId, DirectDataType) 元数据
        var directAddressMeta = CollectDirectAddressMeta();
        directAddressMeta.AddRange(CollectAlarmDirectAddressMeta());

        var resolvedTags = ResolveVisibleTags(visibleNames, directAddressMeta);
        _engine.RebuildScanGroups(resolvedTags);
        _perf.SetTotalTags(_engine.TagCount);
    }

    /// <summary>
    /// 扫描当前三层可见画面的所有控件，收集 DirectAddress → (deviceId, dataType) 元数据。
    /// 以 (address, deviceId) 复合维度聚合——相同 PLC 地址在不同设备上各保留一条，
    /// 供 ResolveVisibleTags 为每个设备分别创建虚拟 Tag，避免"先到先得"丢弃跨设备同名地址。
    /// </summary>
    private List<(string Address, string? DeviceId, DataType? DataType)> CollectDirectAddressMeta()
    {
        var meta = new List<(string, string?, DataType?)>();
        var screens = new List<Screen> { _currentMainScreen };
        if (_currentBottomScreen != null) screens.Add(_currentBottomScreen);
        if (_currentTopScreen != null) screens.Add(_currentTopScreen);

        foreach (var screen in screens)
        {
            if (screen == null) continue;
            foreach (var w in screen.Widgets)
            {
                if (w is not IHasDataBinding d || string.IsNullOrEmpty(d.DirectAddress)) continue;
                meta.Add((d.DirectAddress, d.DirectDeviceId, d.DirectDataType));
            }
        }

        return meta;
    }

    /// <summary>
    /// 收集报警常驻引用的变量名（变量模式）与直接地址（直接地址模式），使报警数据始终被轮询，不依赖画面可见性。
    /// </summary>
    private void CollectAlarmRefs(HashSet<string> sink, out HashSet<string> variableNames)
    {
        variableNames = new HashSet<string>();
        var defs = _project?.AllAlarms ?? Array.Empty<AlarmDef>();
        foreach (var def in defs)
        {
            if (!def.Enabled) continue;
            if (def.DataSource == DataSourceType.DirectAddress)
            {
                if (!string.IsNullOrEmpty(def.DirectAddress))
                    sink.Add(def.DirectAddress);
            }
            else if (!string.IsNullOrEmpty(def.TagName))
            {
                variableNames.Add(def.TagName);
            }
        }
    }

    /// <summary>
    /// 收集报警直接地址模式的 DirectAddress → (DirectDeviceId, DirectDataType) 元数据，
    /// 并入既有的控件直接地址元数据，供 ResolveVisibleTags 创建虚拟 Tag 时使用正确的设备与类型。
    /// </summary>
    private List<(string Address, string? DeviceId, DataType? DataType)> CollectAlarmDirectAddressMeta()
    {
        var meta = new List<(string, string?, DataType?)>();
        var defs = _project?.AllAlarms ?? Array.Empty<AlarmDef>();
        foreach (var def in defs)
        {
            if (!def.Enabled || def.DataSource != DataSourceType.DirectAddress) continue;
            if (string.IsNullOrEmpty(def.DirectAddress)) continue;
            meta.Add((def.DirectAddress, def.DirectDeviceId, def.DirectDataType));
        }
        return meta;
    }

    /// <summary>
    /// 解析可见 TagName 集合：先在工程变量表中匹配，未匹配的自动创建虚拟 Tag（直接 PLC 地址模式）。
    /// 虚拟 Tag 按 (address, deviceId) 复合维度聚合——相同地址在不同设备上各生成一份独立虚拟 Tag，
    /// Name 采用 "deviceId|address"（deviceId 为空即默认设备时退化为 address），与控件/报警的
    /// GetBindingKey() 完全对齐，保证跨设备同名地址互不覆盖。
    /// </summary>
    private List<Tag> ResolveVisibleTags(HashSet<string> visibleNames,
        List<(string Address, string? DeviceId, DataType? DataType)>? directAddressMeta = null)
    {
        var tagMap = (_project?.AllTags ?? Array.Empty<Tag>()).ToDictionary(t => t.FullName);
        // 无真实设备时兜底到本机内存驱动（ModbusPro 恒注册、读写必可达），而非不存在的 "Device1"——
        // 否则漏选目标设备的直接地址控件会挂到无驱动的虚拟设备上死轮询、永远读不到值且无提示。
        var defaultDeviceId = _project?.Devices.FirstOrDefault()?.Id ?? LocalMemory.DeviceId;
        var resolved = new List<Tag>();
        var seenDirectKeys = new HashSet<string>(); // "address|devicemark" 防重复

        // 先把 (address, deviceId) 复合元数据整理成：address → 各设备的 (deviceKey, 最优 dataType)。
        // deviceKey 为 deviceId 的归一化（null/空 → "" 代表默认设备，与 GetBindingKey 中
        // IsNullOrEmpty→纯地址一致）。同一设备下若有多个控件绑同一地址，优先保留"非 null"的
        // DirectDataType（而非先到先得），否则一个 DirectDataType 为 null 的显示控件会把虚拟 Tag
        // 默认成 Int16，导致位区地址（X/Y/M，ModbusPro 驱动仅 Bool 可读）轮询读回失败返回 Bad，
        // UI 在写入抑制窗口过期后自复位。
        var directByAddress = new Dictionary<string, Dictionary<string, DataType?>>();
        if (directAddressMeta != null)
        {
            foreach (var m in directAddressMeta)
            {
                if (string.IsNullOrEmpty(m.Address)) continue;
                var deviceKey = string.IsNullOrEmpty(m.DeviceId) ? "" : m.DeviceId;
                if (!directByAddress.TryGetValue(m.Address, out var devMap))
                    directByAddress[m.Address] = devMap = new Dictionary<string, DataType?>();
                if (m.DataType != null)
                {
                    // 显式类型优先于已有 null 占位
                    if (!devMap.TryGetValue(deviceKey, out var existing) || existing == null)
                        devMap[deviceKey] = m.DataType;
                }
                else if (!devMap.ContainsKey(deviceKey))
                {
                    devMap[deviceKey] = null; // 先占位，稍后可能被显式类型覆盖
                }
            }
        }

        foreach (var name in visibleNames)
        {
            if (string.IsNullOrEmpty(name)) continue;

            if (tagMap.TryGetValue(name, out var existingTag))
            {
                resolved.Add(existingTag);
                continue;
            }

            // 未在变量表中匹配 → 虚拟 Tag（直接 PLC 地址模式）
            if (directByAddress.TryGetValue(name, out var deviceList) && deviceList.Count > 0)
            {
                // 每个 (address, deviceId) 组合各生成一份虚拟 Tag
                foreach (var (deviceKey, dataType) in deviceList)
                {
                    var actualDeviceId = string.IsNullOrEmpty(deviceKey) ? defaultDeviceId : deviceKey;
                    // 与 GetBindingKey() 对齐：仅当显式指定 DirectDeviceId 时才加前缀
                    var tagName = string.IsNullOrEmpty(deviceKey) ? name : $"{deviceKey}|{name}";
                    if (!seenDirectKeys.Add(tagName)) continue;

                    var resolvedType = dataType ?? DefaultDataTypeForAddress(name);
                    resolved.Add(new Tag
                    {
                        Name = tagName,
                        Address = name,
                        DataType = resolvedType,
                        DeviceId = actualDeviceId,
                        Scan = ScanClass.Normal
                    });
                }
            }
            else
            {
                // 没有任何元数据时退化为默认设备单份虚拟 Tag（旧行为）
                var tagName = name;
                if (!seenDirectKeys.Add(tagName)) continue;
                var fallbackType = DefaultDataTypeForAddress(name);
                resolved.Add(new Tag
                {
                    Name = tagName,
                    Address = name,
                    DataType = fallbackType,
                    DeviceId = defaultDeviceId,
                    Scan = ScanClass.Normal
                });
            }
        }

        return resolved;
    }

    /// <summary>
    /// 直接地址模式未声明 DirectDataType 时虚拟 Tag 的默认数据类型。
    /// 位区地址（X/Y/M 前缀）用 Bool，其余（D 字区、Siemens DBW 等）用 Int16。
    /// 原因：ModbusPro 本地驱动对位区（X/Y/M）仅 Bool 能正确读取（ReadBoolValue），
    /// Int16/数值类型读位区返回 null → Bad；若画面上所有绑该地址的控件都未设 DirectDataType，
    /// 位区默认 Bool 可避免轮询读回失败导致 UI 自复位。
    /// </summary>
    private static DataType DefaultDataTypeForAddress(string address)
        => AddressParser.IsBitArea(address) ? DataType.Bool : DataType.Int16;

    // ─── 触摸事件 ───

    private void Window_TouchDown(object? sender, TouchEventArgs e)
    {
        _auth.Touch(); // 重置会话超时
        _kiosk?.Touch(); // 重置屏保计时
        var pt = e.GetTouchPoint(this).Position;

        // 浮动小键盘/就地编辑区域内的触摸必须原样放行：在此设 Handled=true 会取消 WPF 的
        // touch→mouse 提升，导致键盘按钮的 Click 永远不触发（键盘改成浮动后会盖在画面上，
        // 触点落在画面控件矩形内，HitTestWidget 会误命中并吞掉事件）。
        if (IsPointOverKeypad(pt) || _editingWidget != null) return;

        var hit = HitTestWidget(pt);
        if (hit != null)
        {
            e.Handled = true;
        }
    }

    private void Window_TouchMove(object? sender, TouchEventArgs e)
    {
        _auth.Touch();
        _kiosk?.Touch();
        // Touch drag for sliders, etc.
        e.Handled = true;
    }

    private void Window_ManipulationStarting(object? sender, ManipulationStartingEventArgs e)
    {
        _auth.Touch();
        _kiosk?.Touch();
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.All;
        e.Handled = true;
    }

    /// <summary>触摸命中检测：先上层 → 中层 → 底层（三层均可交互）</summary>
    private Widget? HitTestWidget(Point pt)
    {
        // 上层优先
        if (_currentTopScreen != null)
        {
            for (int i = _currentTopScreen.Widgets.Count - 1; i >= 0; i--)
            {
                var w = _currentTopScreen.Widgets[i];
                if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                    pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                    return w;
            }
        }

        // 中层次之
        for (int i = _currentMainScreen.Widgets.Count - 1; i >= 0; i--)
        {
            var w = _currentMainScreen.Widgets[i];
            if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                return w;
        }

        // 底层最后
        if (_currentBottomScreen != null)
        {
            for (int i = _currentBottomScreen.Widgets.Count - 1; i >= 0; i--)
            {
                var w = _currentBottomScreen.Widgets[i];
                if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                    pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                    return w;
            }
        }

        return null;
    }

    // ─── 画布软键盘（ScreenKeyboardWidget）按键处理 ───

    /// <summary>处理画布软键盘按键点击：追加字符 / 退格 / 回车 / 大小写切换 / 正负号</summary>
    private void HandleScreenKeyboardKey(string key, ScreenKeyboardWidget skw)
    {
        if (_activeInput == null || !skw.IsEnabled) return;

        switch (key)
        {
            case ScreenKeyboardLogic.Backspace: // 退格
                _activeInput.Text = ScreenKeyboardLogic.BackspaceText(_activeInput.Text);
                break;

            case ScreenKeyboardLogic.Enter: // 回车确认：触发当前输入框失焦写回
                _activeInput.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                break;

            case ScreenKeyboardLogic.Shift: // 大小写切换
                _keyboardShift = !_keyboardShift;
                break;

            case ScreenKeyboardLogic.ToggleSign: // 正负号切换（数字键盘）
                _activeInput.Text = ScreenKeyboardLogic.ToggleSignText(_activeInput.Text);
                break;

            default: // 普通字符追加
                if (!ScreenKeyboardLogic.IsNumericKeyAllowed(key, skw.IsNumeric))
                    return; // 数字键盘仅允许数字/小数点/符号
                var text = ScreenKeyboardLogic.ApplyCase(key, !skw.IsNumeric && _keyboardShift);
                _activeInput.Text += text;
                _activeInput.CaretIndex = _activeInput.Text.Length;
                break;
        }
    }

    // ─── 软键盘事件 ───

    private void NumKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            _keyboardBuffer += btn.Content.ToString();
            KeyboardInput.Text = _keyboardBuffer;
            if (_activeInput != null)
                _activeInput.Text = _keyboardBuffer;
        }
    }

    private void DelKey_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboardBuffer.Length > 0)
            _keyboardBuffer = _keyboardBuffer[..^1];
        KeyboardInput.Text = _keyboardBuffer;
        if (_activeInput != null)
            _activeInput.Text = _keyboardBuffer;
    }

    private void ClrKey_Click(object sender, RoutedEventArgs e)
    {
        _keyboardBuffer = "";
        KeyboardInput.Text = "";
        if (_activeInput != null) _activeInput.Text = "";
    }

    private void EnterKey_Click(object sender, RoutedEventArgs e)
    {
        KeyboardOverlay.Visibility = Visibility.Collapsed;
        _activeInput = null;
    }

    private void ShowKeyboard(TextBox input)
    {
        _activeInput = input;
        _keyboardBuffer = input.Text;
        KeyboardInput.Text = _keyboardBuffer;
        KeyboardOverlay.Visibility = Visibility.Visible;
    }

    // ─── 数字小键盘（威纶通 EBPro 风格：浮动跟随 + 全选覆盖/插入编辑 + 外接键鼠直通）───

    /// <summary>
    /// 弹出数字小键盘：以当前缓存值初始化并进入"全选覆盖"态，面板浮动到触发控件附近。
    /// 弹出即整段选中，用户无需先按 CLR 清零；手动点击预览框或按 ←/→ 后转入插入/追加模式。
    /// </summary>
    private void ShowNumericKeypad(NumericWidget w, FrameworkElement owner)
    {
        CloseNumericInput(); // 收掉上一次的键盘/就地编辑（未提交的内容随之丢弃）

        _numericWidget = w;
        _numericOwner = owner;

        // 初始值按控件小数位格式化，与画面显示保持一致
        var initVal = RawValue.ToDouble(_cache.Get(w.GetBindingKey() ?? "").Raw);
        _numEditor.Reset(initVal.ToString($"F{w.Decimals}", CultureInfo.InvariantCulture));
        SyncNumericInput();

        KeypadTitleText.Text = string.IsNullOrEmpty(w.Unit)
            ? "数值输入"
            : $"数值输入（{w.Unit}）";

        _keypadUserMoved = false;
        _keypadDragging = false;
        NumericKeypadOverlay.Visibility = Visibility.Visible;
        PositionKeypadNear(owner);

        // 预览框抢焦点，便于外接键盘直接输入；窗口层 PreviewKeyDown 兜底捕获其余按键
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (NumericKeypadOverlay.Visibility == Visibility.Visible)
                NumericInput.Focus();
        }), DispatcherPriority.Input);
    }

    // ─── 按键处理：统一驱动 NumericKeypadEditor ───

    private void NumPadKey_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        if (sender is Button b && b.Content is string s)
        {
            _numEditor.Input(s);
            SyncNumericInput();
        }
    }

    private void NumPadDot_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Input("."); // 小数点唯一性由编辑器保证
        SyncNumericInput();
    }

    private void NumPadSign_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.ToggleSign();
        SyncNumericInput();
    }

    private void NumPadDel_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Backspace();
        SyncNumericInput();
    }

    private void NumPadClr_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Clear();
        SyncNumericInput();
    }

    private void NumPadLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.MoveCaret(-1);
        SyncNumericInput();
    }

    private void NumPadRight_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.MoveCaret(1);
        SyncNumericInput();
    }

    private void NumPadCancel_Click(object sender, RoutedEventArgs e) => CloseNumericKeypad();

    private void NumPadOk_Click(object sender, RoutedEventArgs e)
    {
        var w = _numericWidget;
        if (w != null)
        {
            if (_numEditor.TryGetValue(out var val))
                WriteNumericValue(w, val);
            else
                StatusMessageText.Text = "数值无效，未写入";
        }
        CloseNumericKeypad();
    }

    /// <summary>确认写入：Clamp 到控件量程后按"直接地址/变量"两条路径下发（内部 Task.Run 后台写）。</summary>
    private void WriteNumericValue(NumericWidget w, double val)
    {
        var bindingKey = w.GetBindingKey();
        if (string.IsNullOrEmpty(bindingKey)) return;

        val = Math.Clamp(val, w.Min, w.Max);
        var deviceId = ResolveDeviceId(w);
        // 直接地址模式默认 DataType 需与读取侧虚拟 Tag 默认(Int16)对齐，避免字节错位
        var dataType = w.DirectDataType ?? DataType.Int16;
        var rawAddr = w.DataSource == DataSourceType.DirectAddress ? w.DirectAddress : null;
        PerformWrite(bindingKey, val, dataType, deviceId, rawAddr);
    }

    /// <summary>收起小键盘并复位状态（不写入）。</summary>
    private void CloseNumericKeypad()
    {
        NumericKeypadOverlay.Visibility = Visibility.Collapsed;
        _numericWidget = null;
        _numericOwner = null;
        _keypadUserMoved = false;
        _keypadDragging = false;
        _numEditor.Reset("0");
    }

    /// <summary>收起小键盘与就地编辑框（不提交）。画面重建/导航前调用，避免状态残留。</summary>
    private void CloseNumericInput()
    {
        CloseInlineEditor(false);
        CloseNumericKeypad();
    }

    /// <summary>把编辑器状态刷到预览框（文本 + 选区/插入符）。</summary>
    private void SyncNumericInput()
    {
        _syncingNumericInput = true;
        try
        {
            if (NumericInput.Text != _numEditor.Text)
                NumericInput.Text = _numEditor.Text;
            NumericInput.Select(_numEditor.SelectionStart, _numEditor.SelectionLength);
        }
        finally
        {
            _syncingNumericInput = false;
        }
    }

    /// <summary>
    /// 用户在预览框点击/拖选：把选区或插入符位置同步回编辑器，从覆盖态转入插入模式。
    /// 程序同步（SyncNumericInput）触发的该事件被抑制，避免回写死循环。
    /// </summary>
    private void NumericInput_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingNumericInput || _numericWidget == null) return;
        if (NumericInput.SelectionLength > 0)
            _numEditor.SetSelection(NumericInput.SelectionStart, NumericInput.SelectionLength);
        else
            _numEditor.SetCaret(NumericInput.SelectionStart);
    }

    // ─── 浮动定位与拖动 ───

    /// <summary>把小键盘浮动到触发控件附近：下方优先 → 上方翻转 → 边界夹取。</summary>
    private void PositionKeypadNear(FrameworkElement owner)
    {
        try
        {
            // TransformToVisual 自动处理画面缩放与 ScrollViewer 滚动，无需关心 ScreenHost 变换
            var origin = owner.TransformToVisual(this).Transform(new Point(0, 0));
            var kh = NumericKeypadOverlay.Height;
            var hostH = FloatingKeypadHost.ActualHeight;

            var left = origin.X;
            var top = origin.Y + owner.ActualHeight + 4;   // 默认：控件正下方
            if (top + kh > hostH - 8)                       // 下方空间不足 → 翻到控件上方
                top = origin.Y - kh - 4;
            if (top < 8)                                    // 上下都放不下 → 贴底，再由夹取修正
                top = hostH - kh - 8;

            SetKeypadPosition(left, top);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "[Keypad] 定位到触发控件附近失败，回退到窗口中央");
            CenterKeypad();
        }
    }

    private void CenterKeypad() => SetKeypadPosition(
        (FloatingKeypadHost.ActualWidth - NumericKeypadOverlay.Width) / 2,
        (FloatingKeypadHost.ActualHeight - NumericKeypadOverlay.Height) / 2);

    private void SetKeypadPosition(double left, double top)
    {
        var kw = NumericKeypadOverlay.Width;
        var kh = NumericKeypadOverlay.Height;
        var maxLeft = Math.Max(8, FloatingKeypadHost.ActualWidth - kw - 8);
        var maxTop = Math.Max(8, FloatingKeypadHost.ActualHeight - kh - 8);
        Canvas.SetLeft(NumericKeypadOverlay, Math.Clamp(left, 8, maxLeft));
        Canvas.SetTop(NumericKeypadOverlay, Math.Clamp(top, 8, maxTop));
    }

    /// <summary>窗口尺寸变化：未手动拖动过则重新跟随控件，否则仅夹取回可视区。</summary>
    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (NumericKeypadOverlay.Visibility != Visibility.Visible) return;
        if (!_keypadUserMoved && _numericOwner != null)
            PositionKeypadNear(_numericOwner);
        else
            SetKeypadPosition(Canvas.GetLeft(NumericKeypadOverlay), Canvas.GetTop(NumericKeypadOverlay));
    }

    private void KeypadTitleBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _keypadDragging = true;
        _keypadDragStart = e.GetPosition(FloatingKeypadHost);
        _keypadOriginX = Canvas.GetLeft(NumericKeypadOverlay);
        _keypadOriginY = Canvas.GetTop(NumericKeypadOverlay);
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_keypadDragging) return;
        var p = e.GetPosition(FloatingKeypadHost);
        _keypadUserMoved = true; // 手动拖动后本次不再自动重定位
        SetKeypadPosition(_keypadOriginX + (p.X - _keypadDragStart.X),
                          _keypadOriginY + (p.Y - _keypadDragStart.Y));
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_keypadDragging) return;
        _keypadDragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        _keypadDragging = true;
        _keypadDragStart = e.GetTouchPoint(FloatingKeypadHost).Position;
        _keypadOriginX = Canvas.GetLeft(NumericKeypadOverlay);
        _keypadOriginY = Canvas.GetTop(NumericKeypadOverlay);
        ((UIElement)sender).CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_keypadDragging) return;
        var p = e.GetTouchPoint(FloatingKeypadHost).Position;
        _keypadUserMoved = true;
        SetKeypadPosition(_keypadOriginX + (p.X - _keypadDragStart.X),
                          _keypadOriginY + (p.Y - _keypadDragStart.Y));
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_keypadDragging) return;
        _keypadDragging = false;
        ((UIElement)sender).ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    // ─── 外接键盘 / 鼠标：就地编辑 ───

    /// <summary>
    /// 收起浮动小键盘，转为在数值控件上就地编辑（外接键鼠直通）。
    /// 编辑器状态（含全选/光标）原样迁移到就地编辑框，因此首次物理按键仍是"覆盖整段"。
    /// </summary>
    private void SwitchToInlineEditing(Action<NumericKeypadEditor>? apply)
    {
        var w = _numericWidget;
        var owner = _numericOwner;
        if (w == null || owner == null) return;

        apply?.Invoke(_numEditor);
        NumericKeypadOverlay.Visibility = Visibility.Collapsed;

        var tb = new TextBox
        {
            Text = _numEditor.Text,
            FontSize = 16, // 与 ScreenRenderer.RenderNumeric 保持一致
            FontFamily = string.IsNullOrEmpty(w.FontFamily)
                ? FontFamily
                : new System.Windows.Media.FontFamily(w.FontFamily),
            FontWeight = w.FontWeight switch { WidgetFontWeight.Bold => FontWeights.Bold, _ => FontWeights.Normal },
            FontStyle = w.FontStyle switch { WidgetFontStyle.Italic => FontStyles.Italic, _ => FontStyles.Normal },
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            MaxLength = NumericKeypadEditor.MaxLength,
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Center
            },
            VerticalContentAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            }
        };
        InputMethod.SetIsInputMethodEnabled(tb, false); // 禁用 IME，避免中文输入法干扰数字输入
        tb.PreviewTextInput += InlineEditor_PreviewTextInput;
        tb.TextChanged += InlineEditor_TextChanged;
        tb.LostFocus += InlineEditor_LostFocus;

        // 就地编辑框挂在 ScreenHost（Canvas，坐标=控件坐标）上，随画面滚动自动跟随
        var host = new Border
        {
            Width = w.Width,
            Height = w.Height,
            Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor ?? new ColorArgb(255, 255, 255, 255))),
            BorderBrush = new SolidColorBrush(ToMediaColor(w.BorderBrush ?? new ColorArgb(255, 200, 200, 200))),
            BorderThickness = new Thickness(w.BorderThickness),
            CornerRadius = new CornerRadius(w.BorderRadius),
            Child = tb
        };
        Canvas.SetLeft(host, w.X);
        Canvas.SetTop(host, w.Y);
        Panel.SetZIndex(host, 9999);
        ScreenHost.Children.Add(host);

        _inlineHost = host;
        _inlineEditor = tb;
        _editingWidget = w;
        _editingOwner = owner;
        owner.Visibility = Visibility.Hidden; // 隐藏原控件，视觉上就是"控件本身在编辑"

        // 面板态字段必须清空：就地编辑期间由 _editingWidget 独占该控件，
        // 否则 _numericWidget 残留会让 UpdateDisplayValues 长期跳过这个控件的刷新。
        _numericWidget = null;
        _numericOwner = null;

        if (_numEditor.SelectAll)
            tb.SelectAll();
        else
            tb.CaretIndex = Math.Min(_numEditor.CaretIndex, tb.Text.Length);

        UpdateInlineValidity();

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_inlineEditor, tb)) tb.Focus();
        }), DispatcherPriority.Input);
    }

    /// <summary>就地编辑只允许数字、小数点、负号，其余字符直接拦截。</summary>
    private void InlineEditor_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var ch in e.Text)
        {
            if (!char.IsDigit(ch) && ch != '.' && ch != '-')
            {
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>实时校验：非法文本或超出 Min/Max 时标红。</summary>
    private void InlineEditor_TextChanged(object sender, TextChangedEventArgs e)
        => UpdateInlineValidity();

    private void UpdateInlineValidity()
    {
        if (_inlineEditor == null || _editingWidget == null) return;
        var w = _editingWidget;
        var invalid = !TryParseNumericText(_inlineEditor.Text, out var val) || val < w.Min || val > w.Max;
        _inlineEditor.Foreground = new SolidColorBrush(invalid ? ResolveDangerColor() : ToMediaColor(w.FontColor));
    }

    private void InlineEditor_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_inlineCommitting) return;
        CloseInlineEditor(true); // 失焦视为确认（Enter 或点到别处）
    }

    /// <summary>结束就地编辑：commit=true 时写 PLC；随后恢复原控件显示。</summary>
    private void CloseInlineEditor(bool commit)
    {
        var w = _editingWidget;
        var tb = _inlineEditor;
        var host = _inlineHost;
        if (w == null || tb == null || host == null) return;

        _inlineCommitting = true;
        try
        {
            if (commit && TryParseNumericText(tb.Text, out var val))
                WriteNumericValue(w, val);

            ScreenHost.Children.Remove(host);
            tb.PreviewTextInput -= InlineEditor_PreviewTextInput;
            tb.TextChanged -= InlineEditor_TextChanged;
            tb.LostFocus -= InlineEditor_LostFocus;
        }
        finally
        {
            _inlineCommitting = false;
            if (_editingOwner != null)
                _editingOwner.Visibility = Visibility.Visible;
            _editingWidget = null;
            _editingOwner = null;
            _inlineEditor = null;
            _inlineHost = null;
        }
    }

    private static bool TryParseNumericText(string? text, out double value)
    {
        value = 0;
        var s = (text ?? "").Trim();
        if (s.Length == 0 || s is "-" or "." or "-.") return false;
        if (s.EndsWith('.')) s = s[..^1]; // "12." 视为 12
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private Color ResolveDangerColor()
    {
        if (TryFindResource("ThemeDangerColor") is SolidColorBrush brush) return brush.Color;
        if (TryFindResource("ThemeDangerColor") is Color c) return c;
        return Colors.Red;
    }

    // ─── 物理键盘接管 ───

    /// <summary>
    /// 窗口级隧道按键：小键盘打开时接管外接键盘 —— Enter 提交、Esc 放弃、
    /// 其余可编辑键（数字/小数点/负号/退格/方向键）收起面板并转为控件内就地编辑。
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (NumericKeypadOverlay.Visibility == Visibility.Visible && _numericWidget != null && _numericOwner != null)
        {
            e.Handled = HandleKeypadPhysicalKey(e.Key);
            return;
        }

        // 就地编辑中：Enter 提交、Esc 放弃，其余按键放行给编辑框
        if (_inlineEditor != null && _editingWidget != null)
        {
            if (e.Key == Key.Enter)
            {
                CloseInlineEditor(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseInlineEditor(false);
                e.Handled = true;
            }
        }
    }

    /// <returns>true 表示该按键已被消费（阻止继续路由）。</returns>
    private bool HandleKeypadPhysicalKey(Key key)
    {
        // 系统级组合键（Ctrl/Alt/Win + X）不拦截
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            if (key == Key.A) // Ctrl+A 全选
            {
                _numEditor.SelectAllRange();
                SyncNumericInput();
                return true;
            }
            return false;
        }

        switch (key)
        {
            case Key.Enter:
                NumPadOk_Click(this, new RoutedEventArgs());
                return true;
            case Key.Escape:
                CloseNumericKeypad();
                return true;
            case Key.Back:
                SwitchToInlineEditing(ed => ed.Backspace());
                return true;
            case Key.Delete:
                SwitchToInlineEditing(ed => ed.Delete());
                return true;
            case Key.Left:
                SwitchToInlineEditing(ed => ed.MoveCaret(-1));
                return true;
            case Key.Right:
                SwitchToInlineEditing(ed => ed.MoveCaret(1));
                return true;
            case Key.Home:
                SwitchToInlineEditing(ed => ed.SetCaret(0));
                return true;
            case Key.End:
                SwitchToInlineEditing(ed => ed.SetCaret(ed.Text.Length));
                return true;
            default:
                var token = KeyToNumericToken(key);
                if (token == null) return true; // 其余按键一律吞掉，避免焦点漂移
                SwitchToInlineEditing(ed => ed.Input(token));
                return true;
        }
    }

    private static string? KeyToNumericToken(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(CultureInfo.InvariantCulture),
        >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(CultureInfo.InvariantCulture),
        Key.OemPeriod or Key.Decimal => ".",
        Key.OemMinus or Key.Subtract => "-",
        _ => null
    };

    /// <summary>触点是否落在浮动小键盘矩形内（用于窗口级触摸事件的短路守卫）。</summary>
    private bool IsPointOverKeypad(Point ptWindow)
    {
        if (NumericKeypadOverlay.Visibility != Visibility.Visible) return false;
        var left = Canvas.GetLeft(NumericKeypadOverlay);
        var top = Canvas.GetTop(NumericKeypadOverlay);
        return ptWindow.X >= left && ptWindow.X <= left + NumericKeypadOverlay.Width
            && ptWindow.Y >= top && ptWindow.Y <= top + NumericKeypadOverlay.Height;
    }

    // ─── 窗口事件 ───

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true; // Kiosk mode: prevent Alt+F4
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.SwitchTheme();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        // TODO: 正式发布时恢复权限检查
        var result = MessageBox.Show("确认退出运行系统?", "HMI Runtime",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            Audit("Exit", "Runtime shutdown");

            // 触发 OnProjectUnload 全局脚本
            _ = _scriptExecutor.ExecuteGlobalTriggerAsync(ScriptTriggerType.OnProjectUnload);

            _auth.Logout();
            _scriptScheduler.StopAll();
            _scriptExecutor.Stop();
            _uiTimer.Stop();
            _animTimer.Stop();
            _engine.Stop();
            StopShModbusPro();
            // 退出时只保存方案文件（.hproj），不再把运行时数据（modbuspro.dat/delta / runtime.db）
            // 回写打包进 .hproj 单文件。数据按方案隔离存放在 Data\RuntimeData\<方案名>\，
            // 替换方案文件不丢数据；迁移整目录即迁移全部。
            // 保存方案走 SaveAsync（内部临时文件 + 原子替换，不会出现"界面卡死"假象）。
            KickOffRepackageAndShutdown();
        }
    }

    /// <summary>
    /// 退出最后一步：后台保存方案文件（仅写 .hproj，不含运行时数据），然后立即关闭窗口。
    /// 保存经 SaveAsync 在独立线程执行，不阻塞 UI；极端情况（关机/杀进程）会留下 .tmp，下次启动可识别提示。
    /// </summary>
    private void KickOffRepackageAndShutdown()
    {
        if (_project == null || string.IsNullOrEmpty(_projectSourcePath))
        {
            Application.Current.Shutdown();
            return;
        }
        if (!_projectSourcePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
        {
            Application.Current.Shutdown();
            return;
        }

        // 捕获快照，避免后台任务持有 UI 引用
        var project = _project;
        var targetPath = _projectSourcePath;

        _ = Task.Run(async () =>
        {
            try
            {
                await _projectService.SaveAsync(project, targetPath)
                    .ConfigureAwait(false);
                System.Diagnostics.Debug.WriteLine($"[ProjectSave] 方案已保存: {targetPath}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ProjectSave] 方案保存失败: {ex.Message}");
                System.IO.File.WriteAllText(
                    targetPath + ".writefail.log",
                    $"[{DateTime.Now}] SaveAsync 失败: {ex.Message}\n{ex.StackTrace}");
            }
        });

        // 立即退出，不等保存
        Application.Current.Shutdown();
    }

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

    private SimValuePanel? _simPanel;
    private KioskLockService? _kiosk;

    /// <summary>安装 Kiosk 锁定（如果工程设置启用）</summary>
    private void InstallKioskIfNeeded()
    {
        if (_project?.Runtime.KioskMode == true)
        {
            _kiosk = new KioskLockService(_auth, _project.Runtime);
            _kiosk.InstallHook();
        }
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        if (_auth.IsLoggedIn)
        {
            // 已登录 → 登出
            _auth.Logout();
            return;
        }

        var loginDlg = new Dialogs.LoginDialog(_auth) { Owner = this };
        loginDlg.ShowDialog();
    }

    private void SimBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_simPanel == null || !_simPanel.IsVisible)
        {
            _simPanel = new SimValuePanel { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            _simPanel.Closed += (_, _) => _simPanel = null;
            _simPanel.Show();
        }
        else
        {
            _simPanel.Close();
        }
    }

    private void LogBtn_Click(object sender, RoutedEventArgs e)
    {
        var logViewer = new LogViewer { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        logViewer.ShowDialog();
    }

    private void SystemConsole_Click(object sender, RoutedEventArgs e)
    {
        // 权限校验：需登录且具备 SystemConfig 权限
        if (!_auth.HasPermission(Permission.SystemConfig))
        {
            MessageBox.Show("无系统配置权限，请使用管理员账号登录后重试。", "系统控制台",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_project == null)
        {
            MessageBox.Show("当前未加载工程。", "系统控制台", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var console = new SystemConsoleWindow(_project, _dm, _projectService, _projectSourcePath)
        {
            Owner = this,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        console.ShowDialog();
    }

    private void PerfBtn_Click(object sender, RoutedEventArgs e)
    {
        var panel = new PerfPanel(_perf) { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        panel.ShowDialog();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        _kiosk?.Touch();
        if (e.Key == Key.Escape)
            Exit_Click(sender, e);
    }
}
