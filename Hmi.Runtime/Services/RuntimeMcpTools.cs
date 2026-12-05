using System.ComponentModel;
using System.IO;
using Hmi.Automation;
using Hmi.Core;
using Hmi.Engine;
using ModelContextProtocol.Server;

namespace Hmi.Runtime.Services;

/// <summary>
/// 运行端 MCP 工具。读工具需 <see cref="AutomationPermissions.Read"/>，
/// 写/仿真/确认报警/切换语种需 <see cref="AutomationPermissions.WriteRuntime"/>。
/// </summary>
/// <remarks>
/// 所有写操作都经 <c>MainWindow.AutomationWrite</c> → 私有 <c>PerformWrite</c>，
/// 即与操作员在画面上操作完全相同的一条路（乐观更新、写入抑制窗口、发布给报警/脚本/趋势）。
/// </remarks>
[McpServerToolType]
public sealed class RuntimeMcpTools
{
    private readonly RuntimeAutomationHost _host;

    public RuntimeMcpTools(RuntimeAutomationHost host) => _host = host;

    // ─── 只读 ───

    [McpServerTool, Description("运行端状态：当前画面、扫描变量数、设备连接状态、当前登录用户、用户管理是否启用、活动报警数、标题栏/窗口状态、PID")]
    public string runtime_status() => Guard("runtime_status", null, () => AutomationJson.Serialize(_host.OnUi(() => new
    {
        pid = Environment.ProcessId,
        role = AutomationRoles.Runtime,
        currentScreenId = _host.Window.AutomationCurrentScreenId,
        currentScreenName = _host.Window.AutomationCurrentScreenName,
        scanningTagCount = _host.Window.AutomationScanGroupTagCount,
        devices = _host.Window.AutomationDeviceStates().Select(d => new { d.DeviceId, d.Connected }),
        currentUser = _host.Window.AutomationAuth.CurrentUser is { } user
            ? new { user.Username, user.DisplayName, user.SecurityLevel, Permissions = user.Permissions.ToString() }
            : null,
        userManagementEnabled = _host.Window.AutomationUserManagementEnabled,
        activeAlarms = _host.Window.AutomationActiveAlarms().Count,
        language = _host.Window.AutomationCurrentLanguage,
        availableLanguages = _host.Window.AutomationAvailableLanguages,
        titleBarVisible = _host.Window.AutomationShowTitleBar,
        windowState = _host.Window.AutomationWindowState,
    })));

    [McpServerTool, Description("变量质量位汇总：总数、Good 数、非 Good 变量清单（排障首查：谁在 CommError / Bad）")]
    public string dump_tag_quality() => Guard("dump_tag_quality", null, () => AutomationJson.Serialize(
        TagQualitySummary.Summarize(_host.OnUi(() => _host.Window.AutomationSnapshot()))));

    [McpServerTool, Description("脚本状态：每个脚本的触发器/启用/隔离状态与执行指标（次数/失败/放弃/平均耗时/最近错误）。排查「脚本为什么不跑 / 为什么报错」的第一步")]
    public string script_status() => Guard("script_status", null, () => AutomationJson.Serialize(new
    {
        scripts = _host.OnUi(() => _host.Window.AutomationScriptStatus()).Select(s => new
        {
            id = s.Id,
            name = s.Name,
            trigger = s.TriggerType.ToString(),
            condition = s.TriggerCondition,
            enabled = s.Enabled,
            quarantined = s.Quarantined,
            executions = s.Executions,
            failures = s.Failures,
            abandoned = s.Abandoned,
            avgExecutionMs = Math.Round(s.AvgExecutionMs, 1),
            lastExecutedAtUtc = s.LastExecutedAtUtc,
            lastError = s.LastError,
            lastErrorAtUtc = s.LastErrorAtUtc,
        })
    }));

    [McpServerTool, Description("读取单个变量当前值（变量名，或 deviceId|address 复合键）")]
    public string read_tag([Description("变量缓存键")] string tag) => Guard("read_tag", new { tag }, () =>
    {
        var value = _host.OnUi(() => _host.Window.AutomationReadTag(tag));

        return value == null
            ? AutomationJson.Serialize(new { tag, found = false })
            : AutomationJson.Serialize(new
            {
                tag,
                found = true,
                value = value.Value.Raw?.ToString(),
                quality = value.Value.Quality.ToString(),
                timestamp = value.Value.Timestamp,
            });
    });

