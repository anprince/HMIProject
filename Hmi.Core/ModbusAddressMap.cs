using System.Globalization;
using System.Text.RegularExpressions;

namespace Hmi.Core;

/// <summary>
/// Modbus 分区定义：<see cref="Start"/>/<see cref="End"/> 为绝对地址闭开区间；
/// <see cref="UnitsPerElement"/>=1 表示位区（1 个地址单位 = 1 个软元件位），16 表示字区（16 个单位 = 1 个寄存器）。
/// </summary>
public readonly record struct ModbusAddressRegion(
    string Prefix,
    int Start,
    int End,
    int UnitsPerElement,
    bool OctalIndex,
    bool IsBitArea)
{
    /// <summary>绝对地址是否落在本分区。</summary>
    public bool Contains(int absolute) => absolute >= Start && absolute < End;
}

/// <summary>
/// AutoShop 绝对地址（<c>0X…</c>）→ 汇川 Modbus 软元件名（<c>M0</c>/<c>D1500</c>/<c>R15050</c>/<c>X10</c>）的换算规则。
/// <para>
/// 依据（可查证，非臆测）：<c>M = abs - 0x100000</c>、<c>D = (abs - 0x400000) / 16</c>、<c>R = (abs - 0x500000) / 16</c>、
/// X/Y 按八进制编号。已由 <c>StartButton_HMI=0X100000→M0</c>、<c>AutoMode=0X10000B→M11</c>、
/// <c>总颗数=0X405DC0→D1500</c>、<c>A颗数=0X405F00→D1520</c>、<c>A0_SetPos=0X503E80→R1000</c>、
/// <c>A10_SetPos=0X50BB80→R3000</c> 交叉验证，并与 PLC 自带 Modbus 从站表 <c>TcpModbusConfig.cfg</c>（D1500–D1539、M11）
/// 及 PLC 全局变量表 <c>系统变量.gvt</c>（<c>Manu_Auto_HMI→D0</c>、<c>Alarm_0→M6000</c>）一致。
/// </para>
/// <para>
/// <b>待现场确认</b>：<c>0x200000</c> 区按 <c>B</c> 处理（变量表里只有 A*_PosOK 位数组）。
/// 本类不引用任何第三方库，可供导入器、Studio 与 Runtime 共用。
/// </para>
/// </summary>
public static partial class ModbusAddressMap
{
    /// <summary>FB 实例数据区起始：Modbus 无任何软元件可映射。</summary>
    public const int FbRegionStart = 0x2000000;

    public const string ReasonFbRegion = "FB 实例数据区（绝对地址 ≥ 0x2000000），Modbus 无对应软元件";
    public const string ReasonUnknownRegion = "绝对地址不在已定义的 Modbus 分区内";
    public const string ReasonMalformed = "不是 AutoShop 绝对地址（0X…）";

    /// <summary>内置默认分区表。</summary>
    public static readonly IReadOnlyList<ModbusAddressRegion> DefaultRegions = new[]
    {
        new ModbusAddressRegion("X", 0x000000, 0x080000, 1, OctalIndex: true, IsBitArea: true),
        new ModbusAddressRegion("Y", 0x080000, 0x100000, 1, OctalIndex: true, IsBitArea: true),
        new ModbusAddressRegion("M", 0x100000, 0x180000, 1, OctalIndex: false, IsBitArea: true),
        new ModbusAddressRegion("B", 0x200000, 0x280000, 1, OctalIndex: false, IsBitArea: true),
        new ModbusAddressRegion("D", 0x400000, 0x500000, 16, OctalIndex: false, IsBitArea: false),
        new ModbusAddressRegion("R", 0x500000, 0x600000, 16, OctalIndex: false, IsBitArea: false),
    };

