namespace Hmi.Core;

/// <summary>报警列表时间列格式</summary>
public enum AlarmTimeFormat
{
    /// <summary>HH:mm:ss（默认，与旧版一致）</summary>
    HHmmss = 0,

    /// <summary>HH:mm</summary>
    HHmm = 1,

    /// <summary>MM-dd HH:mm:ss（跨天值班不易误读）</summary>
    MonthDay = 2,

    /// <summary>yyyy-MM-dd HH:mm:ss</summary>
    Full = 3,
}

/// <summary>报警列表排序依据</summary>
public enum AlarmSortField
{
    /// <summary>优先级（默认，与旧版一致）</summary>
    Priority = 0,

    /// <summary>触发时间</summary>
    Time = 1,

    /// <summary>类别</summary>
    Category = 2,
}

/// <summary>报警时间的显示格式换算——设计预览、运行端、离线出图三处共用一份实现。</summary>
public static class AlarmTimeText
{
    /// <summary>按格式渲染（本地时区：落库是 UTC，直接格式化会与墙上时钟差一个时区）。</summary>
    public static string Format(DateTime timestamp, AlarmTimeFormat format)
        => UnixTime.AsLocal(timestamp).ToString(format switch
        {
            AlarmTimeFormat.HHmm => "HH:mm",
            AlarmTimeFormat.MonthDay => "MM-dd HH:mm:ss",
            AlarmTimeFormat.Full => "yyyy-MM-dd HH:mm:ss",
            _ => "HH:mm:ss",
        });
}

/// <summary>报警列表的行单击行为</summary>
public enum AlarmRowClickAction
{
    /// <summary>选中该行（默认；触屏友好，配合「确认选中」使用）</summary>
    Select = 0,

    /// <summary>跳转到目标画面</summary>
    Navigate = 1,
}

/// <summary>
/// 报警列表的过滤 / 排序 / 截断选项——由 <c>AlarmDisplayWidget</c> 的显示属性计算得到。
/// </summary>
/// <remarks>
/// 放在 <c>Hmi.Core</c> 而不是控件层：投影函数（<c>Hmi.Engine.AlarmListProjection</c>）要用它，
/// 而 Engine 只引用 Core（不引用 Controls）——这条依赖方向是项目的硬约束。
/// </remarks>
public sealed record AlarmListOptions(
    bool ShowAcked,
    int? MinPriority,
    string? CategoryFilter,
    AlarmSortField SortBy,
    bool SortDescending,
    int MaxRows)
{
    /// <summary>旧版行为（只按优先级降序、显示全部）——保留默认值以便零回归。</summary>
    public static AlarmListOptions Default { get; } = new(true, null, null, AlarmSortField.Priority, true, 0);
}
