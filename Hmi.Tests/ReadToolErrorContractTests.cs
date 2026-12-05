using Hmi.Automation;
using Hmi.Automation.Dto;
using Hmi.Automation.Tools;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 读工具报错契约回归：画面键写错时返回 <c>{ ok:false, error }</c>（带可用画面清单），
/// 而不是抛异常——MCP 宿主会把异常替换成 <c>An error occurred invoking 'xxx'</c>，
/// agent 拿不到自我纠正所需的信息（与写工具同一条实测教训，见 docs/AUTOMATION.md）。
/// </summary>
public class ReadToolErrorContractTests
{
    private static Project SampleProject() => new()
    {
        Name = "契约",
        Screens =
        {
            new Screen { Id = "s1", Name = "主画面", ScreenNumber = 1, Width = 800, Height = 600 },
            new Screen { Id = "s2", Name = "IO 监控", ScreenNumber = 2, Width = 800, Height = 600 },
        },
    };

    [Fact]
    public void TryResolveScreen_ById_Name_AndNumber()
    {
        var p = SampleProject();

        Assert.True(ProjectProjection.TryResolveScreen(p, "s2", out var byId, out _));
        Assert.Equal("IO 监控", byId!.Name);

        Assert.True(ProjectProjection.TryResolveScreen(p, "主画面", out var byName, out _));
        Assert.Equal("s1", byName!.Id);

        Assert.True(ProjectProjection.TryResolveScreen(p, "2", out var byNumber, out _));
        Assert.Equal("IO 监控", byNumber!.Name);
    }

    [Fact]
    public void TryResolveScreen_Miss_CarriesAvailableScreenList()
    {
        var p = SampleProject();

        Assert.False(ProjectProjection.TryResolveScreen(p, "不存在", out var screen, out var error));

        Assert.Null(screen);
        Assert.Contains("不存在", error);
        Assert.Contains("1:主画面", error);
        Assert.Contains("2:IO 监控", error);
    }

    [Fact]
    public void ReadTools_BadScreenKey_ReturnOkFalseWithError()
    {
        var p = SampleProject();

        var detail = StudioReadTools.get_screen(p, "不存在");
        Assert.Contains("\"ok\": false", detail);
        Assert.Contains("未找到画面", detail);

        var layout = StudioReadTools.analyze_layout(p, "不存在");
        Assert.Contains("\"ok\": false", layout);
        Assert.Contains("可用画面", layout);

        var render = StudioReadTools.render_screen(p, "不存在");
        Assert.Contains("\"ok\": false", render);
        Assert.Contains("可用画面", render);
    }

    [Fact]
    public void ReadTools_GoodScreenKey_StillReturnProjections()
    {
        var p = SampleProject();
        p.Screens[0].Widgets.Add(new Hmi.Controls.RectangleWidget
        { Name = "块", X = 10, Y = 10, Width = 40, Height = 30 });

        var detail = StudioReadTools.get_screen(p, "主画面");
        Assert.DoesNotContain("\"ok\": false", detail);
        Assert.Contains("主画面", detail);

        var layout = StudioReadTools.analyze_layout(p, "1");
        Assert.DoesNotContain("\"ok\": false", layout);

        // render 走设计渲染：能出图即成功（返回路径与像素尺寸）
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_contract_{Guid.NewGuid():N}.png");
        try
        {
            var render = StudioReadTools.render_screen(p, "主画面", outPath);
            Assert.DoesNotContain("\"ok\": false", render);
            Assert.True(File.Exists(outPath));
        }
        finally { if (File.Exists(outPath)) File.Delete(outPath); }
    }
}
