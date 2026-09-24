namespace Hmi.Automation;

/// <summary>把「变量名」或「deviceId|address」解析成 (deviceId, 缓存键)。</summary>
/// <remarks>
/// 与 <c>IHasDataBinding.GetBindingKey()</c> 的语义严格一致：只有显式指定设备时才加前缀，
/// 否则用工程默认设备——不一致会导致写入落到错误的驱动上（值"写进去了"但 PLC 没变）。
/// </remarks>
public static class WriteTargetResolver
{
    public static (string DeviceId, string CacheKey) Resolve(string tagOrKey, string defaultDeviceId)
    {
        var idx = tagOrKey.IndexOf('|');
        if (idx > 0 && idx < tagOrKey.Length - 1)
            return (tagOrKey[..idx], tagOrKey);

        return (defaultDeviceId, tagOrKey);
    }
}
