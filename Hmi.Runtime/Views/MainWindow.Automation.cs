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

    /// <summary>供截图使用的画面宿主元素（ScreenHost Canvas）。</summary>
    internal System.Windows.FrameworkElement AutomationScreenHostElement => ScreenHost;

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
}
