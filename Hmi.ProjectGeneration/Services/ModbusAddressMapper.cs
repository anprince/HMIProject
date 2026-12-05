using System.Globalization;
using Hmi.Core;
using Hmi.ProjectGeneration;

namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// 导入器侧的 Modbus 地址映射器：把 <see cref="AddressMapOptions"/> 里的分区配置转成
/// <see cref="ModbusAddressRegion"/> 列表，换算逻辑全部委托给 <see cref="ModbusAddressMap"/>（Hmi.Core，可单测）。
/// </summary>
public sealed class ModbusAddressMapper : IAbsoluteAddressMapper
{
    /// <summary>FB 实例数据区起始：Modbus 无任何软元件可映射。</summary>
    public const int FbRegionStart = ModbusAddressMap.FbRegionStart;

    public const string ReasonFbRegion = ModbusAddressMap.ReasonFbRegion;
    public const string ReasonUnknownRegion = ModbusAddressMap.ReasonUnknownRegion;
    public const string ReasonMalformed = ModbusAddressMap.ReasonMalformed;

    /// <summary>内置默认分区表（与 <see cref="ModbusAddressMap.DefaultRegions"/> 同一份）。</summary>
    public static IReadOnlyList<ModbusAddressRegion> DefaultRegions => ModbusAddressMap.DefaultRegions;

    private readonly IReadOnlyList<ModbusAddressRegion> _regions;

    public ModbusAddressMapper(IEnumerable<ModbusAddressRegion>? regions = null)
    {
        var list = regions?.Where(r => !string.IsNullOrWhiteSpace(r.Prefix)).ToList();
        _regions = list is { Count: > 0 } ? list : ModbusAddressMap.DefaultRegions;
    }

    /// <summary>从配置构造：<c>regions</c> 为空时退回内置默认表。</summary>
    public static ModbusAddressMapper FromOptions(AddressMapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Regions.Count == 0) return new ModbusAddressMapper();

        var regions = new List<ModbusAddressRegion>();
        foreach (var item in options.Regions)
        {
            if (string.IsNullOrWhiteSpace(item.Prefix)) continue;
            if (!item.Enabled) continue;
            regions.Add(new ModbusAddressRegion(
                item.Prefix.Trim().ToUpperInvariant(),
                ParseHex(item.Start),
                ParseHex(item.End),
                Math.Max(1, item.UnitsPerElement),
                item.OctalIndex,
                item.BitArea));
        }

        return new ModbusAddressMapper(regions);
    }

    public IReadOnlyList<ModbusAddressRegion> Regions => _regions;

    public bool TryMap(string absoluteAddress, int bitWidth, out string address, out string? error)
        => ModbusAddressMap.TryMap(_regions, absoluteAddress, bitWidth, out address, out error);

    public bool IsWellFormed(string address) => ModbusAddressMap.IsWellFormed(address);

    public bool IsBitArea(string absoluteAddress) => ModbusAddressMap.IsBitArea(_regions, absoluteAddress);

    public int ElementStride(string absoluteAddress) => ModbusAddressMap.ElementStride(_regions, absoluteAddress);

    public string Describe() => ModbusAddressMap.Describe(_regions);

    private static int ParseHex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var value = text.Trim();
        if (value.StartsWith("0X", StringComparison.OrdinalIgnoreCase)) value = value[2..];
        return int.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}
