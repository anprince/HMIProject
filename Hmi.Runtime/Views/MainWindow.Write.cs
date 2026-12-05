using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;
using Hmi.Storage;

namespace Hmi.Runtime.Views;

public partial class MainWindow
{

    /// <summary>
    /// 执行写入：乐观更新缓存 + 启动写入抑制窗口 + 后台线程下发 PLC。
    /// 写入抑制窗口防止轮询在 PLC 尚未处理完写入时读回旧值覆盖 UI。
    /// ⚠ 写入必须放到后台线程执行：HslDeviceDriver 的 WriteAsync 是同步网络调用，
    ///   在 UI 线程直接 await/fire-and-forget 会阻塞界面甚至卡死。包裹 try/catch 并记录
    ///   命中驱动的 deviceId，便于确认是本地内存还是真实 PLC 驱动。
    /// </summary>
    /// <param name="bypassUserPermission">
    /// 绕过操作员写权限检查。画面上的写入属于操作员行为，默认要求登录账号持有
    /// <see cref="Permission.WriteTag"/>（未登录一律拒绝）；MCP 自动化通道有自己的
    /// 令牌权限体系（WriteRuntime），不应被"没人登录"卡住，显式传 true 绕过。
    /// </param>
    private void PerformWrite(string cacheKey, object value, DataType dataType, string deviceId,
        string? rawAddress = null, bool bypassUserPermission = false)
    {
        // -1. 操作员权限闸门：必须在乐观更新之前拒绝，否则 UI 会显示一个永远写不进去的值。
        //     仅在工程配置了用户（用户管理启用）时生效——空用户表的存量工程不受影响。
        if (!bypassUserPermission && UserManagementEnabled && !_auth.HasPermission(Permission.WriteTag))
        {
            Logger.Warn("[Write] 拒绝写入: 当前用户无写变量权限 tag={Tag}, user={User}",
                cacheKey, _auth.CurrentUser?.Username ?? "(未登录)");
            Audit("WriteDenied", $"Write denied (no WriteTag permission): {cacheKey}, user={_auth.CurrentUser?.Username ?? "(未登录)"}");
            ShowStatus("写入被拒绝: 请先登录有写变量权限的账号");
            return;
        }

        // 0. 解析实际写入地址与数据类型：
        //    变量模式下 cacheKey 是变量名，驱动需要的是 PLC 地址（如 D100），且需用变量表声明的 DataType，
        //    否则 ModbusPro 等驱动无法解析地址导致写入失败、或字节错位导致读回乱值。
        //    直接地址模式下 cacheKey 是 "deviceId|address" 复合 key，rawAddress 是驱动层的真实 PLC 地址。
        //    复合 key 没带 rawAddress 时（MCP write_tag 就是这条）必须在这里拆出地址部分：
        //    否则驱动收到 "dev1|M1" 解析不了，写失败被回滚——现象是"工具报已写入、PLC 没变"。
        var barIdx = cacheKey.IndexOf('|');
        var keyAddress = barIdx > 0 && barIdx < cacheKey.Length - 1 ? cacheKey[(barIdx + 1)..] : null;

        var writeAddress = rawAddress
            ?? (_tagAddressMap.TryGetValue(cacheKey, out var resolvedAddress) ? resolvedAddress : (keyAddress ?? cacheKey));
        if (_tagDataTypeMap.TryGetValue(cacheKey, out var resolvedType))
            dataType = resolvedType;

        // ⚠ 关键清洗：控件 object 属性（如 ButtonWidget.WriteValue）经工程 JSON 反序列化
        //   会被还原成 System.Text.Json.JsonElement。直接写入会污染 TagCache 的 Raw 为
        //   JsonElement，导致画面刷新 Convert.ToInt32(JsonElement) 抛 InvalidCastException。
        //   这里按目标 dataType 强制转换为真实 CLR 类型后再写缓存与驱动。
        //   RawValue.Coerce 仅对 DataType.Raw 且 value 为 null 时可能返回 null，这里显式回退。
        object coerced = RawValue.Coerce(value, dataType) ?? value;

        // 1. 乐观更新缓存（UI 即时反馈）+ 启动写入抑制窗口
        //    数据类型必须按解析后的 dataType 传入：固定 Int32 会让温度计/仪表盘等按类型取小数位的控件写入后跳变
        var suppressMs = _project?.Runtime.WriteSuppressWindowMs ?? 300;
        if (suppressMs > 0)
            _cache.SetWithSuppress(cacheKey, coerced, TimeSpan.FromMilliseconds(suppressMs), dataType);
        else
            _cache.Set(cacheKey, coerced, dataType);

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
                    OnWriteFailed(cacheKey, "驱动未注册");
                    return;
                }
                Logger.Info("[Write] Begin: sourceMode={SourceMode}, deviceId={DeviceId}({DriverType}, connected={Connected}), tag={Tag}, addr={Addr}, type={Type}, value={Value}({ValueType})",
                    sourceMode, deviceId, driver.GetType().Name, driver.IsConnected, cacheKey, writeAddress, dataType, coerced, coerced.GetType().Name);
                // IDeviceDriver.WriteAsync 的契约是"失败返回 false、不抛异常"，
                // 返回值必须检查，否则写失败会被静默吞掉（界面显示已写入、PLC 实际没变）。
                if (!await driver.WriteAsync(writeAddress, coerced, dataType))
                {
                    Logger.Warn("[Write] 驱动返回失败: sourceMode={SourceMode}, deviceId={DeviceId}, tag={Tag}, addr={Addr}, type={Type}, value={Value}",
                        sourceMode, deviceId, cacheKey, writeAddress, dataType, coerced);
                    OnWriteFailed(cacheKey, "驱动返回失败");
                }
                else
                {
                    // 写入成功：把新值注入更新通道，让报警评估 / 脚本 OnTagChange / 趋势看到操作员写入。
                    // 此前人工写入只在缓存里，下游完全感知不到（写了不触发报警、不触发脚本）。
                    _engine.PublishValue(new BatchUpdate(
                        cacheKey, dataType, coerced, _cache.GetTransformed(cacheKey), Quality.Good, DateTime.UtcNow));
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[Write] Failed: sourceMode={SourceMode}, deviceId={DeviceId}, tag={Tag}, addr={Addr}, type={Type}, value={Value}",
                    sourceMode, deviceId, cacheKey, writeAddress, dataType, coerced);
                OnWriteFailed(cacheKey, "写入异常");
            }
        });
    }

    /// <summary>
    /// 写入失败收尾：解除写入抑制（下一次轮询立刻把 PLC 真实值读回，不必等窗口自然过期），
    /// 并在状态栏提示操作员——避免"乐观值显示已写入、实际未生效"。
    /// </summary>
    private void OnWriteFailed(string cacheKey, string reason)
    {
        _cache.ClearSuppress(cacheKey);
        Logger.Warn("[Write] 回滚乐观值并解除抑制: tag={Tag}, reason={Reason}", cacheKey, reason);
        Dispatcher.BeginInvoke(new Action(() => ShowStatus($"写入失败: {cacheKey}")));
    }

    /// <summary>按按钮绑定变量/地址写入一个 bool 值，写前清洗并后台下发。</summary>
    private void WriteButtonValue(ButtonWidget btn, bool value)
    {
        // 先刷新偏移解析再取 key：索引刚变化时，旧 key 会把值写到上一个地址
        var rawAddress = EffectiveDirectAddressFor(btn);
        var bindingKey = btn.GetBindingKey();
        if (string.IsNullOrEmpty(bindingKey)) return;
        var deviceId = ResolveDeviceId(btn);
        var dataType = btn.DirectDataType ?? DataType.Bool;
        PerformWrite(bindingKey, value, dataType, deviceId, rawAddress);
    }

    /// <summary>解析控件的目标设备ID（走公共解析链，见重载）。</summary>
    private string ResolveDeviceId(DataBoundWidget w)
        => ResolveDeviceId(w.DirectDeviceId, w.TagName);

    /// <summary>
    /// 解析目标设备ID。
    /// 优先级：直接地址设备 → 变量表映射 → 工程首个设备 → 任意已连接设备 → 本机内存（恒注册）
    /// </summary>
    private string ResolveDeviceId(string? directDeviceId, string? tagName)
    {
        var id = directDeviceId
            ?? (_tagDeviceMap.TryGetValue(tagName ?? "", out var tagId) ? tagId : null)
            ?? _project?.Devices.FirstOrDefault()?.Id
            ?? _dm.GetConnectionStates().Keys.FirstOrDefault()
            ?? LocalMemory.DeviceId;

        // 本机内存设备一律归一化，命中本地驱动
        if (LocalMemory.IsLocalMemory(id))
            return LocalMemory.DeviceId;
        return id;
    }

    /// <summary>
    /// 通用写值接线（IWriteActionSource 扩展点，内置与插件控件通吃）。
    /// 控件渲染时给承载点击的 Button 打上动作声明的 ElementTag，这里按 Tag 定位挂事件；
    /// 写入统一经 PerformWrite：权限闸门/乐观更新/写入抑制/后台下发全部复用。
    /// 与 Schema.ValueUpdater（插件控件"读刷新"回退）配套，补齐插件控件"写"的一侧。
    /// </summary>
    private void WireWriteActions(IWriteActionSource source, FrameworkElement actual)
    {
        foreach (var action in source.GetWriteActions())
        {
            if (string.IsNullOrEmpty(action.BindingKey) || string.IsNullOrEmpty(action.ElementTag)) continue;
            if (ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(actual, action.ElementTag)
                is not { } button) continue;

            if (action.Mode == WidgetWriteMode.Momentary)
            {
                button.PreviewMouseDown += (_, _) => PerformWriteAction(action, true);
                button.PreviewMouseUp += (_, _) => PerformWriteAction(action, false);
                button.MouseLeave += (_, _) => PerformWriteAction(action, false);
            }

            button.Click += (_, _) =>
            {
                switch (action.Mode)
                {
                    case WidgetWriteMode.SetTrue:
                        PerformWriteAction(action, true);
                        break;
                    case WidgetWriteMode.SetFalse:
                        PerformWriteAction(action, false);
                        break;
                    case WidgetWriteMode.Toggle:
                        // 取反写：非0→false, 0→true（与刀开关/拨动开关口径一致）
                        var currentVal = RawValue.ToInt(_cache.Get(action.BindingKey).Raw);
                        PerformWriteAction(action, currentVal == 0);
                        break;
                    case WidgetWriteMode.Momentary:
                        break; // 由按下/松开处理
                }
            };
        }
    }

    /// <summary>按写值动作下发（变量模式：设备按变量表映射链解析，PLC 地址由 PerformWrite 按变量表解析）。</summary>
    private void PerformWriteAction(WidgetWriteAction action, bool value)
    {
        var deviceId = ResolveDeviceId(null, action.BindingKey);
        PerformWrite(action.BindingKey, value, action.DataType, deviceId);
    }

    /// <summary>注册控件交互事件（仅在画面/弹窗重建时调用一次，避免重复绑定）</summary>
    /// <remarks>
    /// 这里刻意**不**停音频：弹窗打开也会走本方法，停掉会把主画面正在播的背景音掐断。
    /// "画面重建 → 停掉旧画面的音频"由调用点负责（见 RefreshScreen 的 _needsFullRender 分支）。
    /// </remarks>
    private void RegisterWidgetEvents(Panel root)
        => RegisterWidgetEvents(EnumerateWidgets(root), refreshUserDisplays: true);

    /// <summary>
    /// 给单个已渲染元素注册交互事件——语言切换后按元素替换时用，避免整树重复订阅。
    /// </summary>
    private void RegisterWidgetEventsFor(FrameworkElement actual, Widget w)
        => RegisterWidgetEvents(new[] { (actual, w) }, refreshUserDisplays: false);

    private void RegisterWidgetEvents(
        IEnumerable<(FrameworkElement actual, Widget w)> widgets, bool refreshUserDisplays)
    {
        foreach (var (actual, w) in widgets)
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

                    case PopupWindowWidget popup when popup.TriggerMode == PopupTriggerMode.Click && actual is Button popupBtn:
                        // 点击触发：点元件弹出目标画面。位触发的弹窗不占点击，由 200ms tick 的电平判定驱动
                        popupBtn.Click += (_, _) => OpenPopup(popup, popupBtn);
                        break;

                    case AlarmBarWidget abw when !string.IsNullOrEmpty(abw.TargetScreenId):
                        // 点击报警条跳转到指定画面（未配置目标画面的报警条不接线，保持纯展示）
                        actual.MouseLeftButtonUp += (_, _) => this.NavigateTo(abw.TargetScreenId);
                        break;

                    case KnifeSwitchWidget ks when actual is Button knifeBtn:
                        knifeBtn.Click += (_, _) =>
                        {
                            var rawAddr = EffectiveDirectAddressFor(ks);
                            var bindingKey = ks.GetBindingKey();
                            if (!string.IsNullOrEmpty(bindingKey))
                            {
                                var deviceId = ResolveDeviceId(ks);
                                var dataType = ks.DirectDataType ?? DataType.Bool;
                                // 取反: 非0→0, 0→1（合上/断开）
                                var currentVal = RawValue.ToInt(_cache.Get(bindingKey).Raw);
                                var toggledVal = currentVal != 0 ? 0 : 1;
                                PerformWrite(bindingKey, toggledVal, dataType, deviceId, rawAddr);
                            }
                        };
                        break;

                    case ToggleSwitchWidget ts when actual is Button toggleBtn:
                        toggleBtn.Click += (_, _) =>
                        {
                            var rawAddr = EffectiveDirectAddressFor(ts);
                            var bindingKey = ts.GetBindingKey();
                            if (!string.IsNullOrEmpty(bindingKey))
                            {
                                var deviceId = ResolveDeviceId(ts);
                                var dataType = ts.DirectDataType ?? DataType.Int16;
                                // 取反: 0→1, 非0→0
                                var currentVal = RawValue.ToInt(_cache.Get(bindingKey).Raw);
                                var toggledVal = currentVal != 0 ? 0 : 1;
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
                            var rawAddr = EffectiveDirectAddressFor(tiw);
                            var bindingKey = tiw.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey)) return;
                            var deviceId = ResolveDeviceId(tiw);
                            var dataType = tiw.DirectDataType ?? DataType.String;
                            PerformWrite(bindingKey, tb.Text, dataType, deviceId, rawAddr);
                        };
                        break;

                    case DropdownSelectWidget ds when actual is ComboBox cb:
                        cb.SelectionChanged += (_, _) =>
                        {
                            if (_updateGuard.IsSuppressed) return; // 轮询回填引发的变化，不是用户操作
                            var rawAddr = EffectiveDirectAddressFor(ds);
                            var bindingKey = ds.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey) || cb.SelectedIndex < 0) return;
                            var deviceId = ResolveDeviceId(ds);
                            var dataType = ds.DirectDataType ?? DataType.Int16;
                            PerformWrite(bindingKey, cb.SelectedIndex, dataType, deviceId, rawAddr);
                        };
                        break;

                    case SliderWidget sw when actual is System.Windows.Controls.Slider sld:
                        sld.ValueChanged += (_, _) =>
                        {
                            if (_updateGuard.IsSuppressed) return; // 轮询回填引发的变化，不是用户操作
                            var bindingKey = sw.GetBindingKey();
                            if (string.IsNullOrEmpty(bindingKey)) return;

                            _sliderDebouncer.Stage(bindingKey, sw, sld.Value);

                            if (_sliderDebounceTimer == null)
                            {
                                _sliderDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                                _sliderDebounceTimer.Tick += (_, _) => FlushPendingSliderWrites();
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
                            var rawAddr = EffectiveDirectAddressFor(bss);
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
                            PerformWrite(bindingKey, newVal, dataType, deviceId, rawAddr);
                        };
                        break;

                    case AlarmDisplayWidget adw:
                        {
                            var alarmOperator = _auth.CurrentUser?.Username ?? "Operator";
                            var listBox = ScreenRenderer.FindTaggedChild<System.Windows.Controls.ListBox>(actual, "AlarmList");

                            // 双击行确认（历史行为，保留）
                            if (listBox != null)
                            {
                                listBox.MouseDoubleClick += (_, _) =>
                                {
                                    if (listBox.SelectedItem is System.Windows.Controls.ListBoxItem item
                                        && item.Tag is string alarmId
                                        && RequireAckPermission(alarmId))
                                        _alarmService.Ack(alarmId, alarmOperator);
                                };
                            }

                            // 批量确认（新）：_alarmService.AckAll 早已实现，此前运行端没有任何入口
                            if (ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(actual, "AlarmAckAll") is { } ackAll)
                                ackAll.Click += (_, _) => { if (RequireAckPermission("ALL")) _alarmService.AckAll(alarmOperator); };

                            if (ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(actual, "AlarmAckSelected") is { } ackSelected)
                                ackSelected.Click += (_, _) =>
                                {
                                    if (listBox?.SelectedItem is System.Windows.Controls.ListBoxItem { Tag: string alarmId }
                                        && RequireAckPermission(alarmId))
                                        _alarmService.Ack(alarmId, alarmOperator);
                                };
                            break;
                        }

                    case UserLoginWidget ulw when ulw.DisplayMode == UserLoginDisplayMode.Login && actual is System.Windows.Controls.Button loginBtn:
                        // 登录/登出元件：未登录点击弹登录框，已登录点击直接登出（对标威纶通）
                        loginBtn.Click += (_, _) => ToggleLogin();
                        break;

                    case SoundPlayerWidget spw when actual is System.Windows.Controls.Button soundBtn:
                        // 音频播放元件：点击播放，再点停止；循环/音量按控件配置，播完自然结束回置图标
                        soundBtn.Click += (_, _) => ToggleSoundPlayback(spw, soundBtn);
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

                    default:
                        // 内置类型之外的控件（典型：插件控件）走 IWriteActionSource 通用写值接线；
                        // 未实现该接口的插件控件保持纯展示，与旧行为一致。
                        if (w is IWriteActionSource writeSource)
                            WireWriteActions(writeSource, actual);
                        break;
                }
            }

        // 画面重建后回填「当前用户」显示元件（DisplayMode=CurrentUser）——
        // 登录状态在两次重建之间可能已经变化，不能只依赖 OnUserChanged 事件
        if (refreshUserDisplays) RefreshUserDisplays();
    }

    /// <summary>确认写入：Clamp 到控件量程后按"直接地址/变量"两条路径下发（内部 Task.Run 后台写）。</summary>
    private void WriteNumericValue(NumericWidget w, double val)
    {
        // 先刷新偏移解析再取 key（索引可能在上次 UI 定时器之后变过）
        var rawAddr = EffectiveDirectAddressFor(w);
        var bindingKey = w.GetBindingKey();
        if (string.IsNullOrEmpty(bindingKey)) return;

        val = Math.Clamp(val, w.Min, w.Max);
        var deviceId = ResolveDeviceId(w);
        // 直接地址模式默认 DataType 需与读取侧虚拟 Tag 默认(Int16)对齐，避免字节错位
        var dataType = w.DirectDataType ?? DataType.Int16;
        PerformWrite(bindingKey, val, dataType, deviceId, rawAddr);
    }

    // 程序化回填防护：轮询值写进控件会同步触发 ValueChanged/SelectionChanged，
    // 而这两个事件正是"用户操作 → 写 PLC"的入口，不抑制就会把刚读到的值反写回 PLC。
    private readonly ProgrammaticUpdateGuard _updateGuard = new();

    // Slider 防抖（按变量分别暂存：单槽共享会丢掉同一个防抖窗口内前一个滑块的写入）
    private readonly SliderWriteDebouncer _sliderDebouncer = new();

    private DispatcherTimer? _sliderDebounceTimer;

    /// <summary>防抖窗口结束：把本窗口内所有滑块的写入一次性下发。</summary>
    private void FlushPendingSliderWrites()
    {
        _sliderDebounceTimer?.Stop();
        foreach (var pending in _sliderDebouncer.TakeAll())
        {
            // 防抖窗口内索引可能已变：以写入时刻的生效地址为准，避免写到旧地址
            var rawAddr = EffectiveDirectAddressFor(pending.Widget);
            var bindingKey = pending.Widget.GetBindingKey();
            if (string.IsNullOrEmpty(bindingKey)) bindingKey = pending.BindingKey;
            var deviceId = ResolveDeviceId(pending.Widget);
            var dataType = pending.Widget.DirectDataType ?? DataType.Double;
            PerformWrite(bindingKey, pending.Value, dataType, deviceId, rawAddr);
        }
    }

    // Tag名 → DeviceId 映射（用于按钮写入时查找目标设备）
    private Dictionary<string, string> _tagDeviceMap = new();

    // Tag名 → PLC 地址 映射（变量模式下写入需把变量名解析为实际地址，如 D100）
    private Dictionary<string, string> _tagAddressMap = new();

    // Tag名 → DataType 映射（变量模式下写入需用变量表声明的数据类型，避免字节错位）
    private Dictionary<string, DataType> _tagDataTypeMap = new();

    // ─── 音频播放元件（SoundPlayerWidget）───

    // 控件 Id → 正在播放的播放器。同一控件重复点击 = 停止；不同控件可各自播放（互不抢占）
    private readonly Dictionary<string, MediaPlayer> _soundPlayers = new();
    private readonly object _soundPlayersLock = new();

    /// <summary>点击音频播放元件：未播 → 播放；播放中 → 停止。</summary>
    private void ToggleSoundPlayback(SoundPlayerWidget w, System.Windows.Controls.Button btn)
    {
        lock (_soundPlayersLock)
        {
            if (_soundPlayers.ContainsKey(w.Id))
            {
                StopSoundPlayback(w);
                SetSoundPlayerIcon(btn, playing: false);
                return;
            }
        }

        var path = ResolveSoundFilePath(w.File);
        if (path == null || !File.Exists(path))
        {
            ShowStatus($"音频文件不存在: {w.File}（相对路径按工程目录解析）");
            return;
        }

        var player = new MediaPlayer { Volume = Math.Clamp(w.Volume, 0, 100) / 100.0 };
        player.MediaEnded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            // 循环回放前确认登记的仍是这个播放器——画面已重建/已被手动停止则自然收尾
            if (w.Loop && IsSoundStillActive(w, player))
            {
                player.Position = TimeSpan.Zero;
                player.Play();
            }
            else
            {
                StopSoundPlayback(w);
                SetSoundPlayerIcon(btn, playing: false);
            }
        }));
        player.MediaFailed += (_, args) => Dispatcher.BeginInvoke(new Action(() =>
        {
            StopSoundPlayback(w);
            SetSoundPlayerIcon(btn, playing: false);
            ShowStatus($"音频播放失败: {args.ErrorException?.Message ?? "未知错误"}");
        }));

        player.Open(new Uri(path, UriKind.Absolute));
        player.Play();

        lock (_soundPlayersLock)
            _soundPlayers[w.Id] = player;
        SetSoundPlayerIcon(btn, playing: true);
    }

    /// <summary>循环回放前确认该播放器仍是当前登记的那个（画面已重建/已被停止则不再循环）。</summary>
    private bool IsSoundStillActive(SoundPlayerWidget w, MediaPlayer player)
    {
        lock (_soundPlayersLock)
            return _soundPlayers.TryGetValue(w.Id, out var current) && ReferenceEquals(current, player);
    }

    /// <summary>停止指定元件的声音并释放播放器。</summary>
    private void StopSoundPlayback(SoundPlayerWidget w)
    {
        MediaPlayer? player;
        lock (_soundPlayersLock)
        {
            if (!_soundPlayers.Remove(w.Id, out player)) return;
        }
        player.Stop();
        player.Close();
    }

    /// <summary>画面重建时全部停掉：元件离开画面后没有"停止"入口可点，不能让声音悬空继续响。</summary>
    private void StopAllSoundPlayback()
    {
        List<MediaPlayer> players;
        lock (_soundPlayersLock)
        {
            if (_soundPlayers.Count == 0) return;
            players = _soundPlayers.Values.ToList();
            _soundPlayers.Clear();
        }
        foreach (var p in players)
        {
            p.Stop();
            p.Close();
        }
    }

    /// <summary>音频路径解析：绝对路径直接用；相对路径按工程文件所在目录解析（.hproj 取其所在目录）。</summary>
    private string? ResolveSoundFilePath(string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (Path.IsPathRooted(file)) return file;

        var projectPath = App.StartupProjectPath;
        if (string.IsNullOrEmpty(projectPath)) return null;
        var baseDir = Directory.Exists(projectPath)
            ? projectPath
            : Path.GetDirectoryName(projectPath);
        return baseDir == null ? null : Path.Combine(baseDir, file);
    }

    /// <summary>播放图标切换：播放中显示停止方块（再点即停），空闲显示喇叭。</summary>
    private static void SetSoundPlayerIcon(System.Windows.Controls.Button btn, bool playing)
    {
        if (ScreenRenderer.FindTaggedChild<TextBlock>(btn, "SoundIcon") is { } icon)
            icon.Text = playing ? "⏹" : "🔊";
    }
}
