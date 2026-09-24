using Hmi.Automation;
using Hmi.Core;

namespace Hmi.Tests;

public class RuntimeTagQualitySummaryTests
{
    [Fact]
    public void Summarize_CountsByQualityAndListsSuspect()
    {
        var values = new Dictionary<string, TagValue>
        {
            ["IO.Start"] = new("IO.Start", DataType.Bool, true, Quality.Good, DateTime.UtcNow),
            ["IO.Stop"] = new("IO.Stop", DataType.Bool, null, Quality.CommError, DateTime.UtcNow),
            ["T1"] = new("T1", DataType.Double, 12.5, Quality.Good, DateTime.UtcNow),
            ["T2"] = new("T2", DataType.Int16, null, Quality.Bad, DateTime.UtcNow),
        };

        var summary = TagQualitySummary.Summarize(values);

        Assert.Equal(4, summary.Total);
        Assert.Equal(2, summary.GoodCount);
        Assert.Equal(2, summary.SuspectCount);
        Assert.Contains(summary.Suspect, s => s.Tag == "IO.Stop" && s.Quality == "CommError");
        Assert.Contains(summary.Suspect, s => s.Tag == "T2" && s.Quality == "Bad");
    }

    [Fact]
    public void Summarize_AllGood_NoSuspectEntries()
    {
        var values = new Dictionary<string, TagValue>
        {
            ["A"] = new("A", DataType.Int16, 1, Quality.Good, DateTime.UtcNow),
        };

        var summary = TagQualitySummary.Summarize(values);

        Assert.Equal(0, summary.SuspectCount);
        Assert.Empty(summary.Suspect);
    }

    [Fact]
    public void Summarize_EmptySnapshot_IsZeroed()
    {
        var summary = TagQualitySummary.Summarize(new Dictionary<string, TagValue>());

        Assert.Equal(0, summary.Total);
        Assert.Equal(0, summary.GoodCount);
        Assert.Equal(0, summary.SuspectCount);
    }

    [Fact]
    public void Summarize_ManyBadTags_CapsSuspectListButKeepsCount()
    {
        var values = new Dictionary<string, TagValue>();
        for (var i = 0; i < 250; i++)
            values[$"T{i}"] = new($"T{i}", DataType.Int16, null, Quality.CommError, DateTime.UtcNow);

        var summary = TagQualitySummary.Summarize(values);

        Assert.Equal(250, summary.Total);
        Assert.Equal(250, summary.SuspectCount);          // 计数是真实的
        Assert.Equal(200, summary.Suspect.Count);          // 明细限量，避免刷爆 agent 上下文
    }
}
