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
}
