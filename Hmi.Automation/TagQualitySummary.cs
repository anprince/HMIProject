using Hmi.Core;

namespace Hmi.Automation;

public sealed record SuspectTagDto(string Tag, string Quality, string? Value);

public sealed record TagQualitySummaryDto(
    int Total, int GoodCount, int SuspectCount, IReadOnlyList<SuspectTagDto> Suspect);

/// <summary>
/// 把 TagCache 快照汇总成「谁好谁坏」——现场排障时 agent 第一眼要看的东西。
/// </summary>
/// <remarks>
/// 只列非 Good 的变量并限量（默认 200 条）：断线时可能几千个变量同时 CommError，
/// 全量返回会把上下文塞满，反而不如给出「有几个坏 + 前 200 个是谁」。
/// </remarks>
public static class TagQualitySummary
{
    private const int MaxSuspectEntries = 200;

    public static TagQualitySummaryDto Summarize(IReadOnlyDictionary<string, TagValue> snapshot)
    {
        var suspect = new List<SuspectTagDto>();
        var good = 0;

        foreach (var (tag, value) in snapshot)
        {
            if (value.Quality == Quality.Good)
            {
                good++;
            }
            else if (suspect.Count < MaxSuspectEntries)
            {
                suspect.Add(new SuspectTagDto(tag, value.Quality.ToString(), value.Raw?.ToString()));
            }
        }

        return new TagQualitySummaryDto(snapshot.Count, good, snapshot.Count - good, suspect);
    }
}
