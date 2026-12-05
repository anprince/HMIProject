using Hmi.Core;

namespace Hmi.ProjectGeneration.Services;

/// <summary>按显式协议创建地址映射器。协议与映射器名称一一对应，不按系列推断。</summary>
public static class AddressMapperFactory
{
    public static IAbsoluteAddressMapper Create(InovanceProtocol protocol, AddressMapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return protocol switch
        {
            InovanceProtocol.InovanceEasyNet => new EasyAddressMapper(
                options.BitPrefix, options.WordPrefix, options.HexPad, options.ManualOverrides),
            InovanceProtocol.InovanceTcpNet => ModbusAddressMapper.FromOptions(options),
            _ => throw new InvalidOperationException($"不支持的汇川协议：{protocol}")
        };
    }

    /// <summary>配置里的协议名解析；与设备协议不一致时直接报错，避免生成出与设备不匹配的地址。</summary>
    public static void EnsureConsistent(string? addressMapProtocol, InovanceProtocol deviceProtocol)
    {
        if (string.IsNullOrWhiteSpace(addressMapProtocol)) return;
        if (!Enum.TryParse<InovanceProtocol>(addressMapProtocol.Trim(), true, out var parsed))
            throw new InvalidOperationException(
                $"address-map.json 的 protocol=\"{addressMapProtocol}\" 无法识别（可选 InovanceEasyNet / InovanceTcpNet）");
        if (parsed != deviceProtocol)
            throw new InvalidOperationException(
                $"address-map.json 的 protocol=\"{parsed}\" 与设备协议 \"{deviceProtocol}\" 不一致；两处必须相同");
    }
}

/// <summary>跳过原因分类，用于校验清单分组统计。</summary>
public static class SkipCategories
{
    /// <summary>FB 实例数据区（Modbus 不可寻址）。</summary>
    public const string FbRegion = "FB 实例数据区";

    /// <summary>绝对地址不在任何已定义分区。</summary>
    public const string UnknownRegion = "未定义分区";

    /// <summary>字区地址未按 16 个单位对齐。</summary>
    public const string Unaligned = "字区未对齐";

    /// <summary>位区打包变量（位宽 &gt; 1 且无法展开）。</summary>
    public const string PackedBit = "位区打包变量";

    /// <summary>超出展开上限的复合结构/数组。</summary>
    public const string Aggregate = "复合/超宽结构";

    /// <summary>地址字段本身不是 0X 绝对地址。</summary>
    public const string Malformed = "地址格式非法";

    /// <summary>其他。</summary>
    public const string Other = "其它";
}
