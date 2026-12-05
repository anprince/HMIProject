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
    /// <summary>
    /// 设备级能力入口：汇川按显式协议区分字序（Easy 原生协议与 Modbus 的字序口径不同），
    /// 其余品牌等价于 <see cref="ForPlcType"/>。
    /// <para>
    /// Easy 原生协议按"小端直读"（DCBA）处理——依据是第三方对 12939 私有报文的描述与
    /// HSL <c>InovanceEasyNet</c> 的地址/报文口径，<b>尚未真机或抓包复核</b>，现场首次接入需验证；
    /// 块读上限暂无协议实测数据，沿用 Modbus 的 120 字保守值。
    /// </para>
    /// </summary>
    public static DriverCapabilities ForDevice(DeviceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var capabilities = ForPlcType(config.PlcType);
        if (config.PlcType != PlcType.Inovance) return capabilities;

        return InovanceProtocolResolver.ResolveProtocol(config) == InovanceProtocol.InovanceEasyNet
            ? capabilities with { WordOrder = WordOrder.DCBA }
            : capabilities;
    }

    public static DriverCapabilities ForPlcType(PlcType plcType) => plcType switch
    {
        PlcType.XinJE => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false,
            MaxBlockReadWords: 120, MaxBlockReadBits: 1920, AddressBlockBoundary: 10000,
            WordOrder: WordOrder.CDAB),
        // Modbus 规约：单次读 2000 个线圈、125 个寄存器；取 1920 / 120 留余量。
        // 位块上限不设会回落到 MaxBatchSize(256)，汇川报警数组 400 点会被拆成 2 次读。
        PlcType.ModbusTcp or PlcType.Inovance => new DriverCapabilities(
            SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false,
            MaxBlockReadWords: 120, MaxBlockReadBits: 1920,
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