    [McpServerTool, Description("读取某变量的趋势缓冲：是否被追踪、采样数、最新样本与尾部样本。排查「趋势曲线为空」的第一步")]
    public string dump_trend(
        [Description("变量名")] string tag,
        [Description("返回的尾部样本条数（默认 20，最大 200）")] int points = 20)
        => Guard("dump_trend", new { tag, points }, () => AutomationJson.Serialize(new
        {
            tag,
            tracked = _host.Window.AutomationTrendTracks(tag),
            sampleCount = _host.Window.AutomationTrendSampleCount(tag),
            last = _host.Window.AutomationTrendLast(tag),
            recent = _host.Window.AutomationTrendRecent(tag, Math.Clamp(points, 1, 200)),
        }));

    [McpServerTool, Description("读取落盘的历史采样（SQL 侧降采样、时间正序）：点数 / 首末点 / 极值 / 查询耗时。排查「历史曲线为空或取值不对」的第一步")]
    public Task<string> dump_history(
        [Description("变量名（写法与画面上一致，通常是「分组.变量名」）")] string tag,
        [Description("起始时间（本地时间，如 2026-09-23 08:00:00）")] string from,
        [Description("结束时间（本地时间，须晚于起始时间）")] string to,
        [Description("最大返回点数（默认 400，上限 2000）")] int maxPoints = 400)
        => GuardAsync("dump_history", new { tag, from, to, maxPoints }, async () =>
        {
            // 可预期的失败返回结构化错误：MCP 宿主会把异常换成通用文案，agent 拿不到"该怎么改"
            if (!DateTimeText.TryParse(from, out var fromTime) || !DateTimeText.TryParse(to, out var toTime))
                return AutomationJson.Serialize(new { ok = false, error = "时间格式无法识别（示例：2026-09-23 08:00:00）", from, to });

            if (toTime <= fromTime)
                return AutomationJson.Serialize(new { ok = false, error = "结束时间必须晚于起始时间", from, to });

            var cacheKey = _host.OnUi(() => _host.Window.AutomationResolveCacheKey(tag));
            if (cacheKey == null)
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    tag,
                    resolved = false,
                    error = "变量未被识别（写法需与其它控件一致，通常是「分组.变量名」）",
                });

            var limit = Math.Clamp(maxPoints, 1, 2000);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var samples = await _host.Window.AutomationQueryHistoryAsync(cacheKey, fromTime, toTime, limit);
            stopwatch.Stop();

            var tail = samples.Count <= 50 ? samples : samples.Skip(samples.Count - 50).ToList();

