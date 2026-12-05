using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;

namespace Hmi.Runtime.Views;

/// <summary>
/// 运行端自动化门面。**只新增成员，不修改任何现有代码**——
/// private 成员在同一 partial 类的其它文件里可见，因此这里可以做「读/写转发」，
/// 让外部 agent 走与 UI 完全相同的路径（含写入抑制窗口、画面重建、脚本钩子）。
/// </summary>
public partial class MainWindow
{
    /// <summary>自动化打开弹窗的结果（MCP 需要区分"这次打开"与"本来就开着"）。</summary>
    internal readonly record struct AutomationPopupOpenResult(bool Ok, bool AlreadyOpen, string? Error,
        string? ScreenId = null, string? ScreenName = null);

    // ─── 只读 ───

    /// <summary>当前主画面 Id（无画面时为 null）。</summary>
    internal string? AutomationCurrentScreenId => _currentMainScreen?.Id;

    /// <summary>当前主画面名称。</summary>
    internal string? AutomationCurrentScreenName => _currentMainScreen?.Name;

    /// <summary>当前扫描组里的变量数量。</summary>
    internal int AutomationScanGroupTagCount => _engine.TagCount;

    /// <summary>画面导航（复用私有 NavigateTo：含分层解析、重建扫描组、脚本钩子），返回是否切换成功。
    /// promptLogin=false：自动化路径被画面安全级别拦下时只拒绝+提示，绝不弹模态登录框
    /// （模态框会阻塞宿主 OnUi 编组，把调用方卡死——实测踩过）。</summary>
    internal bool AutomationNavigateTo(string screenId) => NavigateTo(screenId, promptLogin: false);

    /// <summary>
    /// 按 Id / 名称 / 编号解析画面。
    /// </summary>
    /// <remarks>
    /// 复用 <c>ProjectProjection.ResolveScreen</c>：与 Studio 侧、离线侧同一套规则与报错文案
    /// （异常消息里带可用画面清单），免得 agent 在不同上下文里学两种寻址方式。
    /// 原先运行端的 navigate 只认 Id，而 Id 是 <c>s1</c> / GUID 这种，agent 根本无从得知。
    /// </remarks>
    /// <exception cref="InvalidOperationException">工程未加载，或找不到该画面。</exception>
    internal Screen AutomationResolveScreen(string key)
        => Hmi.Automation.ProjectProjection.ResolveScreen(
            _project ?? throw new InvalidOperationException("运行端尚未加载工程"), key);

    /// <summary>工程全部画面（供远程导航时发现目标）。</summary>
    internal IReadOnlyList<Screen> AutomationScreens()
        => _project?.Screens ?? (IReadOnlyList<Screen>)Array.Empty<Screen>();

    internal void AutomationShowTopScreen(string? screenId) => ShowTopScreen(screenId);
    internal void AutomationHideTopScreen() => HideTopScreen();

    // ─── 弹窗（MCP / 脚本）───

    /// <summary>
    /// 打开弹窗：把画面以浮动窗口弹出（居中、可带遮罩），与画面上的「弹出窗口」元件同一条路径。
    /// </summary>
    /// <remarks>
    /// 自动化没有触发元件，因此固定用居中定位；`AlignToObject` 只对手点元件有意义。
    /// 画面安全级别与 `navigate` 同口径：不足时拒绝并提示登录（绝不弹模态登录框，那会卡死 MCP 调用）。
    /// </remarks>
    internal AutomationPopupOpenResult AutomationOpenPopup(string screenKey, double width, double height,
        bool modal, int autoCloseSeconds, string? title)
    {
        if (_project == null)
            return new AutomationPopupOpenResult(false, false, "运行端尚未加载工程");

        Screen target;
        try
        {
            target = AutomationResolveScreen(screenKey);
        }
        catch (InvalidOperationException ex)
        {
            return new AutomationPopupOpenResult(false, false, ex.Message);
        }

        // 幂等：同画面的弹窗已开着就直接算成功（alreadyOpen），避免 agent 循环调用把窗口堆成山
        if (FindOpenPopupByScreen(target.Id) != null)
            return new AutomationPopupOpenResult(true, true, null, target.Id, target.Name);

        if (target.MinSecurityLevel > 0 && !_auth.HasSecurityLevel(target.MinSecurityLevel))
        {
            return new AutomationPopupOpenResult(false, false,
                $"打开被拒绝：画面 [{target.Name}] 需要安全级别 {target.MinSecurityLevel}" +
                $"（当前 {_auth.CurrentUser?.SecurityLevel ?? 0}）。先用 login 登录更高级别账号后重试",
                target.Id, target.Name);
        }

        var widget = Hmi.Automation.PopupAutomation.CreateWidget(
            target, width, height, modal, autoCloseSeconds, title);

        return OpenPopup(widget, trigger: null, fromAutomation: true)
            ? new AutomationPopupOpenResult(true, false, null, target.Id, target.Name)
            : new AutomationPopupOpenResult(false, false,
                $"弹窗打开失败：画面 [{target.Name}]（渲染失败或已被拒绝，详见运行端日志）",
                target.Id, target.Name);
    }

