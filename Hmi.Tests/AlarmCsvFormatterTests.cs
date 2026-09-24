using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 报警历史 CSV 导出（RFC 4180）契约：
/// 1) 逗号/双引号/换行必须按规范转义——现场消息里带这些字符很常见，错一个就把整列错位；
/// 2) 带 UTF-8 BOM，Excel 打开中文不乱码；
/// 3) 记录顺序即查询顺序（最新在前），导出「当前过滤条件下的全部记录」时不做二次排序。
/// </summary>
public class AlarmCsvFormatterTests
{
    private static readonly DateTime Base = new(2026, 9, 24, 8, 0, 0, DateTimeKind.Utc);

    private static AlarmRecord Record(string message, int priority = 5, string? op = null, string? group = null,
        DateTime? cleared = null, DateTime? acked = null)
        => new()
        {
            AlarmId = "A1",
            Raised = Base,
            Message = message,
            Priority = priority,
            Operator = op,
            GroupName = group,
            Cleared = cleared,
            Acked = acked
        };

    private static string StateOf(AlarmRecord r)
        => r.Acked.HasValue ? "已确认" : r.Cleared.HasValue ? "已清除" : "活动";

    [Fact]
    public void Format_PrependsUtf8BomForExcel()
    {
        var csv = AlarmCsvFormatter.Format(new[] { Record("温度偏高") }, StateOf);

        Assert.StartsWith("\uFEFF", csv);
    }

    [Fact]
    public void Format_WritesHeaderAndCrlfRows()
    {
        var csv = AlarmCsvFormatter.Format(new[] { Record("温度偏高", priority: 9) }, StateOf);
        var lines = csv.TrimStart('\uFEFF').Split("\r\n");

        Assert.Equal("时间,报警消息,优先级,状态,确认时间,操作员,类别", lines[0]);
        Assert.Equal(3, lines.Length); // 表头 + 1 行 + 末尾空串（以 CRLF 收尾）
        Assert.Contains("温度偏高", lines[1]);
        Assert.EndsWith("\r\n", csv);
    }

    [Fact]
    public void Format_EscapesCommaQuoteAndNewline()
    {
        var records = new[]
        {
            Record("含,逗号"),
            Record("含\"引号\""),
            Record("含\n换行"),
        };

        var csv = AlarmCsvFormatter.Format(records, StateOf);
        var lines = csv.TrimStart('\uFEFF').Split("\r\n");

        Assert.Contains("\"含,逗号\"", lines[1]);
        Assert.Contains("\"含\"\"引号\"\"\"", lines[2]);
        // 换行字段被引号包裹后，行内会出现真实换行（解析方按引号配对还原）
        Assert.Contains("\"含\n换行\"", csv);
    }

    [Fact]
    public void Format_WritesLocalTimeAndStateAndOperatorAndGroup()
    {
        var record = Record("急停触发", priority: 9, op: "admin", group: "安全",
            cleared: Base.AddMinutes(5), acked: Base.AddMinutes(6));

        var csv = AlarmCsvFormatter.Format(new[] { record }, StateOf);
        var row = csv.TrimStart('\uFEFF').Split("\r\n")[1];

        Assert.Contains(Base.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), row);
        Assert.Contains("已确认", row);
        Assert.Contains("admin", row);
        Assert.Contains("安全", row);
        Assert.Contains(Base.AddMinutes(6).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), row);
    }

    [Fact]
    public void Format_KeepsRecordOrderAndHandlesEmptyInput()
    {
        var records = new[] { Record("第一条"), Record("第二条") };

        var csv = AlarmCsvFormatter.Format(records, StateOf);
        var lines = csv.TrimStart('\uFEFF').Split("\r\n");

        Assert.Contains("第一条", lines[1]);
        Assert.Contains("第二条", lines[2]);

        // 空结果集也要有表头（否则操作员会以为导出失败）
        var empty = AlarmCsvFormatter.Format(Array.Empty<AlarmRecord>(), StateOf);
        Assert.Single(empty.TrimStart('\uFEFF').Split("\r\n"), l => l.Contains("报警消息"));
    }
}