    [GeneratedRegex(@"^(?:X|Y|M|B|S|D|R)\d+(?:\.\d+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ModbusAddressRegex();

    [GeneratedRegex(@"^0X([0-9A-Fa-f]{1,8})$", RegexOptions.Compiled)]
    private static partial Regex AbsoluteAddressRegex();

    /// <summary>绝对地址 + 位宽 → 软元件名；<paramref name="regions"/> 为空时用 <see cref="DefaultRegions"/>。</summary>
    public static bool TryMap(IReadOnlyList<ModbusAddressRegion>? regions, string absoluteAddress,
        int bitWidth, out string address, out string? error)
    {
        address = string.Empty;
        error = null;

        if (!TryParseAbsolute(absoluteAddress, out var absolute))
        {
            error = ReasonMalformed;
            return false;
        }

        if (absolute >= FbRegionStart)
        {
            error = ReasonFbRegion;
            return false;
        }

        var table = regions is { Count: > 0 } ? regions : DefaultRegions;
        if (RegionOf(table, absolute) is not { } target)
        {
            error = ReasonUnknownRegion;
            return false;
        }

        var offset = absolute - target.Start;

        if (target.UnitsPerElement <= 1)
        {
            if (bitWidth > 1)
            {
                error = $"位区打包变量（位宽 {bitWidth}），需先按位展开";
                return false;
            }

            var index = target.OctalIndex
                ? Convert.ToString(offset, 8)
                : offset.ToString(CultureInfo.InvariantCulture);
            address = target.Prefix + index;
            return true;
        }

        var word = offset / target.UnitsPerElement;
        var bit = offset % target.UnitsPerElement;

        if (bit != 0 && bitWidth > 1)
        {
            error = $"字区地址未按 {target.UnitsPerElement} 个单位对齐（偏移 {bit}）";
            return false;
        }

        address = bitWidth == 1
            ? string.Create(CultureInfo.InvariantCulture, $"{target.Prefix}{word}.{bit}")
            : target.Prefix + word.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>校验软元件名是否符合汇川 Modbus 地址语法（<c>D100</c>/<c>D100.5</c>/<c>M6000</c>）。</summary>
    public static bool IsWellFormed(string address)
        => !string.IsNullOrWhiteSpace(address) && ModbusAddressRegex().IsMatch(address.Trim());

    /// <summary>绝对地址是否落在位区。</summary>
    public static bool IsBitArea(IReadOnlyList<ModbusAddressRegion>? regions, string absoluteAddress)
    {
        if (!TryParseAbsolute(absoluteAddress, out var absolute)) return false;
        var table = regions is { Count: > 0 } ? regions : DefaultRegions;
        return RegionOf(table, absolute) is { IsBitArea: true };
    }

    /// <summary>数组元素在绝对地址空间的步长：位区 1，字区为 1 个寄存器的单位数（16）。</summary>
    public static int ElementStride(IReadOnlyList<ModbusAddressRegion>? regions, string absoluteAddress)
    {
        if (!TryParseAbsolute(absoluteAddress, out var absolute)) return 0;
        var table = regions is { Count: > 0 } ? regions : DefaultRegions;
        var region = RegionOf(table, absolute);
        return region is null ? 0 : Math.Max(1, region.Value.UnitsPerElement);
    }

    /// <summary>映射规则的一句话描述。</summary>
    public static string Describe(IReadOnlyList<ModbusAddressRegion>? regions)
    {
        var table = regions is { Count: > 0 } ? regions : DefaultRegions;
        return "绝对地址 → Modbus 软元件名：" + string.Join("、", table.Select(r =>
            $"{r.Prefix}=0x{r.Start:X6}~0x{r.End - 1:X6}" +
            (r.UnitsPerElement <= 1
                ? (r.OctalIndex ? "（位，八进制编号）" : "（位）")
                : $"（{r.UnitsPerElement} 单位/字）"))) +
            "；≥0x2000000 为 FB 实例数据区，不可映射。";
    }

    private static ModbusAddressRegion? RegionOf(IReadOnlyList<ModbusAddressRegion> table, int absolute)
    {
        foreach (var region in table)
        {
            if (region.Contains(absolute)) return region;
        }
        return null;
    }

    private static bool TryParseAbsolute(string absoluteAddress, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(absoluteAddress)) return false;
        var match = AbsoluteAddressRegex().Match(absoluteAddress.Trim());
        if (!match.Success) return false;
        value = int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return true;
    }
}
