using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// Studio/Runtime 共用的只读工具（作用于内存中的 Project 快照）。
/// 这些是纯函数：宿主在 UI 线程取好快照后调用，故可脱离 WPF 直接单测。
/// </summary>
public class AutomationProjectionFromMemoryTests
{
    private static Project Sample()
    {
        var p = new Project { Name = "Mem" };
        var screen = new Screen { Id = "s1", Name = "主画面", ScreenNumber = 1, Width = 800, Height = 600 };
        screen.Widgets.Add(new TextLabelWidget { Name = "标题", Text = "T" });
        p.Screens.Add(screen);
        p.Runtime.AgentSettings = new AgentSettings { ApiKey = "sk-must-not-leak" };
        return p;
    }

    [Fact]
    public void GetProjectInfo_FromMemory_IsDesensitized()
    {
        var json = StudioReadTools.get_project_info(Sample());

        Assert.Contains("\"name\": \"Mem\"", json);
        Assert.DoesNotContain("sk-must-not-leak", json);
    }

    [Fact]
    public void ListScreensAndGetScreen_FromMemory_Work()
    {
        Assert.Contains("主画面", StudioReadTools.list_screens(Sample()));

        var detail = StudioReadTools.get_screen(Sample(), "主画面");
        Assert.Contains("TextLabel", detail);
        Assert.Contains("标题", detail);
    }

    [Fact]
    public void RenderScreen_FromMemory_ProducesPng()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_mem_{Guid.NewGuid():N}.png");
        try
        {
            var json = StudioReadTools.render_screen(Sample(), "主画面", outPath);

            Assert.True(File.Exists(outPath));
            Assert.Contains("800", json);
        }
        finally { if (File.Exists(outPath)) File.Delete(outPath); }
    }

    [Fact]
    public void AnalyzeLayout_And_Check_FromMemory_Work()
    {
        var p = Sample();
        p.Screens[0].Widgets[0].Width = 0;   // 造一个零尺寸控件

        Assert.Contains("zero-size", StudioReadTools.analyze_layout(p, "1"));
        Assert.NotNull(StudioReadTools.check_project(p));
    }

    [Fact]
    public void ListWidgetTypes_ExposesTypeNameAndWritableProperties()
    {
        var all = WidgetTypeCatalog.List();

        var label = Assert.Single(all, t => t.Type == "TextLabel");
        Assert.Contains(label.Properties, pr => pr.Name == "Text");
        Assert.Contains(label.Properties, pr => pr.Name == "FontSize" && pr.Type == "Double");

        // 单类型查询只返回一个
        Assert.Single(WidgetTypeCatalog.List("TextLabel"));

        // 属性名不能为空（保证 agent 拿到的是可用的属性清单）
        Assert.All(label.Properties, pr => Assert.False(string.IsNullOrEmpty(pr.Name)));
    }

    [Fact]
    public void ListWidgetTypes_Json_IsConsumable()
    {
        var json = StudioReadTools.list_widget_types("Lamp");

        Assert.Contains("\"type\": \"Lamp\"", json);
        Assert.Contains("OnColor", json);
    }
}
