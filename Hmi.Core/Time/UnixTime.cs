namespace Hmi.Core;

/// <summary>
/// 工程内时间与 Unix 时间戳的**唯一**换算入口。
/// </summary>
/// <remarks>
/// <para>
/// 口径约定：SQLite 采样表（<see cref="SampleRecord.Ts"/>）存的是 **Unix 秒**（绝对时刻，UTC 基准）；
/// 工程配置与控件属性（如历史趋势的 From/To）用的是**本地** <see cref="DateTime"/>。
/// </para>
/// <para>
/// <see cref="DateTimeKind.Unspecified"/> 一律按**本地时间**解释——这与 <see cref="DateTimeOffset"/> 的默认
/// 行为一致，也是工程文件里没带时区后缀的时间字符串的既有语义；<see cref="DateTimeKind.Utc"/> 的值先转本地
/// 再去换算，保证同一个绝对时刻无论 Kind 如何都得到同一个时间戳。
/// </para>
/// <para>
/// 为什么必须集中在一处：曲线整体偏移一个时区差（多 8 小时 / 少 8 小时）在界面上只是"数据看起来对不上"，
/// 肉眼极难发现，只能靠单一实现 + 单测把它钉住。
/// </para>
/// <para>
/// 命名取舍：秒/毫秒两个反方向换算**不共用名字**（<c>ToLocalFromSeconds</c> / <c>ToLocalFromMilliseconds</c>）。
/// 早先写成 <c>ToLocal(double)</c> + <c>ToLocal(long)</c> 的重载时，<c>ToLocal(ToSeconds(x))</c> 会因
/// <c>long</c> 精确匹配而落到"毫秒"重载上，静默错 1000 倍——正是本工具要防的那类缺陷，
/// 所以宁可名字长一点也不留重载歧义。
/// </para>
/// </remarks>
public static class UnixTime
{
    /// <summary>本地时间（Unspecified 视为本地）→ Unix 秒（含小数，与采样表 <see cref="SampleRecord.Ts"/> 同口径）。</summary>
    public static double ToSeconds(DateTime value)
        => new DateTimeOffset(AsLocal(value)).ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>本地时间（Unspecified 视为本地）→ Unix 毫秒（图表/内存缓冲的坐标口径）。</summary>
    public static long ToMilliseconds(DateTime value)
        => new DateTimeOffset(AsLocal(value)).ToUnixTimeMilliseconds();

    /// <summary>Unix 秒 → 本地时间。</summary>
    public static DateTime ToLocalFromSeconds(double unixSeconds)
        => DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(unixSeconds * 1000.0, MidpointRounding.AwayFromZero))
            .LocalDateTime;

    /// <summary>Unix 毫秒 → 本地时间。</summary>
    public static DateTime ToLocalFromMilliseconds(long unixMilliseconds)
        => DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).LocalDateTime;

    /// <summary>把任意 <see cref="DateTimeKind"/> 归一到本地时刻（Unspecified 视为本地）。</summary>
    public static DateTime AsLocal(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value.ToLocalTime(),
        DateTimeKind.Local => value,
        _ => DateTime.SpecifyKind(value, DateTimeKind.Local)
    };

    /// <summary>本地时间（Unspecified 视为本地）→ UTC 时刻（日志/落盘用的绝对时间）。</summary>
    public static DateTime AsUtc(DateTime value) => AsLocal(value).ToUniversalTime();
}
