using System.IO;
using System.Text.Json;

namespace Hmi.ProjectGeneration;

/// <summary>
/// 地址映射配置（<c>Config/address-map.json</c>）。
/// <para>
/// Easy 原生协议用 <see cref="BitPrefix"/>/<see cref="WordPrefix"/>/<see cref="HexPad"/>；
/// Modbus 协议用 <see cref="Regions"/>（为空时用 <c>ModbusAddressMapper.DefaultRegions</c> 内置表）。
/// </para>
/// </summary>
public sealed class AddressMapOptions
{
    public string Protocol { get; set; } = "InovanceEasyNet";
    public string BitPrefix { get; set; } = "UB";
    public string WordPrefix { get; set; } = "UW";
    public int HexPad { get; set; } = 7;
    public Dictionary<string, string> ManualOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int SkipAggregatesOverBits { get; set; } = 256;
    public int ExpandAlarmArrayElements { get; set; } = 100;
    public string Note { get; set; } = "";

    /// <summary>Modbus 分区表；空列表 = 使用内置默认表。现场可改这里修正 B/S 区等不确定项。</summary>
    public List<ModbusRegionOptions> Regions { get; set; } = new();

    /// <summary>字数组元素类型规则：键为变量名前缀（不区分大小写），值为 DataType 名称。</summary>
    public Dictionary<string, string> ArrayTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>未命中任何前缀规则时的字数组元素类型。</summary>
    public string DefaultWordArrayType { get; set; } = "Int16";

    /// <summary>是否把窗口宽度 &gt; 32 位的数组按元素展开（轴实时数据/点位表/产量表依赖此开关）。</summary>
    public bool ExpandWordArrays { get; set; } = true;

    /// <summary>单个数组最多展开的元素个数，超出按「复合结构」跳过，避免误拆结构体。</summary>
    public int MaxWordArrayElements { get; set; } = 200;

    /// <summary>X/Y 位区打包字节（如 <c>X_In0</c> 位宽 8）是否按位逐点展开。</summary>
    public bool ExpandPackedBits { get; set; } = true;

    /// <summary>打包位展开的元素上限（超过视为结构体，不展开）。</summary>
    public int MaxPackedBitElements { get; set; } = 64;

    public static AddressMapOptions Load(string path)
    {
        if (!File.Exists(path))
            return new AddressMapOptions();

        var json = File.ReadAllText(path);
        var options = JsonSerializer.Deserialize<AddressMapOptions>(json, ImportOptions.JsonSettings)
                      ?? new AddressMapOptions();
        options.ManualOverrides = new Dictionary<string, string>(
            options.ManualOverrides ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        options.ArrayTypes = new Dictionary<string, string>(
            options.ArrayTypes ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        options.Regions ??= new List<ModbusRegionOptions>();
        return options;
    }
}

/// <summary>Modbus 分区配置项（十六进制文本，如 <c>"0x400000"</c>）。</summary>
public sealed class ModbusRegionOptions
{
    public string Prefix { get; set; } = "";
    public string Start { get; set; } = "0x0";
    public string End { get; set; } = "0x0";

    /// <summary>1 = 位区（1 单位 = 1 位）；16 = 字区（16 单位 = 1 个寄存器）。</summary>
    public int UnitsPerElement { get; set; } = 1;

    /// <summary>位区编号是否按八进制表示（汇川 X/Y 区为八进制）。</summary>
    public bool OctalIndex { get; set; }

    /// <summary>是否位区。</summary>
    public bool BitArea { get; set; }

    public bool Enabled { get; set; } = true;
}
