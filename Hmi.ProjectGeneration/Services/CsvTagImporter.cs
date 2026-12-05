using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Hmi.Core;
using Hmi.ProjectGeneration;

namespace Hmi.ProjectGeneration.Services;

public sealed class ImportedTag
{
    public string Name { get; init; } = "";
    public string AbsoluteAddress { get; init; } = "";

    /// <summary>映射后的标签地址（Easy 原生：<c>UB/UW…</c>；Modbus：<c>M6000</c>/<c>D1500</c>…）。</summary>
    public string Address { get; init; } = "";

    public int BitWidth { get; init; }
    public DataType DataType { get; init; }
    public string Group { get; init; } = "";
    public string? Comment { get; init; }
    public ScanClass Scan { get; set; } = ScanClass.Event;
    public bool Expanded { get; init; }
}

public sealed class SkippedVariable
{
    public string Name { get; init; } = "";
    public string AbsoluteAddress { get; init; } = "";
    public int BitWidth { get; init; }
    public string Reason { get; init; } = "";

    /// <summary>跳过原因分类（见 <see cref="SkipCategories"/>），用于清单分组统计。</summary>
    public string Category { get; init; } = SkipCategories.Other;
}

public sealed class TagImportResult
{
    public List<ImportedTag> Tags { get; } = new();
    public List<SkippedVariable> Skipped { get; } = new();
    public Dictionary<string, string> HmiCommentsByAddress { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SourceRows { get; set; }
    public int AlarmTags { get; set; }
    public int ExpandedArrays { get; set; }
    public int ExpandedWordArrays { get; set; }
    public int ExpandedPackedBits { get; set; }

    /// <summary>地址字段不是 0X 绝对地址的行（多为 AutoShop 导出时被换行拆断的注释残片）。</summary>
    public int MalformedRows { get; set; }

    /// <summary>按跳过分类汇总数量。</summary>
    public IReadOnlyDictionary<string, int> SkippedByCategory
        => Skipped.GroupBy(s => s.Category, StringComparer.Ordinal)
                  .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
}

/// <summary>
/// 解析 AutoShop 的 VarNameAndAddr.csv（PLC 变量表）为主数据源，
/// 用 HMI 变量表补充同名的数据类型与中文注释。
/// <para>
/// 地址生成交给 <see cref="IAbsoluteAddressMapper"/>（Easy 原生 UB/UW 或 Modbus 软元件名）；
/// 另外负责三类展开：报警位数组、位区打包字节、字数组（轴实时数据/点位表/产量表）。
/// </para>
/// </summary>
public sealed class CsvTagImporter
{
    private sealed class HmiVariableInfo
    {
        public string Name { get; init; } = "";
        public string TypeName { get; init; } = "";
        public string Comment { get; init; } = "";
        public string Address { get; init; } = "";
    }

    private static readonly Regex AlarmArrayRegex = new(@"^Alarm_[0-3]$", RegexOptions.Compiled);

    /// <summary>轴点位表命名：<c>A0_SetPos</c>…<c>A31_SetPos</c>（100 个 Float）。</summary>
    private static readonly Regex AxisSetPosRegex = new(@"^A\d+_SetPos$", RegexOptions.Compiled);

    private readonly ImportOptions _options;
    private readonly AddressMapOptions _addressMap;
    private readonly AlarmTextOptions _alarmTexts;
    private readonly IAbsoluteAddressMapper _mapper;
    private readonly Dictionary<string, HmiVariableInfo> _hmiByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _hmiCommentByAddress = new(StringComparer.OrdinalIgnoreCase);

    public CsvTagImporter(ImportOptions options, AddressMapOptions addressMap,
        IAbsoluteAddressMapper mapper, AlarmTextOptions? alarmTexts = null)
    {
        _options = options;
        _addressMap = addressMap;
        _mapper = mapper;
        _alarmTexts = alarmTexts ?? new AlarmTextOptions();
    }

    public TagImportResult Import()
    {
        LoadHmiVariables(_options.Source.HmiVariableCsv);

        var result = new TagImportResult();
        foreach (var line in ReadLines(_options.Source.PlcVariableCsv))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = SplitTsv(line);
            if (parts.Length < 2) continue;

            var name = parts[0].Trim();
            var absolute = parts[1].Trim();
            var comment = parts.Length > 2 ? parts[2].Trim() : "";
            var width = EasyAddressMapper.InferBitWidth(parts.Length > 3 ? parts[3].Trim() : "", 16);

            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(absolute))
                continue;

