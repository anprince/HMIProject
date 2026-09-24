namespace Hmi.Core;

/// <summary>
/// PLC 协议级块读上限的唯一事实来源。
/// <para>
/// 驱动侧（<c>Hmi.Drivers.HslDeviceDriver</c>）与配置期估算侧（<c>Hmi.Engine.ScanBudgetAdvisor</c>、
/// Studio 变量管理提示）共用本表，避免"实际合并上限"与"估算上限"两套数字漂移。
/// </para>
/// <para>依据（均可查证，不臆造）：</para>
/// <list type="bullet">
/// <item>信捷内部协议：单次字读 120 字、位读 1920 点（HSL <c>XinJEHelper.BuildReadCommand</c> 的
/// <c>SplitIntegerToArray(length, isBit ? 1920 : 120)</c>）；D 寄存器在 10000 处换编码段，不可跨段合并。</item>
/// <item>Modbus 规约：单次读 125 个寄存器，取 120 留余量（信捷/汇川走 Modbus 时同样适用）。</item>
/// <item>其余品牌沿用默认上限，未做协议实测 —— 保持现状，不写不准确的数字。</item>
/// </list>
/// <para>
/// 字序（<see cref="WordOrder"/>）同样按品牌在此声明，依据是各 PLC 网类在 HSL 源码里的 <c>ByteTransform</c>：
/// 信捷/汇川/Modbus TCP 为 <c>DataFormat.CDAB</c>（字内大端、低字在前）；西门子 S7 为
/// <c>ReverseBytesTransform()</c> 即 <c>ABCD</c>（纯大端）；三菱 FX、松下 MEWTOCOL 为
/// <c>RegularByteTransform()</c> 的默认值 <c>DCBA</c>（纯小端）。合并块读拿到的原始字节按本表解码；
/// 漏声明会退回默认 DCBA，把大端字节解成字节互换的值（实测：信捷写 1234 读回 -11772）。
/// </para>
/// </summary>
public static class PlcProtocolLimits
{
    public static DriverCapabilities ForPlcType(PlcType plcType) => plcType switch
    {
        PlcType.XinJE => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false,
            MaxBlockReadWords: 120, MaxBlockReadBits: 1920, AddressBlockBoundary: 10000,
            WordOrder: WordOrder.CDAB),
        PlcType.ModbusTcp or PlcType.Inovance => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false,
            MaxBlockReadWords: 120,
            WordOrder: WordOrder.CDAB),
        PlcType.Siemens => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false,
            WordOrder: WordOrder.ABCD),
        // 三菱 FX（A-1E/MC）与松下 MEWTOCOL 走 RegularByteTransform() 的默认 DataFormat.DCBA（纯小端），
        // 与 DriverCapabilities 的默认值一致，故不显式声明。
        _ => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false)
    };
}
