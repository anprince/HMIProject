using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 时间口径统一（<see cref="UnixTime"/>）：
/// 采样表存 Unix 秒（绝对时刻），控件/工程配置用本地 DateTime。
/// 曲线整体偏移一个时区差肉眼极难发现，故这里把三种 <see cref="DateTimeKind"/> 的语义逐一钉住；
/// 另外钉住"秒与毫秒两个方向不得重载同名"——秒值被当成毫秒会让曲线整体回到 1970 年。
/// </summary>
public class UnixTimeTests
{
    [Fact]
    public void ToSeconds_UnspecifiedAndLocal_MeanSameInstant()
    {
        var unspecified = new DateTime(2026, 9, 23, 10, 0, 0, DateTimeKind.Unspecified);
        var local = DateTime.SpecifyKind(unspecified, DateTimeKind.Local);

        Assert.Equal(UnixTime.ToSeconds(local), UnixTime.ToSeconds(unspecified));
    }

    [Fact]
    public void ToSeconds_LocalTime_MatchesDateTimeOffset()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 0, DateTimeKind.Local);

        Assert.Equal(new DateTimeOffset(local).ToUnixTimeMilliseconds() / 1000.0, UnixTime.ToSeconds(local));
    }

    [Fact]
    public void ToSeconds_UtcAndItsLocalEquivalent_MeanSameInstant()
    {
        var utc = new DateTime(2026, 9, 23, 2, 0, 0, DateTimeKind.Utc);
        var local = utc.ToLocalTime();

        // 同一个绝对时刻，只是 Kind 不同：时间戳必须一致
        Assert.Equal(UnixTime.ToSeconds(utc), UnixTime.ToSeconds(local));
    }

    [Fact]
    public void ToLocalFromSeconds_RoundTripsToLocalWallClock()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 7, DateTimeKind.Local);

        var back = UnixTime.ToLocalFromSeconds(UnixTime.ToSeconds(local));

        Assert.Equal(local, back);
        Assert.Equal(DateTimeKind.Local, back.Kind);
    }

    [Fact]
    public void ToLocalFromMilliseconds_RoundTripsExactly()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 7, 250, DateTimeKind.Local);

        Assert.Equal(local, UnixTime.ToLocalFromMilliseconds(UnixTime.ToMilliseconds(local)));
    }

    [Fact]
    public void ToLocalFromSeconds_KeepsMilliseconds()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 7, 250, DateTimeKind.Local);

        // 秒口径带小数：采样表 Ts 就是这种形态，丢失毫秒会让同一秒内的相邻点重叠
        Assert.Equal(local, UnixTime.ToLocalFromSeconds(UnixTime.ToSeconds(local)));
    }

    [Fact]
    public void ToLocalFromSeconds_Unspecified_AssumesLocalWallClock()
    {
        var unspecified = new DateTime(2026, 9, 23, 10, 0, 0, DateTimeKind.Unspecified);

        var back = UnixTime.ToLocalFromSeconds(UnixTime.ToSeconds(unspecified));

        Assert.Equal(unspecified, back); // 墙钟时间原样往返，只有 Kind 被明确成 Local
    }

    [Fact]
    public void AsUtc_FromLocal_KeepsSameInstant()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 0, DateTimeKind.Local);

        var utc = UnixTime.AsUtc(local);

        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(local, utc.ToLocalTime());
    }

    [Fact]
    public void SecondsAndMillisecondsScales_AreNotInterchangeable()
    {
        var local = new DateTime(2026, 9, 23, 10, 0, 0, DateTimeKind.Local);

        // 秒值 vs 毫秒值相差 1000 倍：直接拿秒值去当毫秒解释会落到 1970-01（历史上真的这样错过）
        var seconds = UnixTime.ToSeconds(local);
        var milliseconds = UnixTime.ToMilliseconds(local);

        Assert.Equal(milliseconds / 1000.0, seconds, 3);
        Assert.True(UnixTime.ToLocalFromMilliseconds((long)seconds).Year < 2000);
        Assert.Equal(2026, UnixTime.ToLocalFromSeconds(seconds).Year);
    }
}