    /// <summary>关闭弹窗：<paramref name="screenKey"/> 为空 = 关闭全部。返回实际关闭数量。</summary>
    internal int AutomationClosePopup(string? screenKey, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(screenKey))
        {
            var count = _popups.Count;
            CloseAllPopups(PopupCloseReason.Automation);
            return count;
        }

        try
        {
            var target = AutomationResolveScreen(screenKey);
            return ClosePopupsByScreen(target.Id, PopupCloseReason.Automation);
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return 0;
        }
    }

    /// <summary>脚本用打开（失败只记日志：脚本里没有返回值通道，异常会把脚本判失败）。</summary>
    internal void AutomationOpenPopupForScript(string screenId)
    {
        var result = AutomationOpenPopup(screenId, 0, 0, modal: true, autoCloseSeconds: 0, title: null);
        if (!result.Ok && !string.IsNullOrEmpty(result.Error))
            Logger.Warn("[Popup] 脚本 OpenPopup 未生效: {Error}", result.Error);
    }

    /// <summary>脚本用关闭（null = 全部）。</summary>
    internal void AutomationClosePopupForScript(string? screenId)
    {
        AutomationClosePopup(screenId, out var error);
        if (!string.IsNullOrEmpty(error))
            Logger.Warn("[Popup] 脚本 ClosePopup 未生效: {Error}", error);
    }

    /// <summary>当前打开的全部弹窗（`list_popups`）。</summary>
    internal IReadOnlyList<(string ScreenId, string ScreenName, string Title, DateTime OpenedAt,
        bool Modal, bool FromAutomation, int AutoCloseSeconds)> AutomationPopupList()
    {
        return _popups.Select(popup =>
        {
            var widget = popup.Source as PopupWindowWidget;
            var screenName = _project?.FindScreen(popup.ScreenId)?.Name ?? "";
            var title = widget == null
                ? screenName
                : _renderer.ResolveWidgetText(widget.Title, widget.TitleKey);
            if (string.IsNullOrWhiteSpace(title)) title = screenName;

            return (popup.ScreenId, screenName, title, popup.OpenedAt,
                widget?.DimBackground ?? false, popup.FromAutomation, widget?.AutoCloseSeconds ?? 0);
        }).ToList();
    }

    /// <summary>TagCache 全量快照（只读）。</summary>
    internal IReadOnlyDictionary<string, TagValue> AutomationSnapshot() => _cache.Snapshot();

    /// <summary>按缓存键读取当前值（变量名，或 deviceId|address 复合键）。</summary>
    internal TagValue? AutomationReadTag(string cacheKey)
        => _cache.Snapshot().TryGetValue(cacheKey, out var value) ? value : null;

    /// <summary>趋势缓冲：某变量的已写入样本数（0 = 从未采到，排查"曲线为空"的第一手段）。</summary>
    internal int AutomationTrendSampleCount(string tag) => _trendBuffer.SampleCount(tag);

    /// <summary>趋势缓冲：某变量的最新样本（未追踪或无样本时 null）。</summary>
    internal TrendSample? AutomationTrendLast(string tag) => _trendBuffer.GetLast(tag);

    /// <summary>趋势缓冲：某变量最近若干个样本（时间正序）。</summary>
    internal IReadOnlyList<TrendSample> AutomationTrendRecent(string tag, int points)
        => _trendBuffer.GetRecent(tag, points);

    /// <summary>该变量是否已被趋势缓冲追踪（未追踪时采样永远不会进来）。</summary>
    internal bool AutomationTrendTracks(string tag) => _trendBuffer.TrackedTags.Contains(tag);

    /// <summary>
    /// 用户填写的变量名 → 缓存键（变量全名）解析；解析不到返回 null。
    /// 与画面上控件用的是同一个解析器（<see cref="ResolveCacheKey"/>），避免 agent 自查时看到另一套结论。
    /// </summary>
    internal string? AutomationResolveCacheKey(string typedName) => ResolveCacheKey(typedName);

    /// <summary>
    /// 读落盘的历史采样（降采样，时间正序）——供 <c>dump_history</c> 让 agent 自查
    /// "曲线看到的"与"库里存的"是否一致。
    /// </summary>
    /// <remarks>
    /// 查库走线程池：Microsoft.Data.Sqlite 的异步 API 实际同步执行，直接在 UI 线程调用会卡住界面。
    /// </remarks>
    internal Task<IReadOnlyList<TrendSample>> AutomationQueryHistoryAsync(
        string cacheKey, DateTime from, DateTime to, int maxPoints)
        => Task.Run(() => _trendBuffer.QueryHistoryDownsampledAsync(cacheKey, from, to, maxPoints));

    /// <summary>设备连接状态。</summary>
    internal IReadOnlyList<(string DeviceId, bool Connected)> AutomationDeviceStates()
        => _project?.Devices.Select(d => (d.Id, _dm.Get(d.Id)?.IsConnected ?? false)).ToList()
           ?? new List<(string DeviceId, bool Connected)>();

    /// <summary>当前活动报警。</summary>
    internal IReadOnlyList<AlarmEvent> AutomationActiveAlarms() => _alarmService.GetActiveAlarms();

    /// <summary>脚本运行状态快照（定义 + 执行指标 + 隔离状态）——供 script_status 工具排查「脚本为什么不跑」。</summary>
    internal IReadOnlyList<ScriptStatusEntry> AutomationScriptStatus()
        => _scriptExecutor.GetMetricsSnapshot();

    /// <summary>
    /// 供截图使用的画面宿主元素：有弹窗或数字键盘可见时返回"画面 + 弹窗层 + 数字键盘层"的合成元素。
    /// </summary>
    /// <remarks>
    /// 弹窗画在独立的 <c>PopupHost</c> 里（不随 ScreenHost 滚动，Z 序也更高），
    /// 只截 ScreenHost 会导致"点了弹窗、截图里却没有弹窗"——验收时会被误判成点击没生效。
    /// 数字键盘同理：它浮在 <c>FloatingKeypadHost</c> 里，不截就看不到"键盘是否弹出"。
    /// 合成用 VisualBrush 复制已渲染的视觉树，尺寸仍是画面设计尺寸（不含标题栏/状态栏）。
    /// </remarks>
    internal System.Windows.FrameworkElement AutomationScreenHostElement
        => _popups.Count == 0 && !_keypad.IsOpen
            ? ScreenHost
            : BuildScreenshotComposite();

    /// <summary>合成截图元素 = 画面 + 弹窗层（<c>PopupHost</c>）+ 数字键盘层（<c>FloatingKeypadHost</c>）。</summary>
    private System.Windows.FrameworkElement BuildScreenshotComposite()
    {
        var width = ScreenHost.Width > 0 ? ScreenHost.Width : _currentMainScreen.Width;
        var height = ScreenHost.Height > 0 ? ScreenHost.Height : _currentMainScreen.Height;

        var grid = new System.Windows.Controls.Grid { Width = width, Height = height };

        grid.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Width = width,
            Height = height,
            Fill = new System.Windows.Media.VisualBrush(ScreenHost)
            {
                Stretch = System.Windows.Media.Stretch.None,
                AlignmentX = System.Windows.Media.AlignmentX.Left,
                AlignmentY = System.Windows.Media.AlignmentY.Top,
            },
        });

        if (PopupHost.ActualWidth > 0 && PopupHost.ActualHeight > 0)
        {
            grid.Children.Add(new System.Windows.Shapes.Rectangle
            {
                Width = PopupHost.ActualWidth,
                Height = PopupHost.ActualHeight,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Top,
                Fill = new System.Windows.Media.VisualBrush(PopupHost)
                {
                    Stretch = System.Windows.Media.Stretch.None,
                    AlignmentX = System.Windows.Media.AlignmentX.Left,
                    AlignmentY = System.Windows.Media.AlignmentY.Top,
                },
            });
        }

        if (_keypad.IsOpen
            && FloatingKeypadHost.ActualWidth > 0 && FloatingKeypadHost.ActualHeight > 0)
        {
            // 键盘宿主不在画面坐标系里（它挂在标题栏下方的根 Grid 上），直接铺满会把键盘整体下移一个标题栏高度。
            // 键盘宿主比画面多出标题栏偏移，所以尺寸要把偏移加回来（否则画面底部/右侧那一条永远画不到键盘），
            // 再用负 Margin 把原点对齐；溢出的顶部由位图自然裁掉。
            var keypadOffset = ScreenHost.TransformToVisual(FloatingKeypadHost)
                .Transform(new System.Windows.Point(0, 0));

            grid.Children.Add(new System.Windows.Shapes.Rectangle
            {
                Width = width + keypadOffset.X,
                Height = height + keypadOffset.Y,
                Margin = new System.Windows.Thickness(-keypadOffset.X, -keypadOffset.Y, 0, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Top,
                Fill = new System.Windows.Media.VisualBrush(FloatingKeypadHost)
                {
                    Stretch = System.Windows.Media.Stretch.None,
                    AlignmentX = System.Windows.Media.AlignmentX.Left,
                    AlignmentY = System.Windows.Media.AlignmentY.Top,
                },
            });
        }

        // 新元素从未布局过，ActualWidth 会是 0（截图会得到 1×1）：先量一遍再交给 RenderTargetBitmap
        grid.Measure(new System.Windows.Size(width, height));
        grid.Arrange(new System.Windows.Rect(0, 0, width, height));
        grid.UpdateLayout();

        return grid;
    }

    // ─── 写入 ───

    /// <summary>工程默认设备（写入未显式指定设备时使用）。</summary>
    internal string AutomationDefaultDeviceId
        => _project?.Devices.FirstOrDefault()?.Id ?? LocalMemory.DeviceId;

    /// <summary>该设备是否为仿真/内存驱动（set_sim_* 只对它们生效，绝不碰真实 PLC）。</summary>
    internal bool AutomationIsSimulated(string deviceId) => _dm.Get(deviceId) is SimDriver;

    /// <summary>认证服务（MCP 用户工具走它做登录/登出/改密/用户清单查询）。</summary>
    internal IAuthService AutomationAuth => _auth;

    /// <summary>用户管理是否启用（工程配置了至少一个用户）。供 runtime_status 与写权限闸门共用口径。</summary>
    internal bool AutomationUserManagementEnabled
        => _project != null && _project.Users.Count > 0;

    /// <summary>
    /// 写入变量（复用私有 PerformWrite：乐观更新 + 抑制窗口 + 后台下发 + 失败回滚）。
    /// MCP 自动化通道有自己的令牌权限（WriteRuntime），不受操作员登录状态约束，
    /// 因此绕过 WriteTag 用户权限检查——否则"没人登录时 agent 无法调试"。
    /// </summary>
    internal void AutomationWrite(string cacheKey, object value, DataType dataType, string deviceId)
        => PerformWrite(cacheKey, value, dataType, deviceId, bypassUserPermission: true);

    /// <summary>
    /// 解析写入用的数据类型：显式指定优先 → 当前扫描组声明 → 工程变量表 → Int16 兜底。
    /// </summary>
    /// <remarks>
    /// 第三级回退是必需的：画面上没有绑定该变量的控件时它不在扫描组里（<c>_tagDataTypeMap</c> 查不到），
    /// 若直接落到 Int16，写一个 Bool 变量就会被按字写，PLC 侧收到的是错值。
    /// </remarks>
    internal DataType AutomationResolveDataType(string cacheKey, string? explicitType)
    {
        if (!string.IsNullOrEmpty(explicitType) && Enum.TryParse<DataType>(explicitType, true, out var parsed))
            return parsed;

        if (_tagDataTypeMap.TryGetValue(cacheKey, out var declared))
            return declared;

        var tag = _project?.AllTags.FirstOrDefault(t => t.FullName == cacheKey);
        return tag?.DataType ?? DataType.Int16;
    }

    /// <summary>确认单个报警（等价于操作员在报警条上点确认）。</summary>
    internal bool AutomationAckAlarm(string alarmId, string operatorName)
        => _alarmService.Ack(alarmId, operatorName);

    /// <summary>
    /// 设置仿真行为：先读当前值，再用同一值重注册。
    /// SimDriver 只暴露 <c>Register(name, initialValue, behavior)</c>（没有独立的 SetBehavior），
    /// 因此换行为必须带着当前值重注册，否则值会被重置为 0。
    /// </summary>
    internal bool AutomationSetSimBehavior(
        string tag, string behavior, IReadOnlyDictionary<string, double>? parameters, out string? error)
    {
        error = null;

        if (_dm.Get(AutomationDefaultDeviceId) is not SimDriver sim)
        {
            error = $"设备 {AutomationDefaultDeviceId} 不是仿真/内存驱动";
            return false;
        }

        // SimDriver.ReadAsync 内部是 Task.FromResult（已同步完成），此处同步等待不会死锁
        var current = sim.ReadAsync(tag, DataType.Double).GetAwaiter().GetResult() ?? 0.0;

        SimBehavior next;
        try
        {
            next = Hmi.Automation.SimBehaviorResolver.Resolve(behavior, parameters, current);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }

        sim.Register(tag, current, next);
        return true;
    }

    // ─── 界面语种（MCP set_language）───

    /// <summary>语种切换结果：MCP 需要区分「成功 / 本来就是这个语种 / 失败」，并回传可用清单。</summary>
    internal readonly record struct AutomationLanguageResult(
        bool Ok, bool Changed, string Language, IReadOnlyList<string> Available, string? Error);

    /// <summary>当前界面语种。</summary>
    internal string AutomationCurrentLanguage => _localizer.CurrentLanguage;

    /// <summary>当前可用语种（内建中英词条 + 工程语言表的合并结果）。</summary>
    internal IReadOnlyList<string> AutomationAvailableLanguages => _localizer.GetLanguages().ToList();

    /// <summary>
    /// 切换界面语种（等价于操作员在状态栏下拉里选一项）。
    /// </summary>
    /// <remarks>
    /// 复用 <see cref="RefreshLocalizedTextsOnLanguageChange"/>：纯文本控件原地改、复杂控件按元素重建、关闭弹窗。
    /// 工具内同步刷新一次，保证调用返回时画面已更新；<c>LanguageChanged</c> 回调还会再刷一次（幂等，代价可忽略）。
    /// 语种只记进内存 <c>RuntimeSettings.LastLanguage</c>，退出时随工程写回 .hproj。
    /// </remarks>
    internal AutomationLanguageResult AutomationSetLanguage(string? language)
    {
        var available = AutomationAvailableLanguages;
        var current = _localizer.CurrentLanguage;

        if (_project == null)
            return new(false, false, current, available, "运行端尚未加载工程（Demo 模式没有词条，无法切换语种）");

        if (available.Count == 0)
            return new(false, false, current, available, "当前没有可用语种");

        if (!LanguageResolver.TryMatch(available, language, out var applied))
            return new(false, false, current, available,
                $"未知语言 \"{language}\"；可用：{string.Join(", ", available)}");

        var changed = !string.Equals(applied, current, StringComparison.Ordinal);
        if (changed)
        {
            _localizer.SetLanguage(applied);
            RefreshLocalizedTextsOnLanguageChange();
            _langSelector?.RefreshList();
            _project.Runtime.LastLanguage = applied;
        }

        return new(true, changed, _localizer.CurrentLanguage, available, null);
    }
}
