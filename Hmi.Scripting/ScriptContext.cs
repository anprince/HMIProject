using Hmi.Core;
using Hmi.Engine;
using NLog;

namespace Hmi.Scripting;

/// <summary>
/// IScriptHost 实现——将 TagCache / DeviceManager / 画面导航等能力桥接到脚本执行上下文。
/// 脚本内通过全局变量 <c>Host</c> 访问。
/// </summary>
public sealed class ScriptContext : IScriptHost
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly TagCache? _tagCache;
    private readonly DeviceManager? _deviceManager;
    private readonly Func<string, Task>? _navigateAction;
    private readonly Func<string, Task>? _popupOpenAction;
    private readonly Func<string?, Task>? _popupCloseAction;
    private readonly Func<string?>? _currentScreenGetter;
    /// <summary>Tag 名 → 设备 ID 映射（用于 WriteTag 定位驱动）</summary>
    private readonly IReadOnlyDictionary<string, string>? _tagDeviceMap;
    /// <summary>Tag 名 → Tag 定义（用于 ReadTagValue/WriteTagValue 类型感知，只读查找）</summary>
    private readonly IReadOnlyDictionary<string, Tag>? _tagDefs;

    /// <summary>
    /// 写入成功后把新值注入更新通道（报警评估 / 其他脚本 OnTagChange / 趋势）。
    /// 为空即跳过（Studio 预览等没有引擎的场景不影响写入本身）。
    /// </summary>
    private readonly Action<BatchUpdate>? _publishAction;

    /// <summary>当前画面 ID</summary>
    public string? CurrentScreenId => _currentScreenGetter?.Invoke();

    public ScriptContext(
        TagCache? tagCache = null,
        DeviceManager? deviceManager = null,
        Func<string, Task>? navigateAction = null,
        Func<string?>? currentScreenGetter = null,
        IReadOnlyDictionary<string, string>? tagDeviceMap = null,
        IReadOnlyList<Tag>? tagDefs = null,
        Action<BatchUpdate>? publishAction = null,
        Func<string, Task>? popupOpenAction = null,
        Func<string?, Task>? popupCloseAction = null)
    {
        _tagCache = tagCache;
        _deviceManager = deviceManager;
        _navigateAction = navigateAction;
        _popupOpenAction = popupOpenAction;
        _popupCloseAction = popupCloseAction;
        _currentScreenGetter = currentScreenGetter;
        _tagDeviceMap = tagDeviceMap;
        _publishAction = publishAction;

        if (tagDefs != null)
        {
            _tagDefs = tagDefs
                .Where(t => !string.IsNullOrEmpty(t.FullName))
                .ToDictionary(t => t.FullName);
        }
    }

    /// <summary>读取变量当前值（已应用 Scale/Offset 工程量变换）</summary>
    public double? ReadTag(string tagName)
    {
        if (_tagCache == null || string.IsNullOrEmpty(tagName)) return null;
        var tv = _tagCache.Get(tagName);
        if (tv.Quality != Quality.Good) return null;
        return _tagCache.GetTransformed(tagName);
    }

    /// <summary>写入变量值（乐观更新缓存 + 异步下发 PLC）</summary>
    public void WriteTag(string tagName, double value)
    {
        if (_tagCache == null) return;

        // 乐观值按变量定义的数据类型写入：固定 Int32 会让温度计/仪表盘等按类型取小数位的控件在写入后跳变
        var dataType = ResolveDataType(tagName);
        var coerced = RawValue.Coerce(value, dataType) ?? value;

        // 1. 乐观更新缓存 + 写入抑制
        _tagCache.SetWithSuppress(tagName, coerced, TimeSpan.FromMilliseconds(300), dataType);

        // 2. 异步下发 PLC（不等待）
        _ = WriteToPlcAsync(tagName, coerced);
    }

    // ─── 多类型 Tag 读写 ───

    /// <summary>读取变量原始类型值（Bool→bool, Int32→int, String→string 等），不存在或质量非 Good 返回 null</summary>
    public object? ReadTagValue(string tagName)
    {
        if (_tagCache == null || string.IsNullOrEmpty(tagName)) return null;
        var tv = _tagCache.Get(tagName);
        if (tv.Quality != Quality.Good) return null;
        return tv.Raw;
    }

    /// <summary>写入任意类型变量值（乐观更新缓存 + 异步下发 PLC）</summary>
    public void WriteTagValue(string tagName, object? value)
    {
        if (_tagCache == null || value == null) return;

        var dataType = ResolveDataType(tagName);
        var coerced = RawValue.Coerce(value, dataType) ?? value;

        // 1. 乐观更新缓存 + 写入抑制
        _tagCache.SetWithSuppress(tagName, coerced, TimeSpan.FromMilliseconds(300), dataType);

        // 2. 异步下发 PLC（不等待）
        _ = WriteToPlcAsync(tagName, coerced);
    }

    /// <summary>
    /// 解析变量数据类型：优先变量定义，其次缓存里轮询得到的类型，最后回退 Int32。
    /// </summary>
    private DataType ResolveDataType(string tagName)
    {
        if (_tagDefs?.TryGetValue(tagName, out var def) == true)
            return def.DataType;
        if (_tagCache != null && _tagCache.ContainsKey(tagName))
            return _tagCache.Get(tagName).DataType;
        return DataType.Int32;
    }

    private async Task WriteToPlcAsync(string tagName, object value)
    {
        try
        {
            // 查找驱动：任何一步失败都必须走失败收尾（解除抑制），否则脚本以为写了、PLC 其实没变，
            // 而界面上的乐观值还挂着 300ms 甚至更久，操作员无从判断。
            if (_deviceManager == null || _tagDeviceMap == null)
            {
                FailScriptWrite(tagName, "脚本宿主未注入 DeviceManager / 变量→设备映射");
                return;
            }
            if (!_tagDeviceMap.TryGetValue(tagName, out var deviceId))
            {
                FailScriptWrite(tagName, "变量未映射到任何设备");
                return;
            }
            var driver = _deviceManager.Get(deviceId);
            if (driver == null)
            {
                FailScriptWrite(tagName, $"设备 {deviceId} 的驱动未注册");
                return;
            }

            // 获取 DataType 与 PLC 地址：优先用 _tagDefs 中的定义（变量名→真实地址），回退到缓存中的类型
            var dataType = _tagCache!.Get(tagName).DataType;
            var address = tagName; // FullName 兜底（虚拟 Tag 无映射时退化为变量名）
            if (_tagDefs?.TryGetValue(tagName, out var def) == true)
            {
                dataType = def.DataType;
                if (!string.IsNullOrEmpty(def.Address))
                    address = def.Address;
            }

            // 驱动契约是"失败返回 false、不抛异常"：必须检查返回值，
            // 否则脚本写入失败会被静默吞掉（乐观值还挂在界面上，PLC 实际没变）。
            if (!await driver.WriteAsync(address, value, dataType).ConfigureAwait(false))
            {
                FailScriptWrite(tagName, $"驱动返回失败（address={address}）");
                return;
            }

            // 写成功：注入更新通道，让报警评估与其他脚本的 OnTagChange 看到脚本写入。
            // 与操作员写入走同一条通道——否则脚本之间的联动链（A 写 T1 → B 的 OnTagChange）是断的。
            // 级联深度随执行上下文传递：脚本写入的更新深度 ≥1，执行器据此限制联动级数（防 ping-pong 循环）。
            _publishAction?.Invoke(new BatchUpdate(
                tagName, dataType, value, _tagCache.GetTransformed(tagName), Quality.Good, DateTime.UtcNow,
                Math.Max(0, ScriptCascade.Depth.Value)));
        }
        catch (Exception ex)
        {
            FailScriptWrite(tagName, "写入异常", ex);
        }
    }

    /// <summary>
    /// 脚本写入失败收尾：解除写入抑制，让下一次轮询把 PLC 真实值读回。
    /// 与操作员写入路径（MainWindow.Write.OnWriteFailed）同一口径——
    /// 否则乐观值会一直挂在界面上（脚本以为写了、PLC 其实没变），操作员无从判断。
    /// </summary>
    private void FailScriptWrite(string tagName, string reason, Exception? ex = null)
    {
        if (ex != null)
            Logger.Warn(ex, "ScriptHost 脚本写入未生效: {TagName}——{Reason}（已解除抑制，等轮询读回真实值）", tagName, reason);
        else
            Logger.Warn("ScriptHost 脚本写入未生效: {TagName}——{Reason}（已解除抑制，等轮询读回真实值）", tagName, reason);

        _tagCache?.ClearSuppress(tagName);
    }

    /// <summary>切换画面</summary>
    public void NavigateTo(string screenId)
    {
        if (_navigateAction != null)
            _ = _navigateAction(screenId);
    }

    /// <summary>
    /// 把画面以浮动弹窗弹出（居中、遮罩、可关闭）。与画面上的「弹出窗口」元件共用同一条运行端路径，
    /// 因此目标画面的 OnScreenLoad 脚本钩子同样会触发。
    /// </summary>
    public void OpenPopup(string screenId)
    {
        if (_popupOpenAction == null)
        {
            Logger.Warn("[Script] OpenPopup 未生效：脚本宿主未注入弹窗能力（仅有运行端支持，Studio 预览不弹窗）");
            return;
        }
        _ = _popupOpenAction(screenId);
    }

    /// <summary>关闭弹窗；<paramref name="screenId"/> 为 null 时关闭全部。</summary>
    public void ClosePopup(string? screenId = null)
    {
        if (_popupCloseAction == null)
        {
            Logger.Warn("[Script] ClosePopup 未生效：脚本宿主未注入弹窗能力");
            return;
        }
        _ = _popupCloseAction(screenId);
    }

    /// <summary>输出日志</summary>
    public void Log(string message)
    {
        Logger.Info("[Script] {Message}", message);
    }
}