            result.SourceRows++;

            if (AlarmArrayRegex.IsMatch(name) && width >= 2 && _options.Alarm.ExpandAlarmArrays)
            {
                ExpandAlarmArray(result, name, absolute, width);
                continue;
            }

            // 区域探测：落在不可映射区（如 FB 实例数据区）的变量整条跳过，
            // 避免先展开成上千个元素再逐条失败，把清单淹掉。
            if (!_mapper.TryMap(absolute, 1, out _, out var regionError))
            {
                if (!absolute.StartsWith("0X", StringComparison.OrdinalIgnoreCase))
                {
                    result.MalformedRows++;
                    continue;
                }

                AddSkipped(result, name, absolute, width,
                    regionError ?? "地址映射失败", Classify(regionError));
                continue;
            }

            // 100/200 位这类“位数组”不是合法的单值类型；按位展开成独立 Bool 变量。
            // 16 的整数倍通常是字数组/字符串（如 当前配方名 160 位），继续走后面的展开/单值路径。
            if (width > 32 && width <= _addressMap.SkipAggregatesOverBits && width % 16 != 0 &&
                !name.Contains('名') && !name.Contains("配方"))
            {
                ExpandBoolArray(result, name, absolute, width, comment);
                continue;
            }

            // 位区里的打包字节（X_In0/Y_Out0 位宽 8）拆成逐点线圈，注释取参考图配置表。
            if (_addressMap.ExpandPackedBits && width > 1 &&
                width <= Math.Max(1, _addressMap.MaxPackedBitElements) &&
                _mapper.IsBitArea(absolute))
            {
                ExpandPackedBits(result, name, absolute, width, comment);
                continue;
            }

            // 字数组（轴实时数据、点位表、产量/颗数表）：宽度 > 32 位且能整除元素位宽。
            if (_addressMap.ExpandWordArrays && width > 32 && !IsAggregateName(name) &&
                TryResolveArrayElementType(name, out var elementType) &&
                TryResolveArrayCount(width, elementType, out var count) &&
                count is >= 2 && count <= Math.Max(2, _addressMap.MaxWordArrayElements))
            {
                ExpandWordArray(result, name, absolute, count, elementType, comment);
                continue;
            }

            if (width > _addressMap.SkipAggregatesOverBits)
            {
                AddSkipped(result, name, absolute, width,
                    $"复合/数组变量（{width} 位），未拆解；需要按结构体定义单独配置",
                    SkipCategories.Aggregate);
                continue;
            }

            TryCreateTag(result, name, absolute, width, comment, expanded: false);
        }

