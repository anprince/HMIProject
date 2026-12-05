using System.Globalization;
using System.Text.RegularExpressions;

namespace Hmi.Core;

/// <summary>
/// PLC 地址的「元素级偏移」算术——按数据类型宽度把元素序号换算成地址增量。
/// </summary>
/// <remarks>
/// 用途：控件的「直接地址 + 地址偏移」功能（同一基地址的一组控件指向数组不同元素，
/// 或运行时随索引变量移动）。读、写、轮询、静态检查必须共用这一份换算，
/// 否则会出现"显示对了但写到别的地址"。
/// <para>
/// 规则（与既有驱动口径对齐）：
/// <list type="bullet">
/// <item>位区（<c>X/Y/M/B/S</c>）步长恒为 1 位，与数据类型无关；</item>
/// <item><c>X</c>/<c>Y</c> 前缀按八进制进位（<c>X7 + 1 → X10</c>），其余前缀十进制；</item>
/// <item>字区步长按数据类型：Int16/UInt16/Byte/Bool/String/Raw=1，Int32/UInt32/Float=2，Int64/UInt64/Double=4；</item>
/// <item>西门子 S7 的地址数字是**字节**偏移，字类步长 ×2（<c>MW100 + 1 个字 → MW102</c>），
/// <c>Byte</c> 仍为 1 字节；</item>
/// <item>点位地址（<c>M0.0</c>、<c>D100.5</c>）与无尾随数字的地址本版本不支持，直接返回错误，
/// 不猜测进位。</item>
/// </list>
/// </para>
/// </remarks>
public static partial class PlcAddressOffset
{
    /// <summary>
    /// 拆出「前缀 + 尾随数字」：前缀取最短匹配，保证 <c>D100 → ("D","100")</c>、
    /// <c>DB1.DBW0 → ("DB1.DBW","0")</c>，从而完整保留西门子的 <c>DB1.</c> 段。
    /// </summary>
    [GeneratedRegex(@"^(?<prefix>.*?)(?<num>\d+)$", RegexOptions.Compiled)]
    private static partial Regex TailNumberRegex();

    /// <summary>
    /// 单个元素占用的地址单位数（字区=字，位区=位）。
    /// </summary>
    /// <param name="type">生效数据类型（直接地址模式下 <c>DirectDataType</c> 或按地址推断的默认类型）</param>
    /// <param name="plcType">目标设备协议；<c>null</c> 按字寻址处理</param>
    /// <param name="isBitArea">地址是否落在位区（X/Y/M/B/S）</param>
    public static int ElementStep(DataType type, PlcType? plcType, bool isBitArea)
    {
        if (isBitArea) return 1;

        var words = ElementWordCount(type);
        if (plcType != PlcType.Siemens) return words;

        // 西门子地址数字是字节偏移：一个字 = 2 个地址单位；Byte 本身就是一个字节。
        return type == DataType.Byte ? 1 : words * 2;
    }

    /// <summary>数据类型占用的字数（16 位字）——<c>String</c>/<c>Raw</c> 长度未知，按 1 字处理。</summary>
    public static int ElementWordCount(DataType type) => type switch
    {
        DataType.Int64 or DataType.UInt64 or DataType.Double => 4,
        DataType.Int32 or DataType.UInt32 or DataType.Float => 2,
        _ => 1,
    };

    /// <summary>
    /// 把基地址按「元素序号」偏移，得到新地址。
    /// </summary>
    /// <param name="address">基地址，如 <c>D100</c>、<c>M0</c>、<c>DB1.DBW0</c></param>
    /// <param name="elementShift">元素偏移（可为负）；0 表示原样返回（不校验格式）</param>
    /// <param name="type">生效数据类型，决定元素宽度</param>
    /// <param name="plcType">目标设备协议；<c>null</c> 按字寻址处理</param>
    /// <param name="result">偏移后的地址</param>
    /// <param name="error">失败原因（成功为 <c>null</c>）</param>
    public static bool TryApply(string? address, int elementShift, DataType type, PlcType? plcType,
        out string result, out string? error)
    {
        result = address ?? string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(address))
        {
            error = "地址为空";
            return false;
        }

        // 偏移为 0 时原样返回：既保证"配置了 0 偏移"不影响既有工程，也避免为无意义校验报错。
        if (elementShift == 0) return true;

        var match = TailNumberRegex().Match(address);
        if (!match.Success)
        {
            error = $"地址 '{address}' 不含可偏移的数字偏移量（需形如 D100 / MW100 / DB1.DBW0）";
            return false;
        }

        var prefix = match.Groups["prefix"].Value;
        var digits = match.Groups["num"].Value;

        // 点位地址（M0.0 / D100.5）：尾随数字前面紧贴一个点，表示位号而不是元素序号。
        // 直接按 +1 会得到 M0.1 之外的越界结果（如 M0.8），这里明确拒绝而不是猜进位方式。
        if (prefix.EndsWith('.'))
        {
            error = $"地址 '{address}' 是点位地址（位号在点号后），本版本不支持偏移";
            return false;
        }

        var isBitArea = AddressParser.IsBitArea(address);
        var isOctal = AddressParser.TryParse(address, out var registerType, out _)
                      && registerType is "X" or "Y";

        long baseValue;
        if (isOctal)
        {
            try
            {
                baseValue = Convert.ToInt64(digits, 8);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
            {
                error = $"地址 '{address}' 的编号不是合法八进制";
                return false;
            }
        }
        else if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out baseValue))
        {
            error = $"地址 '{address}' 的编号无法解析为数字";
            return false;
        }

        var step = ElementStep(type, plcType, isBitArea);
        var newValue = baseValue + (long)elementShift * step;
        if (newValue < 0)
        {
            error = $"地址 '{address}' 偏移 {elementShift} 个元素后为负（步长 {step}），超出下限";
            return false;
        }

        var newDigits = isOctal
            ? Convert.ToString(newValue, 8)
            : newValue.ToString(CultureInfo.InvariantCulture);

        // 保留原编号的前导零宽度（如 D008 + 1 → D009），便于与 PLC 侧书写习惯一致。
        if (digits.Length > 1 && digits[0] == '0' && newDigits.Length < digits.Length)
            newDigits = newDigits.PadLeft(digits.Length, '0');

        result = prefix + newDigits;
        return true;
    }
}
