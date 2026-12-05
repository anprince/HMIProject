using System.Text.RegularExpressions;

namespace Hmi.Core;

/// <summary>
/// PLC 地址解析工具——提取寄存器类型前缀与数字偏移量，
/// 用于 PollEngine 的地址合并优化（对齐威纶通"PLC地址整段间隔"机制）。
/// </summary>
public static partial class AddressParser
{
    /// <summary>匹配标准 PLC 地址：字母前缀 + 可选数字序列 + 纯数字偏移量</summary>
    /// <remarks>
    /// 示例：D200 → "D", 200 | M100 → "M", 100 | X10 → "X", 10 |
    /// DB1.DBW0 → "DBW", 0 | IW256 → "IW", 256 | %MW100 → "MW", 100
    /// </remarks>
    [GeneratedRegex(@"^(?:%?[A-Za-z_]+\.?\d*\.?)?([A-Za-z]+)(\d+)$", RegexOptions.Compiled)]
    private static partial Regex AddressRegex();

    /// <summary>
    /// 尝试解析 PLC 地址，提取寄存器类型前缀和数字偏移量。
    /// </summary>
    /// <param name="address">PLC 地址字符串，如 "D200"、"M100"、"X10"、"DB1.DBW0"</param>
    /// <param name="registerType">寄存器类型前缀（忽略大小写，统一转大写）</param>
    /// <param name="offset">数字偏移量</param>
    /// <returns>解析成功返回 true，否则 false</returns>
    public static bool TryParse(string address, out string registerType, out int offset)
    {
        registerType = string.Empty;
        offset = 0;

        if (string.IsNullOrWhiteSpace(address))
            return false;

        var match = AddressRegex().Match(address);
        if (!match.Success)
            return false;

        registerType = match.Groups[1].Value.ToUpperInvariant();
        return int.TryParse(match.Groups[2].Value, out offset);
    }

    /// <summary>
    /// 判断地址是否为位区（X/Y/M/B/S 前缀）。ModbusPro 等驱动的位区仅 Bool 能正确读取，
    /// 直接地址模式未声明类型时位区应默认 Bool，避免按 Int16 轮询读位区返回 Bad。
    /// <para>
    /// B/S 在汇川（B 区）、三菱（B 链接继电器 / S 步进继电器）、欧姆龙等品牌都是位元件；
    /// 西门子按字节寻址写作 <c>DB1.DBB0</c>，被本方法解析为 <c>DBB</c> 前缀，不会误判。
    /// </para>
    /// </summary>
    public static bool IsBitArea(string address)
    {
        if (!TryParse(address, out var registerType, out _))
            return false;
        return registerType is "X" or "Y" or "M" or "B" or "S";
    }

    /// <summary>
    /// 直接地址模式未声明 <c>DirectDataType</c> 时的默认数据类型：
    /// 位区（X/Y/M/B/S）为 <see cref="DataType.Bool"/>，其余（D 字区、西门子 DBW 等）为 <see cref="DataType.Int16"/>。
    /// </summary>
    /// <remarks>
    /// 位区必须默认 Bool：ModbusPro 本地驱动对位区仅 <c>ReadBool</c> 能正确读取，
    /// 按 Int16 轮询会返回 Bad，导致控件显示自复位。虚轮询（直接地址自动建虚拟 Tag）与
    /// 地址偏移的步长换算都必须用同一口径，故收敛到 Core 一处。
    /// </remarks>
    public static DataType DefaultDataType(string address)
        => IsBitArea(address) ? DataType.Bool : DataType.Int16;
}
