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
}
