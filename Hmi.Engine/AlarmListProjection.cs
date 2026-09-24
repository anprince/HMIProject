using Hmi.Core;

namespace Hmi.Engine;

/// <summary>
/// 报警列表的「过滤 → 排序 → 截断」纯函数。
/// </summary>
/// <remarks>
/// <para>
/// 从运行端 <c>MainWindow.UpdateAlarmDisplay</c> 里抽出来：那段逻辑原先只有"优先级降序 + 已确认过滤 +
/// 最低优先级过滤"三件事，且因为 <c>Hmi.Runtime</c> 是 WinExe、测试项目引用不到，长期没有单测。
/// 抽成纯函数后，排序方向、类别过滤、条数上限这些新能力都有回归保护。
/// </para>
/// <para>
/// 排序一律**追加稳定的兜底键**：列表每 200ms 可能重建，顺序抖动会让操作员刚选中的行跑位
/// （确认动作依赖选中项，这是实测踩过的坑）。
/// </para>
/// </remarks>
public static class AlarmListProjection
{
    public static IReadOnlyList<AlarmEvent> Apply(IEnumerable<AlarmEvent> alarms, AlarmListOptions options)
    {
        var query = alarms;

        if (!options.ShowAcked)
            query = query.Where(a => a.Type != AlarmEventType.Acknowledged);

        if (options.MinPriority is { } minPriority)
            query = query.Where(a => a.Priority >= minPriority);

        if (!string.IsNullOrWhiteSpace(options.CategoryFilter))
        {
            var category = options.CategoryFilter.Trim();
            query = query.Where(a => string.Equals(a.Group, category, StringComparison.OrdinalIgnoreCase));
        }

        query = options.SortBy switch
        {
            AlarmSortField.Time => options.SortDescending
                ? query.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Priority)
                : query.OrderBy(a => a.Timestamp).ThenByDescending(a => a.Priority),

            // 类别排序用**序数比较**：默认比较器跟着系统区域设置走（中文按拼音、德语把 ä 归入 a…），
            // 同一台设备换个语言排序就变了，属于最难查的一类"界面自己变了"。
            AlarmSortField.Category => options.SortDescending
                ? query.OrderByDescending(a => a.Group ?? string.Empty, StringComparer.Ordinal).ThenByDescending(a => a.Priority)
                : query.OrderBy(a => a.Group ?? string.Empty, StringComparer.Ordinal).ThenByDescending(a => a.Priority),

            _ => options.SortDescending
                ? query.OrderByDescending(a => a.Priority).ThenBy(a => a.Timestamp)
                : query.OrderBy(a => a.Priority).ThenBy(a => a.Timestamp),
        };

        var ordered = query.ToList();

        // 截断放在排序之后：要截的是"最重要的 N 条"，不是列表里最前面的 N 条
        if (options.MaxRows > 0 && ordered.Count > options.MaxRows)
            ordered = ordered.Take(options.MaxRows).ToList();

        return ordered;
    }

}