        return result;
    }

    // ───────────────────────────── 展开 ─────────────────────────────

    private void ExpandBoolArray(TagImportResult result, string name, string absolute, int width, string comment)
    {
        if (!TryParseAbsolute(absolute, out var baseAddress))
        {
            AddSkipped(result, name, absolute, width, "位数组基地址无法解析", SkipCategories.Malformed);
            return;
        }

        for (var i = 0; i < width; i++)
        {
            var elementAddress = $"0X{baseAddress + i:X7}";
            if (!_mapper.TryMap(elementAddress, 1, out var address, out var error))
            {
                AddSkipped(result, $"{name}[{i}]", elementAddress, 1,
                    error ?? "地址映射失败", Classify(error));
                continue;
            }

            var elementComment = string.IsNullOrWhiteSpace(comment) ? null : $"{comment} #{i}";
            result.Tags.Add(new ImportedTag
            {
                Name = $"{name}[{i}]",
                AbsoluteAddress = elementAddress,
                Address = address,
                BitWidth = 1,
                DataType = DataType.Bool,
                Group = ResolveGroup(name),
                Comment = elementComment,
                Scan = ScanClass.Event,
                Expanded = true
            });
        }

        result.ExpandedArrays++;
    }

    /// <summary>位区打包字节 → 逐点 Bool（X/Y 区按八进制编号，注释取 <c>ioComments</c>）。</summary>
    private void ExpandPackedBits(TagImportResult result, string name, string absolute, int width, string comment)
    {
        if (!TryParseAbsolute(absolute, out var baseAddress))
        {
            AddSkipped(result, name, absolute, width, "位数组基地址无法解析", SkipCategories.Malformed);
            return;
        }

        for (var i = 0; i < width; i++)
        {
            var elementAddress = $"0X{baseAddress + i:X7}";
            if (!_mapper.TryMap(elementAddress, 1, out var address, out var error))
            {
                AddSkipped(result, $"{name}[{i}]", elementAddress, 1,
                    error ?? "地址映射失败", Classify(error));
                continue;
            }

            var elementComment = LookupIoComment(address)
                                 ?? (string.IsNullOrWhiteSpace(comment) ? null : $"{comment} #{i}");

            result.Tags.Add(new ImportedTag
            {
                Name = address,
                AbsoluteAddress = elementAddress,
                Address = address,
                BitWidth = 1,
                DataType = DataType.Bool,
                Group = ResolveGroup(name),
                Comment = elementComment,
                Scan = ScanClass.Event,
                Expanded = true
            });

            if (!string.IsNullOrWhiteSpace(elementComment))
                result.HmiCommentsByAddress[address] = elementComment;
        }

        result.ExpandedPackedBits++;
    }

    /// <summary>字数组 → <c>name[i]</c>；元素地址按一个寄存器占用的地址单位数步进。</summary>
    private void ExpandWordArray(TagImportResult result, string name, string absolute,
        int count, DataType elementType, string comment)
    {
        if (!TryParseAbsolute(absolute, out var baseAddress))
        {
            AddSkipped(result, name, absolute, 0, "数组基地址无法解析", SkipCategories.Malformed);
            return;
        }

        var stride = _mapper.ElementStride(absolute);
        if (stride <= 0) stride = 1;

        var elementBits = DataTypeBits(elementType);

        for (var i = 0; i < count; i++)
        {
            var elementAddress = $"0X{baseAddress + i * stride:X7}";
            if (!_mapper.TryMap(elementAddress, elementBits, out var address, out var error))
            {
                AddSkipped(result, $"{name}[{i}]", elementAddress, elementBits,
                    error ?? "地址映射失败", Classify(error));
                continue;
            }

            result.Tags.Add(new ImportedTag
            {
                Name = $"{name}[{i}]",
                AbsoluteAddress = elementAddress,
                Address = address,
                BitWidth = elementBits,
                DataType = elementType,
                Group = ResolveGroup(name),
                Comment = string.IsNullOrWhiteSpace(comment) ? null : $"{comment} #{i}",
                Scan = ScanClass.Event,
                Expanded = true
            });
        }

        result.ExpandedWordArrays++;
    }

    private void ExpandAlarmArray(TagImportResult result, string name, string absolute, int width)
    {
        var count = Math.Min(width, Math.Max(1, _addressMap.ExpandAlarmArrayElements));
        if (!TryParseAbsolute(absolute, out var baseAddress))
        {
            AddSkipped(result, name, absolute, width, "报警数组基地址无法解析", SkipCategories.Malformed);
            return;
        }

        var category = name switch
        {
            "Alarm_0" => "气缸报警",
            "Alarm_1" => "伺服报警",
            "Alarm_2" => "安全报警",
            _ => "其它报警"
        };

        for (var i = 0; i < count; i++)
        {
            var elementAddress = $"0X{baseAddress + i:X7}";
            if (!_mapper.TryMap(elementAddress, 1, out var address, out var error))
            {
                AddSkipped(result, $"{name}[{i}]", elementAddress, 1,
                    error ?? "地址映射失败", Classify(error));
                continue;
            }

            // 文本优先级：PLC 报警数组逐位原文 → 旧 HMI 表同地址注释 → 占位
            var comment = _alarmTexts.Get(name, i);
            if (string.IsNullOrWhiteSpace(comment))
            {
                comment = LookupHmiCommentByAddress(address);
                if (string.IsNullOrWhiteSpace(comment) || LooksLikeOtherMachine(comment))
                    comment = $"{category} #{i}";
            }

            result.Tags.Add(new ImportedTag
            {
                Name = $"{name}[{i}]",
                AbsoluteAddress = elementAddress,
                Address = address,
                BitWidth = 1,
                DataType = DataType.Bool,
                Group = "报警",
                Comment = comment,
                Scan = ScanClass.Event,
                Expanded = true
            });
            result.HmiCommentsByAddress[address] = comment;
            result.AlarmTags++;
        }

        result.ExpandedArrays++;
    }

    // ───────────────────────────── 单值 ─────────────────────────────

    private bool TryCreateTag(TagImportResult result, string name, string absolute, int width,
        string plcComment, bool expanded)
    {
        if (!_mapper.TryMap(absolute, width, out var address, out var error))
        {
            if (!absolute.Trim().StartsWith("0X", StringComparison.OrdinalIgnoreCase))
            {
                result.MalformedRows++;
                return false;
            }

            AddSkipped(result, name, absolute, width, error ?? "地址映射失败", Classify(error));
            return false;
        }

        if (!_mapper.IsWellFormed(address))
        {
            AddSkipped(result, name, absolute, width, $"生成的地址不合法：{address}", SkipCategories.Other);
            return false;
        }

        _hmiByName.TryGetValue(name, out var hmi);
        var comment = string.IsNullOrWhiteSpace(plcComment) ? hmi?.Comment : plcComment;
        if (LooksLikeOtherMachine(comment)) comment = "";

        var tag = new ImportedTag
        {
            Name = name,
            AbsoluteAddress = absolute,
            Address = address,
            BitWidth = width,
            DataType = InferDataType(name, comment, width, hmi?.TypeName),
            Group = ResolveGroup(name),
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            Scan = ScanClass.Event,
            Expanded = expanded
        };
        result.Tags.Add(tag);
        if (tag.Comment != null)
            result.HmiCommentsByAddress[address] = tag.Comment;
        return true;
    }

    // ───────────────────────────── 数组类型规则 ─────────────────────────────

    /// <summary>
    /// 字数组元素类型：先查 <c>address-map.json</c> 的 <c>arrayTypes</c> 前缀规则，
    /// 再按汇川 AutoShop 的命名习惯（<c>af*=Float</c>、<c>adi*=Int32</c>、<c>ai*=Int16</c>），最后取默认类型。
    /// </summary>
    private bool TryResolveArrayElementType(string name, out DataType type)
    {
        // 汇川点位表：A{轴序号}_SetPos 是 100 个 Float（200 字），不能用默认 Int16 拆成 200 个元素。
        if (AxisSetPosRegex.IsMatch(name))
        {
            type = DataType.Float;
            return true;
        }

        foreach (var pair in _addressMap.ArrayTypes)
        {
            if (string.IsNullOrWhiteSpace(pair.Key)) continue;
            if (name.StartsWith(pair.Key, StringComparison.OrdinalIgnoreCase) &&
                TryParseDataType(pair.Value, out type))
                return true;
        }

        if (name.StartsWith("adi", StringComparison.OrdinalIgnoreCase))
        {
            type = DataType.Int32;
            return true;
        }

        if (name.StartsWith("ai", StringComparison.OrdinalIgnoreCase))
        {
            type = DataType.Int16;
            return true;
        }

        if (name.StartsWith("af", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("aSetTorque", StringComparison.OrdinalIgnoreCase))
        {
            type = DataType.Float;
            return true;
        }

        return TryParseDataType(_addressMap.DefaultWordArrayType, out type);
    }

    private static bool TryParseDataType(string? text, out DataType type)
    {
        type = DataType.Int16;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!Enum.TryParse(text.Trim(), ignoreCase: true, out type)) return false;
        return Enum.IsDefined(type);
    }

    private static bool TryResolveArrayCount(int width, DataType elementType, out int count)
    {
        var bits = DataTypeBits(elementType);
        count = bits > 0 ? width / bits : 0;
        return bits > 0 && width % bits == 0;
    }

    private static int DataTypeBits(DataType type) => type switch
    {
        DataType.Bool => 1,
        DataType.Byte => 8,
        DataType.Int16 or DataType.UInt16 => 16,
        DataType.Int32 or DataType.UInt32 or DataType.Float => 32,
        DataType.Int64 or DataType.UInt64 or DataType.Double => 64,
        _ => 0
    };

    /// <summary>名称带“名/配方/结构体”特征的变量不按数值数组拆解。</summary>
    private static bool IsAggregateName(string name)
        => name.Contains('名') || name.Contains("配方") || name.Contains('.') && name.StartsWith("A", StringComparison.OrdinalIgnoreCase);

    // ───────────────────────────── 数据类型 ─────────────────────────────

    private static DataType InferDataType(string name, string? comment, int width, string? hmiType)
    {
        if (!string.IsNullOrWhiteSpace(hmiType) && TryMapHmiType(hmiType, width, out var fromHmi))
            return fromHmi;

        if (width <= 1) return DataType.Bool;
        if (width <= 8) return DataType.Byte;
        if (width <= 16) return DataType.Int16;
        if (width <= 32) return LooksFloat(name, comment) ? DataType.Float : DataType.Int32;
        if (width <= 64) return DataType.Int64;
        return DataType.String;
    }

    private static bool TryMapHmiType(string typeName, int width, out DataType type)
    {
        type = DataType.Int16;
        var normalized = typeName.Trim();
        if (normalized.Equals("Bool", StringComparison.OrdinalIgnoreCase) && width == 1)
        {
            type = DataType.Bool;
            return true;
        }
        if (normalized.Equals("Int16", StringComparison.OrdinalIgnoreCase) && width <= 16)
        {
            type = DataType.Int16;
            return true;
        }
        if (normalized.Equals("UInt16", StringComparison.OrdinalIgnoreCase) && width <= 16)
        {
            type = DataType.UInt16;
            return true;
        }
        if (normalized.Equals("Int32", StringComparison.OrdinalIgnoreCase) && width <= 32)
        {
            type = DataType.Int32;
            return true;
        }
        if (normalized.Equals("UInt32", StringComparison.OrdinalIgnoreCase) && width <= 32)
        {
            type = DataType.UInt32;
            return true;
        }
        if (normalized.Equals("Int64", StringComparison.OrdinalIgnoreCase) && width <= 64)
        {
            type = DataType.Int64;
            return true;
        }
        if (normalized.Equals("UInt64", StringComparison.OrdinalIgnoreCase) && width <= 64)
        {
            type = DataType.UInt64;
            return true;
        }
        if (normalized.Equals("Float", StringComparison.OrdinalIgnoreCase) && width <= 32)
        {
            type = DataType.Float;
            return true;
        }
        if (normalized.Equals("Double", StringComparison.OrdinalIgnoreCase) && width <= 64)
        {
            type = DataType.Double;
            return true;
        }
        if (normalized.Equals("UInt8", StringComparison.OrdinalIgnoreCase) && width <= 8)
        {
            type = DataType.Byte;
            return true;
        }
        if (normalized.Equals("String", StringComparison.OrdinalIgnoreCase) && width >= 16)
        {
            type = DataType.String;
            return true;
        }
        return false;
    }

    private static bool LooksFloat(string name, string? comment)
    {
        var text = name + " " + comment;
        var keywords = new[]
        {
            "Position", "Velocity", "Torque", "Speed", "Offset", "Deviation", "Distance",
            "Angle", "Temperature", "Pressure", "Flow", "Current", "Voltage", "Scale",
            "位置", "速度", "力矩", "扭矩", "偏移", "偏差", "距离", "角度", "温度",
            "压力", "流量", "电流", "电压", "比例", "坐标"
        };
        return keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveGroup(string name)
    {
        if (name.StartsWith("Alarm_", StringComparison.OrdinalIgnoreCase)) return "报警";
        if (name.StartsWith("Axis[", StringComparison.OrdinalIgnoreCase)) return "轴参数";
        if (name.StartsWith("AxisG", StringComparison.OrdinalIgnoreCase)) return "轴控制";
        if (name.StartsWith("轴组", StringComparison.OrdinalIgnoreCase)) return "轴控制";
        if (name.StartsWith("Cylinder", StringComparison.OrdinalIgnoreCase)) return "气缸";
        if (name.StartsWith("X_In", StringComparison.OrdinalIgnoreCase)) return "输入IO";
        if (name.StartsWith("Y_Out", StringComparison.OrdinalIgnoreCase)) return "输出IO";
        if (name.StartsWith("CT记录", StringComparison.OrdinalIgnoreCase)) return "生产统计";
        if (name.StartsWith("ROBOT", StringComparison.OrdinalIgnoreCase)) return "机器人";
        if (name.Contains("配方", StringComparison.OrdinalIgnoreCase)) return "配方";
        if (name.Contains("光源", StringComparison.OrdinalIgnoreCase)) return "光源";
        if (name.Contains("轨道", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("皮带", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("一段", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("二段", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("三段", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("对接", StringComparison.OrdinalIgnoreCase)) return "轨道输送";
        if (name.StartsWith("ProductType", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("产品", StringComparison.OrdinalIgnoreCase)) return "产品配方";
        if (name.StartsWith("D8", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("M8", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("SM", StringComparison.OrdinalIgnoreCase)) return "系统寄存器";
        if (Regex.IsMatch(name, @"^A\d+\.")) return "轴控制";
        return "全局变量";
    }

    private static bool LooksLikeOtherMachine(string? text)
        => !string.IsNullOrWhiteSpace(text) &&
           (text.Contains("Tray", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("AGV", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("收板", StringComparison.OrdinalIgnoreCase));

    // ───────────────────────────── 辅助 ─────────────────────────────

    private static void AddSkipped(TagImportResult result, string name, string absolute, int width,
        string reason, string category)
        => result.Skipped.Add(new SkippedVariable
        {
            Name = name,
            AbsoluteAddress = absolute,
            BitWidth = width,
            Reason = reason,
            Category = category
        });

    private static string Classify(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return SkipCategories.Other;
        if (error.Contains("FB 实例数据区", StringComparison.Ordinal)) return SkipCategories.FbRegion;
        if (error.Contains("不在已定义的 Modbus 分区", StringComparison.Ordinal)) return SkipCategories.UnknownRegion;
        if (error.Contains("对齐", StringComparison.Ordinal)) return SkipCategories.Unaligned;
        if (error.Contains("位区打包", StringComparison.Ordinal)) return SkipCategories.PackedBit;
        if (error.Contains("不是 AutoShop", StringComparison.Ordinal)) return SkipCategories.Malformed;
        return SkipCategories.Other;
    }

    private string? LookupIoComment(string address)
        => _options.IoComments.TryGetValue(address, out var comment) && !string.IsNullOrWhiteSpace(comment)
            ? comment
            : null;

    private void LoadHmiVariables(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        var lines = ReadLines(path).ToList();
        var headerIndex = lines.FindIndex(l => l.Contains("名称", StringComparison.Ordinal) &&
                                               l.Contains("地址", StringComparison.Ordinal));
        if (headerIndex < 0) return;

        var header = SplitTsv(lines[headerIndex]);
        var nameIndex = Array.FindIndex(header, h => h.Trim() == "名称");
        var typeIndex = Array.FindIndex(header, h => h.Trim() == "数据类型");
        var addressIndex = Array.FindIndex(header, h => h.Trim() == "地址");
        var commentIndex = Array.FindIndex(header, h => h.Trim() == "注释");
        if (nameIndex < 0 || addressIndex < 0) return;

        for (var i = headerIndex + 1; i < lines.Count; i++)
        {
            var parts = SplitTsv(lines[i]);
            if (parts.Length <= Math.Max(nameIndex, addressIndex)) continue;
            var name = parts[nameIndex].Trim();
            var address = parts[addressIndex].Trim();
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(address)) continue;

            var normalized = EasyAddressMapper.NormalizeHmiAddress(address);
            var info = new HmiVariableInfo
            {
                Name = name,
                TypeName = typeIndex >= 0 && parts.Length > typeIndex ? parts[typeIndex].Trim() : "",
                Comment = commentIndex >= 0 && parts.Length > commentIndex ? parts[commentIndex].Trim() : "",
                Address = normalized
            };
            _hmiByName[name] = info;
            if (!string.IsNullOrEmpty(info.Comment))
                _hmiCommentByAddress[normalized] = info.Comment;
        }
    }

    /// <summary>
    /// 旧 HMI 表（威纶通工程）里的报警注释按 UB/UW 地址登记；
    /// Modbus 模式下标签是软元件名，无法直接对齐，故这里仅在 Easy 模式下有效。
    /// </summary>
    private string? LookupHmiCommentByAddress(string address)
    {
        var key = EasyAddressMapper.NormalizeHmiAddress(address);
        return _hmiCommentByAddress.TryGetValue(key, out var comment) ? comment : null;
    }

    private static bool TryParseAbsolute(string absolute, out int value)
    {
        value = 0;
        var text = absolute.Trim();
        if (!text.StartsWith("0X", StringComparison.OrdinalIgnoreCase))
            return false;
        return int.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static IEnumerable<string> ReadLines(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            yield break;

        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    /// <summary>制表符分隔解析，支持双引号包裹与 "" 转义。</summary>
    private static string[] SplitTsv(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == '\t' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields.ToArray();
    }
}