            return AutomationJson.Serialize(new
            {
                ok = true,
                tag,
                cacheKey,
                from = DateTimeText.ToText(fromTime),
                to = DateTimeText.ToText(toTime),
                maxPoints = limit,
                pointCount = samples.Count,
                elapsedMs = stopwatch.ElapsedMilliseconds,
                min = samples.Count > 0 ? samples.Min(s => s.Value) : (double?)null,
                max = samples.Count > 0 ? samples.Max(s => s.Value) : (double?)null,
                first = samples.Count > 0 ? ToPoint(samples[0]) : null,
                last = samples.Count > 0 ? ToPoint(samples[^1]) : null,
                tail = tail.Select(ToPoint),
            });
        });

    [McpServerTool, Description("列出工程全部画面（Id/名称/编号/尺寸/控件数/是否为当前画面）——navigate 前用它取目标")]
    public string list_screens() => Guard("list_screens", null, () => AutomationJson.Serialize(_host.OnUi(() =>
    {
        var currentId = _host.Window.AutomationCurrentScreenId;
        return _host.Window.AutomationScreens().Select(s => new
        {
            id = s.Id,
            name = s.Name,
            number = s.ScreenNumber,
            width = s.Width,
            height = s.Height,
            widgetCount = s.Widgets.Count,
            isCurrent = s.Id == currentId,
        });
    })));

    [McpServerTool, Description("画面导航（等价于点击画面跳转控件；含分层解析与扫描组重建）。screen 传画面 Id / 名称 / 编号任一；失败返回 ok=false 与原因（画面不存在 / 安全级别不足——先用 login 登录更高级别账号）")]
    public string navigate([Description("目标画面：Id / 名称 / 编号（任一）")] string screen)
        => Guard("navigate", new { screen }, () => _host.OnUi(() =>
        {
            try
            {
                var target = _host.Window.AutomationResolveScreen(screen);
                var navigated = _host.Window.AutomationNavigateTo(target.Id);
                return AutomationJson.Serialize(new
                {
                    ok = navigated,
                    navigated = navigated ? _host.Window.AutomationCurrentScreenId : null,
                    name = navigated ? _host.Window.AutomationCurrentScreenName : null,
                    error = navigated
                        ? null
                        : $"导航被拒绝：目标画面 [{target.Name}] 存在但不可进入（画面安全级别不足），请用 login 登录更高级别账号后重试" +
                          "（注意：login 需要自动化令牌具有 WriteRuntime 权限，只读部署下无法远程登录，请改运行端配置文件后重启）",
                });
            }
            catch (InvalidOperationException ex)
            {
                // 与 Studio 侧同一约定：输入类错误返回结构化结果而不是抛异常——
                // 抛出去会被 MCP 宿主换成通用文案，agent 就看不到可用画面清单了。
                // 原先的实现更糟：目标不存在时 NavigateTo 只弹状态条，工具照样报 navigated=当前画面。
                return AutomationJson.Serialize(new { ok = false, error = ex.Message });
            }
        }));

    [McpServerTool, Description("切换运行端界面语种（需 WriteRuntime）。lang 取自 runtime_status.availableLanguages；切换会关闭已打开的弹窗，语种随退出保存到工程")]
    public string set_language([Description("语言代码，如 zh / en")] string lang)
        => GuardWrite("set_language", new { lang }, () => _host.OnUi(() =>
        {
            var result = _host.Window.AutomationSetLanguage(lang);
            return AutomationJson.Serialize(new
            {
                ok = result.Ok,
                changed = result.Changed,
                language = result.Language,
                available = result.Available,
                error = result.Error,
            });
        }));

    [McpServerTool, Description("列出当前打开的弹窗（画面/标题/打开时刻/是否模态/来源）。排查「弹窗为什么没出来 / 为什么关不掉」的第一步")]
    public string list_popups() => Guard("list_popups", null, () => AutomationJson.Serialize(_host.OnUi(() =>
        _host.Window.AutomationPopupList().Select(p => new
        {
            screenId = p.ScreenId,
            screenName = p.ScreenName,
            title = p.Title,
            openedAt = p.OpenedAt,
            modal = p.Modal,
            fromAutomation = p.FromAutomation,
            autoCloseSeconds = p.AutoCloseSeconds,
        }).ToList())));

    [McpServerTool, Description("打开弹窗：把画面以浮动窗口弹出（居中、可带遮罩，与画面上的「弹出窗口」元件同一条路径）。screen 传画面 Id / 名称 / 编号任一；同画面已打开时返回 ok=true, alreadyOpen=true（不会叠第二个）")]
    public string open_popup(
        [Description("画面：Id / 名称 / 编号（任一）")] string screen,
        [Description("可选：窗口宽度（0=画面宽度）")] double width = 0,
        [Description("可选：窗口高度（0=画面高度）")] double height = 0,
        [Description("是否加半透明遮罩并拦截下层点击（默认 true）")] bool modal = true,
        [Description("可选：多少秒后自动关闭（0=不自动关闭，上限 86400）")] int autoCloseSeconds = 0,
        [Description("可选：窗口标题（空=画面名）")] string? title = null)
        => GuardWrite("open_popup", new { screen, width, height, modal, autoCloseSeconds, title }, () => _host.OnUi(() =>
        {
            var result = _host.Window.AutomationOpenPopup(screen, width, height, modal, autoCloseSeconds, title);

            if (!result.Ok)
                return AutomationJson.Serialize(new { ok = false, screen, error = result.Error });

            return AutomationJson.Serialize(new
            {
                ok = true,
                opened = !result.AlreadyOpen,
                alreadyOpen = result.AlreadyOpen,
                screenId = result.ScreenId,
                name = result.ScreenName,
                width,
                height,
                modal,
                autoCloseSeconds,
                openPopups = _host.Window.AutomationPopupList().Count,
            });
        }));

    [McpServerTool, Description("关闭弹窗：传画面（Id / 名称 / 编号）关它开出的窗口；不传则关闭全部。位触发打开的窗口被关掉后会压住，直到绑定位归零才允许再次自动弹出")]
    public string close_popup([Description("可选：要关闭的弹窗画面；省略=全部关闭")] string? screen = null)
        => GuardWrite("close_popup", new { screen }, () => _host.OnUi(() =>
        {
            var closed = _host.Window.AutomationClosePopup(screen, out var error);

            return error != null
                ? AutomationJson.Serialize(new { ok = false, closed = 0, error })
                : AutomationJson.Serialize(new { ok = true, closed, remaining = _host.Window.AutomationPopupList().Count });
        }));

    // ─── 控件与点击 ───

    [McpServerTool, Description("列出画面上的控件（Id/类型/名称/位置尺寸/是否可点击/绑定变量/所属图层）；文本类控件额外返回 text/textKey（渲染后的实际文案，可直接验证语种切换）。默认返回当前画面 + 打开中的弹窗")]
    public string list_widgets(
        [Description("可选：画面（Id / 名称 / 编号）；省略 = 当前画面的可见控件")] string? screen = null,
        [Description("是否包含打开中的弹窗里的控件（默认 true）")] bool includePopups = true)
        => Guard("list_widgets", new { screen, includePopups }, () => _host.OnUi(() =>
        {
            var widgets = _host.Window.AutomationListWidgets(screen, includePopups, out var error);
            if (error != null)
                return AutomationJson.Serialize(new { ok = false, error });

            return AutomationJson.Serialize(new
            {
                ok = true,
                count = widgets.Count,
                widgets = widgets.Select(w => new
                {
                    id = w.Id,
                    type = w.Type,
                    name = w.Name,
                    x = Math.Round(w.X, 1),
                    y = Math.Round(w.Y, 1),
                    width = Math.Round(w.Width, 1),
                    height = Math.Round(w.Height, 1),
                    clickable = w.Clickable,
                    bindingKey = w.BindingKey,
                    text = w.Text,
                    textKey = w.TextKey,
                    layer = w.Layer,
                    screenId = w.ScreenId,
                    screenName = w.ScreenName,
                }).ToList(),
            });
        }));

    [McpServerTool, Description("点击画面元件（等价于操作员点一下）。mode=invoke（默认）直接触发该元件自己的点击事件：不动鼠标、不要求前台，验的是控件接线；mode=input 在元件中心发送真实鼠标点击：验命中/Z序/遮挡，但要求运行端在前台（否则拒绝发送）。返回点击前后的画面与弹窗差异")]
    public string click_widget(
        [Description("控件 Id（精确）或名称（大小写不敏感；重名会报错并给出候选 Id）")] string widget,
        [Description("invoke（默认，派发事件）/ input（真实鼠标点击，需运行端在前台）")] string mode = "invoke")
        => GuardWrite("click_widget", new { widget, mode }, () => _host.OnUi(() =>
        {
            var result = _host.Window.AutomationClickWidget(widget, mode);

            return result.Ok
                ? AutomationJson.Serialize(new
                {
                    ok = true,
                    widget = new { id = result.WidgetId, type = result.WidgetType, name = result.WidgetName },
                    mode = result.Mode,
                    hitType = result.HitType,
                    navigatedTo = result.Navigated ? result.ScreenAfter : null,
                    popupOpened = result.PopupOpened,
                    popupCount = result.PopupCountAfter,
                })
                : AutomationJson.Serialize(new { ok = false, error = result.Error });
        }));

    [McpServerTool, Description("按坐标点击：先做真实命中测试（弹窗遮罩优先，其次画面），再对命中的元素派发点击。用于验证「弹窗遮罩是否吃掉下层点击」「层级谁在上」，不移动鼠标")]
    public string click_at(
        [Description("X 坐标")] double x,
        [Description("Y 坐标")] double y,
        [Description("坐标系：screen（默认，画面设计坐标，与 list_widgets 输出一致）/ viewport（窗口客户区坐标，用于按窗口摆放的键盘层等）")] string space = "screen")
        => GuardWrite("click_at", new { x, y, space }, () => _host.OnUi(() =>
        {
            var result = _host.Window.AutomationClickAt(x, y, space);

            return result.Ok
                ? AutomationJson.Serialize(new
                {
                    ok = true,
                    hit = new
                    {
                        type = result.HitType,
                        widget = result.WidgetId,
                        widgetType = result.WidgetType,
                        name = result.WidgetName,
                    },
                    navigatedTo = result.Navigated ? result.ScreenAfter : null,
                    popupOpened = result.PopupOpened,
                    popupCount = result.PopupCountAfter,
                })
                : AutomationJson.Serialize(new { ok = false, error = result.Error });
        }));

    [McpServerTool, Description("数字小键盘状态：是否打开、视口位置/尺寸与每个带文字按钮的中心坐标（供 click_at 精确点击）")]
    public string keypad_info() => Guard("keypad_info", null, () => AutomationJson.Serialize(
        _host.OnUi(() => _host.Window.AutomationKeypadInfo())));

    [McpServerTool, Description("列出当前活动报警（Id/消息/优先级/变量/触发时间/事件类型/确认人）")]
    public string list_active_alarms() => Guard("list_active_alarms", null, () => AutomationJson.Serialize(
        _host.OnUi(() => _host.Window.AutomationActiveAlarms().Select(a => new
        {
            id = a.AlarmId,
            message = a.Message,
            priority = a.Priority,
            tagName = a.TagName,
            value = a.Value,
            timestamp = a.Timestamp,
            type = a.Type.ToString(),
            operatorName = a.Operator,
            ackedAt = a.AckedAt,
        }).ToList())));

    [McpServerTool, Description("把运行端画面区域截图成 PNG（含实时数据），返回落盘路径与像素尺寸")]
    public string screenshot([Description("可选：输出 PNG 路径，缺省写入临时目录")] string? outputPath = null)
        => Guard("screenshot", new { outputPath }, () =>
        {
            var outPath = string.IsNullOrWhiteSpace(outputPath)
                ? Path.Combine(Path.GetTempPath(), "hmi-render", $"runtime_{DateTime.Now:yyyyMMdd_HHmmss}.png")
                : outputPath;

            return AutomationJson.Serialize(_host.OnUi(() =>
                WindowImageRenderer.RenderElementToPng(_host.Window.AutomationScreenHostElement, outPath)));
        });

    // ─── 写入（需 WriteRuntime 权限）───

    [McpServerTool, Description("写入变量（等价于操作员在画面上输入/按键）：走与 UI 相同的写入路径，含乐观更新与失败回滚。值按目标类型严格解析，解析不了返回 { ok:false } 而不是静默写入")]
    public string write_tag(
        [Description("变量名，或 deviceId|地址 形式")] string tag,
        [Description("要写入的值（Bool 用 1/0 或 true/false；整型族用十进制整数）")] string value,
        [Description("可选：数据类型 Bool/Int16/Int32/Double/Float/String，缺省按变量表声明")] string? dataType = null)
        => GuardWrite("write_tag", new { tag, value, dataType }, () => _host.OnUi(() =>
        {
            var (deviceId, cacheKey) = WriteTargetResolver.Resolve(tag, _host.Window.AutomationDefaultDeviceId);
            var type = _host.Window.AutomationResolveDataType(cacheKey, dataType);

            // 严格解析：解析失败明确报错，不把 0 写进缓存与设备（驱动按 type 写入，收到错值会静默生效）
            if (!RawValue.TryCoerce(value, type, out var coerced) || coerced is null)
            {
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    tag = cacheKey,
                    dataType = type.ToString(),
                    error = $"值 \"{value}\" 不能按 {type} 解析；Bool 用 1/0 或 true/false，整型族用十进制整数",
                });
            }

            _host.Window.AutomationWrite(cacheKey, coerced, type, deviceId);

            return AutomationJson.Serialize(new
            {
                ok = true,
                written = true,
                cacheKey,
                deviceId,
                dataType = type.ToString(),
                value = coerced?.ToString(),
            });
        }));

    [McpServerTool, Description("注入仿真值：仅对仿真/内存驱动有效（真实 PLC 会被拒绝并说明原因）。值经与 UI 相同的写入路径，报警/脚本/趋势都能看到")]
    public string set_sim_value(
        [Description("变量名（变量表 FullName，或 deviceId|地址 形式）")] string tag,
        [Description("固定值")] double value)
        => GuardWrite("set_sim_value", new { tag, value }, () => _host.OnUi(() =>
        {
            var (deviceId, cacheKey) = WriteTargetResolver.Resolve(tag, _host.Window.AutomationDefaultDeviceId);

            if (!_host.Window.AutomationIsSimulated(deviceId))
            {
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    tag,
                    reason = $"设备 {deviceId} 不是仿真/内存驱动，set_sim_value 被拒绝；如需真实写入请改用 write_tag",
                });
            }

            var type = _host.Window.AutomationResolveDataType(cacheKey, null);

            // 与 write_tag 同一严格口径：越界（如 40000 写 Int16）返回结构化错误，
            // 而不是靠 Coerce 的 checked 转换抛 Overflow 落成 MCP 通用文案
            if (!RawValue.TryCoerce(value, type, out var coerced) || coerced is null)
            {
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    tag = cacheKey,
                    dataType = type.ToString(),
                    error = $"值 {value} 不能按 {type} 落值（超范围或类型不兼容）",
                });
            }

            _host.Window.AutomationWrite(cacheKey, coerced, type, deviceId);

            return AutomationJson.Serialize(new
            {
                ok = true,
                tag = cacheKey,
                deviceId,
                dataType = type.ToString(),
                value = coerced,
            });
        }));

    [McpServerTool, Description("设置仿真行为（保持当前值不变）：Fixed / RandomWalk / Increment / Toggle / Sine")]
    public string set_sim_behavior(
        [Description("变量名")] string tag,
        [Description("行为名")] string behavior,
        [Description("可选参数，如 {\"min\":0,\"max\":100,\"step\":1}")] Dictionary<string, double>? parameters = null)
        => GuardWrite("set_sim_behavior", new { tag, behavior }, () => _host.OnUi(() =>
        {
            var ok = _host.Window.AutomationSetSimBehavior(tag, behavior, parameters, out var error);

            return ok
                ? AutomationJson.Serialize(new { ok, tag, behavior })
                : AutomationJson.Serialize(new { ok, tag, behavior, error });
        }));

    [McpServerTool, Description("确认单个报警（等价于操作员在报警条上点确认）")]
    public string ack_alarm(
        [Description("报警 Id（可从 list_active_alarms 获取）")] string alarmId,
        [Description("操作员名，缺省 automation")] string operatorName = "automation")
        => GuardWrite("ack_alarm", new { alarmId, operatorName }, () => _host.OnUi(() =>
        {
            var acknowledged = _host.Window.AutomationAckAlarm(alarmId, operatorName);
            return AutomationJson.Serialize(new
            {
                ok = acknowledged,
                acknowledged,
                alarmId,
                operatorName,
                error = acknowledged ? null : "确认失败：报警可能不存在或已不是活动状态（用 list_active_alarms 核对 Id）",
            });
        }));

    // ─── 用户与会话（对标威纶通用户管理；权限位是 MCP 令牌权限，与操作员账号权限是两套体系） ───

    private static object ToUserDto(UserInfo u) => new
    {
        username = u.Username,
        displayName = u.DisplayName,
        securityLevel = u.SecurityLevel,
        permissions = u.Permissions.ToString(),
        enabled = u.Enabled,
    };

    [McpServerTool, Description("列出运行端已加载的用户数据库（不含密码哈希；用户表来自工程文件，运行期修改密码不会反映到这里以外的会话状态）")]
    public string list_users() => Guard("list_users", null, () => AutomationJson.Serialize(
        _host.OnUi(() => new { users = _host.Window.AutomationAuth.ListUsers().Select(ToUserDto).ToList() })));

    [McpServerTool, Description("当前登录用户（user=null = 未登录）。写值/确认报警等操作员行为是否被允许以此为准")]
    public string current_user() => Guard("current_user", null, () => AutomationJson.Serialize(
        _host.OnUi(() => new
        {
            user = _host.Window.AutomationAuth.CurrentUser is { } u ? ToUserDto(u) : null,
        })));

    [McpServerTool, Description("登录运行端账号（走与画面登录框完全相同的 AuthService 路径，含 5 次失败锁 15 分钟）。需要 WriteRuntime 权限：只读部署下无法远程登录")]
    public string login(
        [Description("用户名")] string username,
        [Description("密码")] string password)
        // password 不进审计摘要（凭据字段由调用方直接剔除，不靠正则脱敏）
        => GuardWrite("login", new { username }, () =>
        {
            var result = _host.OnUi(() => _host.Window.AutomationAuth.Login(username, password));
            return AutomationJson.Serialize(new
            {
                ok = result.Success,
                error = result.Error,
                user = result.Success && result.User is { } u ? ToUserDto(u) : null,
            });
        });

    [McpServerTool, Description("登出当前用户（无已登录用户时返回 ok=false）")]
    public string logout() => GuardWrite("logout", null, () => _host.OnUi(() =>
    {
        var auth = _host.Window.AutomationAuth;
        if (!auth.IsLoggedIn)
            return AutomationJson.Serialize(new { ok = false, error = "当前没有已登录用户" });
        var username = auth.CurrentUser?.Username;
        auth.Logout();
        return AutomationJson.Serialize(new { ok = true, loggedOut = username });
    }));

    [McpServerTool, Description("检查当前登录用户是否具有指定权限/安全级别。permission 形如 ViewScreen / WriteTag / AckAlarm；requireLevel 可选，要求安全级别下限")]
    public string check_permission(
        [Description("权限名，如 ViewScreen / WriteTag / AckAlarm / ManageRecipe / SystemConfig / ExitKiosk")] string permission,
        [Description("可选：要求的安全级别下限")] int? requireLevel = null)
        => Guard("check_permission", new { permission, requireLevel }, () => _host.OnUi(() =>
        {
            if (!Enum.TryParse<Hmi.Core.Permission>(permission, true, out var flag) || flag == 0)
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    error = $"未知权限名 '{permission}'，可用：{string.Join(", ", Enum.GetNames<Hmi.Core.Permission>())}"
                });

            var auth = _host.Window.AutomationAuth;
            return AutomationJson.Serialize(new
            {
                ok = true,
                loggedIn = auth.IsLoggedIn,
                user = auth.CurrentUser?.Username,
                hasPermission = auth.HasPermission(flag),
                requiredLevel = requireLevel,
                hasLevel = requireLevel is null ? null : (bool?)auth.HasSecurityLevel(requireLevel.Value),
            });
        }));

    [McpServerTool, Description("修改用户密码：验证当前密码后在内存会话中生效（不回写工程文件；持久修改请用 Studio 的 update_user）")]
    public string change_password(
        [Description("用户名")] string username,
        [Description("当前密码")] string currentPassword,
        [Description("新密码")] string newPassword)
        // 密码不进审计摘要
        => GuardWrite("change_password", new { username }, () => _host.OnUi(() =>
        {
            var changed = _host.Window.AutomationAuth.ChangePassword(username, currentPassword, newPassword, out var error);
            return AutomationJson.Serialize(new { ok = changed, error, username });
        }));

    // ─── 权限与审计 ───

    private string Guard(string tool, object? args, Func<string> body)
    {
        var summary = AutomationAudit.Summarize(args);

        // 权限不足返回结构化拒绝：抛异常会被 MCP 宿主换成通用文案，Remedy 指引到不了 agent
        if (AutomationContext.Check(AutomationPermissions.Read) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            // 可预期的输入错误结构化返回；其余异常照旧上抛——真实堆栈只在 automation.log
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }

    /// <summary>读工具 + 真异步（查库等不能在 UI 线程上跑的操作）。权限与审计口径同 <see cref="Guard"/>。</summary>
    private async Task<string> GuardAsync(string tool, object? args, Func<Task<string>> body)
    {
        var summary = AutomationAudit.Summarize(args);

        if (AutomationContext.Check(AutomationPermissions.Read) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }

    /// <summary>样本 → 可读形态（值 + 本地时刻），便于 agent 与画面/表格逐点对照。</summary>
    private static object ToPoint(TrendSample sample) => new
    {
        value = sample.Value,
        time = UnixTime.ToLocalFromMilliseconds(sample.TimestampMs).ToString("yyyy-MM-dd HH:mm:ss"),
        ts = sample.TimestampMs,
    };

    private string GuardWrite(string tool, object? args, Func<string> body)
    {
        var summary = AutomationAudit.Summarize(args);

        if (AutomationContext.Check(AutomationPermissions.WriteRuntime) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }
}
