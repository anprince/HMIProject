using System.Globalization;

namespace Hmi.Core;

/// <summary>
/// 日期时间的文本形态（<c>yyyy-MM-dd HH:mm:ss</c>）——属性面板、MCP 写属性、日志三处共用同一套解析口径。
/// </summary>
/// <remarks>
/// 为什么要单独抽出来：属性面板里手打的、工程 JSON 里存的、AI 通过自动化通道送来的时间字符串写法各不相同
/// （<c>2026-09-23 08:30:00</c> / <c>2026-09-23T08:30:00</c> / 带时区偏移）。各自 <c>Convert.ChangeType</c>
/// 会出现"某一侧能解析、另一侧报错"的分裂行为，而历史趋势的起止时间恰恰要在这三条路径之间往返。
/// </remarks>
public static class DateTimeText
{
    /// <summary>标准文本格式（可读、可按字典序排序、无歧义）。</summary>
    public const string Format = "yyyy-MM-dd HH:mm:ss";

    /// <summary>按「不变文化 → 当前文化」顺序解析；都失败返回 false。</summary>
    public static bool TryParse(string? text, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)
            || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    /// <summary>解析，失败抛 <see cref="FormatException"/>（带示例，便于在属性面板上直接看到怎么改）。</summary>
    public static DateTime Parse(string? text)
        => TryParse(text, out var value)
            ? value
            : throw new FormatException($"无法将 '{text}' 解析为时间（示例：2026-09-23 08:30:00）");

    /// <summary>格式化为标准文本。</summary>
    public static string ToText(DateTime value)
        => value.ToString(Format, CultureInfo.InvariantCulture);
}
