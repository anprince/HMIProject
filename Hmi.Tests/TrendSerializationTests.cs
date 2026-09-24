using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 趋势控件的序列化契约：模型用 <see cref="double.NaN"/> 表示"未设置"（Y 轴自动适应），
/// 而 System.Text.Json 默认拒写 NaN/Infinity。
/// </summary>
/// <remarks>
/// 历史缺陷（真机验收时发现）：往画面加了实时趋势控件后，Studio 的 <c>get_screen</c> 报
/// 「An error occurred invoking 'get_screen'.」（自动化日志里的真实异常是
/// ".NET number values such as positive and negative infinity cannot be written as valid JSON"），
/// 同一处配置还会让**工程保存**失败。原因是投影层（AutomationJson）与持久化层（ProjectService）
/// 的 JsonSerializerOptions 都没开 AllowNamedFloatingPointLiterals。
/// 趋势控件此前被列为"开发中控件"、根本加不进画面，所以这颗雷一直没响。
/// </remarks>
public class TrendSerializationTests
{
    private static Project ProjectWithTrend()
    {
        var project = new Project { Name = "趋势序列化" };
        var screen = new Screen { Name = "主画面", Width = 800, Height = 600 };

        var trend = new RealtimeTrendWidget { Name = "转速趋势图", X = 10, Y = 10, Width = 300, Height = 160 };
        trend.TagNames.Add("Speed");
        screen.Widgets.Add(trend);

        project.Screens.Add(screen);
        return project;
    }

    [Fact]
    public async Task Project_RoundTrip_KeepsTrendWithNaNLimits()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmi_trend_rt_{Guid.NewGuid():N}");
        try
        {
            var service = new ProjectService();
            await service.SaveAsync(ProjectWithTrend(), dir);

            var loaded = await service.LoadAsync(dir);

            var screen = Assert.Single(loaded.Screens);
            var trend = Assert.IsType<RealtimeTrendWidget>(Assert.Single(screen.Widgets));
            Assert.Equal(new[] { "Speed" }, trend.TagNames);
            Assert.True(double.IsNaN(trend.YMin), "YMin 的 NaN 哨兵必须往返无损（NaN = 自动适应）");
            Assert.True(double.IsNaN(trend.YMax), "YMax 的 NaN 哨兵必须往返无损");
            Assert.Equal(60, trend.TimeWindowSec);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AutomationJson_SerializesNaNSentinel()
    {
        // 投影层（get_screen / list_* 等）就是在这里挂的
        var json = AutomationJson.Serialize(new { yMin = double.NaN, yMax = 1200.0 });

        Assert.Contains("NaN", json);
        Assert.Contains("1200", json);
    }

    [Fact]
    public void GetScreen_WithTrendWidget_DoesNotThrow()
    {
        // 最贴近真机的一条：Studio 的 get_screen 工具（内部 = 投影 + AutomationJson）
        var json = StudioReadTools.get_screen(ProjectWithTrend(), "主画面");

        Assert.Contains("RealtimeTrend", json);
        Assert.Contains("Speed", json);
    }
}
