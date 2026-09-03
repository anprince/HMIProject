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
    private readonly Func<string?>? _currentScreenGetter;
    /// <summary>Tag 名 → 设备 ID 映射（用于 WriteTag 定位驱动）</summary>
    private readonly IReadOnlyDictionary<string, string>? _tagDeviceMap;
    /// <summary>Tag 名 → Tag 定义（用于 ReadTagValue/WriteTagValue 类型感知，只读查找）</summary>
    private readonly IReadOnlyDictionary<string, Tag>? _tagDefs;

    /// <summary>当前画面 ID</summary>
    public string? CurrentScreenId => _currentScreenGetter?.Invoke();

    public ScriptContext(
        TagCache? tagCache = null,
        DeviceManager? deviceManager = null,
        Func<string, Task>? navigateAction = null,
        Func<string?>? currentScreenGetter = null,
        IReadOnlyDictionary<string, string>? tagDeviceMap = null,
        IReadOnlyList<Tag>? tagDefs = null)
    {
        _tagCache = tagCache;
        _deviceManager = deviceManager;
        _navigateAction = navigateAction;
        _currentScreenGetter = currentScreenGetter;
        _tagDeviceMap = tagDeviceMap;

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

        // 1. 乐观更新缓存 + 写入抑制
        _tagCache.SetWithSuppress(tagName, value, TimeSpan.FromMilliseconds(300));

        // 2. 异步下发 PLC（不等待）
        _ = WriteToPlcAsync(tagName, value);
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

        // 1. 乐观更新缓存 + 写入抑制
        _tagCache.SetWithSuppress(tagName, value, TimeSpan.FromMilliseconds(300));

        // 2. 异步下发 PLC（不等待）
        _ = WriteToPlcAsync(tagName, value);
    }

    private async Task WriteToPlcAsync(string tagName, object value)
    {
        try
        {
            // 查找驱动
            if (_deviceManager == null || _tagDeviceMap == null) return;
            if (!_tagDeviceMap.TryGetValue(tagName, out var deviceId)) return;
            var driver = _deviceManager.Get(deviceId);
            if (driver == null) return;

            // 获取 DataType 与 PLC 地址：优先用 _tagDefs 中的定义（变量名→真实地址），回退到缓存中的类型
            var dataType = _tagCache!.Get(tagName).DataType;
            var address = tagName; // FullName 兜底（虚拟 Tag 无映射时退化为变量名）
            if (_tagDefs?.TryGetValue(tagName, out var def) == true)
            {
                dataType = def.DataType;
                if (!string.IsNullOrEmpty(def.Address))
                    address = def.Address;
            }
            await driver.WriteAsync(address, value, dataType).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "ScriptHost async PLC write failed: {TagName}", tagName);
        }
    }

    /// <summary>切换画面</summary>
    public void NavigateTo(string screenId)
    {
        if (_navigateAction != null)
            _ = _navigateAction(screenId);
    }

    /// <summary>输出日志</summary>
    public void Log(string message)
    {
        Logger.Info("[Script] {Message}", message);
    }
}
