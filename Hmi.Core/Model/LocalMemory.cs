namespace Hmi.Core;

/// <summary>
/// 本机内存（SHModbusPro）驱动常量定义。
/// 每个 HMI 工程默认带一块本机内存区间（X/Y/M/D 四种区），运行时通过本地驱动
/// <c>ModbusProDriver</c>（DriverId = <see cref="DeviceId"/>）读写，无需外部 PLC。
/// 此常量集中定义，供 Studio（变量表/属性面板设备选择）与 Runtime（驱动注册）复用，
/// 避免"ModbusPro"字符串散落各处导致大小写/拼写不一致而无法命中驱动。
/// </summary>
public static class LocalMemory
{
    /// <summary>本机内存驱动的设备标识（与 <c>ModbusProDriver</c> 默认 driverId 一致，大小写敏感）。</summary>
    public const string DeviceId = "ModbusPro";

    /// <summary>设备下拉中展示的用户可见名称。</summary>
    public const string DisplayName = "HMIDevice";

    /// <summary>本机内存支持的区域前缀提示（位区 X/Y/M、字区 D）。</summary>
    public const string AddressHint = "本机内存地址：X/Y/M 位区或 D 字区，例如 D100、X5、M20";

    /// <summary>判断指定设备 ID 是否为本机内存驱动。</summary>
    public static bool IsLocalMemory(string? deviceId)
        => string.Equals(deviceId, DeviceId, System.StringComparison.Ordinal);
}
