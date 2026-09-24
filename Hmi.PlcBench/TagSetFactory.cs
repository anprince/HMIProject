using Hmi.Core;

namespace Hmi.PlcBench;

/// <summary>一组待读变量（名称 + 引用），用于收益矩阵</summary>
internal sealed record BenchTagSet(string Name, string Description, TagRef[] Refs);

/// <summary>
/// 变量集生成器：覆盖真实工程里常见的四种地址分布，且全部落在用户允许的 D0~D1999 / M0~M1999 内。
/// <list type="bullet">
/// <item><b>连续</b>：紧密排布的 Int16（合并收益上限的最佳情况）。</item>
/// <item><b>带间隔</b>：等间隔跳读（合并后块内出现空洞，考验解码偏移是否正确）。</item>
/// <item><b>混合类型</b>：Int16/Int32/Double 混合（考验"块长是否覆盖多字成员"）。</item>
/// <item><b>含位区</b>：M 区位变量（必须走位读，不能并入字块）。</item>
/// </list>
/// </summary>
internal static class TagSetFactory
{
    public static IReadOnlyList<BenchTagSet> All(int denseCount = 1000) => new[]
    {
        Dense(denseCount),
        Spaced(denseCount / 2),
        MixedTypes(denseCount),
        WithBitArea(denseCount / 2, bitCount: 200),
    };

    /// <summary>连续 Int16：D0..D(n-1)</summary>
    public static BenchTagSet Dense(int count)
    {
        var refs = new TagRef[count];
        for (int i = 0; i < count; i++)
            refs[i] = new TagRef($"D{i}", $"D{i}", DataType.Int16);
        return new BenchTagSet("连续", $"{count} × D 连续 Int16", refs);
    }

    /// <summary>等间隔 Int16：D0, D4, D8…（块内出现空洞，旧解码实现会在这种形态下读错值）</summary>
    public static BenchTagSet Spaced(int count, int stride = 4)
    {
        var refs = new TagRef[count];
        for (int i = 0; i < count; i++)
        {
            var addr = i * stride;
            refs[i] = new TagRef($"D{addr}", $"D{addr}", DataType.Int16);
        }
        return new BenchTagSet("带间隔", $"{count} × D 间隔 {stride} 字", refs);
    }

    /// <summary>混合类型：Int16/Int16/Int32/Double 循环，按各自字宽推进游标</summary>
    public static BenchTagSet MixedTypes(int targetWords)
    {
        var refs = new List<TagRef>();
        int cursor = 0;
        int pattern = 0;
        while (cursor < targetWords - 8)
        {
            var (type, width) = (pattern % 4) switch
            {
                0 => (DataType.Int16, 1),
                1 => (DataType.Int16, 1),
                2 => (DataType.Int32, 2),
                _ => (DataType.Double, 4),
            };
            refs.Add(new TagRef($"D{cursor}", $"D{cursor}", type));
            cursor += width;
            pattern++;
        }
        return new BenchTagSet("混合类型", $"{refs.Count} × D（Int16/Int32/Double 混排，占 {cursor} 字）", refs.ToArray());
    }

    /// <summary>含位区：M 区位变量 + 同组少量 D 字变量</summary>
    public static BenchTagSet WithBitArea(int wordCount, int bitCount)
    {
        var refs = new List<TagRef>(wordCount + bitCount);
        for (int i = 0; i < wordCount; i++)
            refs.Add(new TagRef($"D{i}", $"D{i}", DataType.Int16));
        for (int i = 0; i < bitCount; i++)
            refs.Add(new TagRef($"M{i}", $"M{i}", DataType.Bool));
        return new BenchTagSet("含位区", $"{wordCount} × D Int16 + {bitCount} × M 位", refs.ToArray());
    }
}
