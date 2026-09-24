using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 报警列表投影（过滤 / 排序 / 截断）契约。
/// <para>
/// 这段逻辑原先埋在运行端 <c>UpdateAlarmDisplay</c> 里（只有"优先级降序 + 已确认/最低优先级过滤"三件事），
/// 因为 Hmi.Runtime 是 WinExe、测试项目引用不到，长期没有单测；抽成纯函数后排序方向、类别过滤、
/// 条数上限这些新能力才有回归保护。
/// </para>
/// </summary>
public class AlarmListProjectionTests
{
    private static readonly DateTime Base = new(2026, 9, 24, 8, 0, 0, DateTimeKind.Utc);

    private static AlarmEvent Alarm(string id, int priority, int minutes, AlarmEventType type = AlarmEventType.Raised,
        string? group = null, string? op = null)
        => new()
        {
            AlarmId = id,
            Message = id,
            Priority = priority,
            Timestamp = Base.AddMinutes(minutes),
            Type = type,
            Group = group,
            Operator = op,
        };

    private static readonly AlarmEvent[] Sample =
    {
        Alarm("低-早", 3, 0, group: "温度"),
        Alarm("高-晚", 9, 30, group: "压力"),
        Alarm("中-中", 5, 15, type: AlarmEventType.Acknowledged, group: "温度", op: "admin"),
    };

    [Fact]
    public void Apply_DefaultOptions_KeepsLegacyBehavior()
    {
        // 旧版：显示全部（含已确认）+ 优先级降序
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default);

        Assert.Equal(new[] { "高-晚", "中-中", "低-早" }, result.Select(a => a.AlarmId).ToArray());
    }

    [Fact]
    public void Apply_ShowAckedFalse_DropsAcknowledged()
    {
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { ShowAcked = false });

        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, a => a.Type == AlarmEventType.Acknowledged);
    }

    [Fact]
    public void Apply_MinPriority_FiltersLower()
    {
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { MinPriority = 5 });

        Assert.Equal(new[] { "高-晚", "中-中" }, result.Select(a => a.AlarmId).ToArray());
    }

    [Fact]
    public void Apply_CategoryFilter_IsCaseInsensitiveAndTrims()
    {
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { CategoryFilter = "  温度 " });

        Assert.Equal(new[] { "中-中", "低-早" }, result.Select(a => a.AlarmId).ToArray());

        // 空/空白 = 不过滤
        Assert.Equal(3, AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { CategoryFilter = "  " }).Count);
    }

    [Fact]
    public void Apply_SortByTime_RespectsDirection()
    {
        var desc = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { SortBy = AlarmSortField.Time });
        Assert.Equal(new[] { "高-晚", "中-中", "低-早" }, desc.Select(a => a.AlarmId).ToArray());

        var asc = AlarmListProjection.Apply(Sample,
            AlarmListOptions.Default with { SortBy = AlarmSortField.Time, SortDescending = false });
        Assert.Equal(new[] { "低-早", "中-中", "高-晚" }, asc.Select(a => a.AlarmId).ToArray());
    }

    [Fact]
    public void Apply_SortByCategory_ThenPriorityDescending()
    {
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { SortBy = AlarmSortField.Category });

        // 类别降序：温度 > 压力（中文按序数比较，「温」>「压」）→ 温度组内按优先级降序
        Assert.Equal("温度", result[0].Group);
        Assert.Equal("压力", result[^1].Group);
        Assert.Equal("中-中", result[0].AlarmId);
    }

    [Fact]
    public void Apply_PriorityAscending_PutsLowestFirst()
    {
        var result = AlarmListProjection.Apply(Sample,
            AlarmListOptions.Default with { SortDescending = false });

        Assert.Equal(new[] { "低-早", "中-中", "高-晚" }, result.Select(a => a.AlarmId).ToArray());
    }

    [Fact]
    public void Apply_MaxRows_TruncatesAfterSorting()
    {
        var result = AlarmListProjection.Apply(Sample, AlarmListOptions.Default with { MaxRows = 2 });

        // 截断必须发生在排序之后：截到的是"最重要的两条"，而不是列表里最前面两条
        Assert.Equal(new[] { "高-晚", "中-中" }, result.Select(a => a.AlarmId).ToArray());
    }

    [Fact]
    public void Apply_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(AlarmListProjection.Apply(Array.Empty<AlarmEvent>(), AlarmListOptions.Default));
    }

    /// <summary>同优先级按时间升序兜底：列表每 200ms 重建，顺序抖动会让操作员选中的行乱跳。</summary>
    [Fact]
    public void Apply_SamePriority_IsStableByTime()
    {
        var alarms = new[]
        {
            Alarm("后触发", 5, 10),
            Alarm("先触发", 5, 2),
        };

        var result = AlarmListProjection.Apply(alarms, AlarmListOptions.Default);

        Assert.Equal(new[] { "先触发", "后触发" }, result.Select(a => a.AlarmId).ToArray());
    }
}
