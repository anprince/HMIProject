using System.Globalization;
using System.Text;

namespace Hmi.Core;

/// <summary>报警历史 CSV 的列头文案（调用方按当前语言传入；默认中文）</summary>
public sealed record AlarmCsvLabels(string Time, string Message, string Priority, string State,
    string AckedAt, string Operator, string Group)
{
    public static AlarmCsvLabels Chinese { get; } = new("时间", "报警消息", "优先级", "状态", "确认时间", "操作员", "类别");
}

/// <summary>
/// 报警历史 CSV 导出（RFC 4180）。纯函数、零依赖。
/// </summary>
/// <remarks>
/// 放在 Hmi.Core 而不是 Hmi.Runtime 的原因：转义与 BOM 这类"看起来对、Excel 一打开就错位"的逻辑
/// 必须有单测守护，而运行端是 WPF 可执行程序集、测试项目引用不到。
/// </remarks>
public static class AlarmCsvFormatter
{
    private const string CrLf = "\r\n";

    private static readonly char[] MustQuote = { ',', '"', '\r', '\n' };

    /// <summary>
    /// 生成 CSV 文本（UTF-8 BOM 开头 + 表头 + 数据行，CRLF 行尾）。
    /// <para>
    /// BOM 是给 Excel 看的：没有它 Excel 会按 GBK 解析，中文报警消息全部乱码。
    /// 落盘时请用**不带 BOM** 的编码器写这个字符串（如 <c>new UTF8Encoding(false)</c>），否则会出现双重 BOM。
    /// </para>
    /// </summary>
    /// <param name="records">记录（顺序即导出顺序，调用方保证"最新在前"）</param>
    /// <param name="stateText">状态文案（调用方按当前语言传入：活动/已清除/已确认）</param>
    /// <param name="labels">列头文案（缺省中文）</param>
    public static string Format(IEnumerable<AlarmRecord> records, Func<AlarmRecord, string> stateText,
        AlarmCsvLabels? labels = null)
    {
        var l = labels ?? AlarmCsvLabels.Chinese;

        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.Append(string.Join(",", new[] { l.Time, l.Message, l.Priority, l.State, l.AckedAt, l.Operator, l.Group }
            .Select(Escape)));
        sb.Append(CrLf);

        foreach (var record in records)
        {
            var fields = new[]
            {
                UnixTime.AsLocal(record.Raised).ToString("yyyy-MM-dd HH:mm:ss"),
                record.Message,
                record.Priority.ToString(CultureInfo.InvariantCulture),
                stateText(record),
                record.Acked.HasValue ? UnixTime.AsLocal(record.Acked.Value).ToString("yyyy-MM-dd HH:mm:ss") : "",
                record.Operator ?? "",
                record.GroupName ?? ""
            };
            sb.Append(string.Join(",", fields.Select(Escape)));
            sb.Append(CrLf);
        }

        return sb.ToString();
    }

    /// <summary>单字段转义：含逗号/双引号/换行时用双引号包裹，内部双引号翻倍</summary>
    public static string Escape(string? field)
    {
        var value = field ?? "";
        return value.IndexOfAny(MustQuote) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
