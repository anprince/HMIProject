using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class ProjectCheckTests
{
    [Fact]
    public void Run_DanglingTagReference_ReportsWarning()
    {
        var project = new Project { Name = "P" };
        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget { Name = "灯", TagName = "NotExists.Tag" });  // 变量表中不存在
        project.Screens.Add(screen);

        var report = ProjectCheck.Run(project);

        // 注意分级：ProjectChecker 把「绑定的标签不存在」判为 Warning，
        // Error 保留给跳转目标画面不存在等硬错误（Hmi.Engine/ProjectChecker.cs:92-95）
        Assert.True(report.WarningCount > 0);
        Assert.Contains(report.Items,
            i => i.Level == "Warning" && i.Message.Contains("NotExists.Tag"));
    }

    [Fact]
    public void Run_HealthyProject_NoErrors()
    {
        var project = new Project { Name = "P" };
        var group = new TagGroup { Name = "IO" };
        group.Tags.Add(new Tag { Name = "Start", Address = "M0", DataType = DataType.Bool });
        project.TagGroups.Add(group);

        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget { Name = "灯", TagName = "IO.Start" });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.Equal(0, report.ErrorCount);
    }

    [Fact]
    public void Run_InvalidStartScreen_ReportsError()
    {
        var project = new Project { Name = "P" };
        project.Screens.Add(new Screen { Name = "S", ScreenNumber = 1 });
        project.StartScreenId = "not-a-real-screen";

        var report = ProjectCheck.Run(project);

        Assert.True(report.ErrorCount > 0);
        Assert.Contains(report.Items, i => i.Source == "Project.StartScreenId");
    }

    [Fact]
    public void Run_BackfillsTagGroupNames_SoFullNameReferencesResolve()
    {
        // 直接构造的工程 GroupName 为 null：若不幂等补齐，LampWidget 绑的 "IO.Start"
        // 会被判定为悬空引用（假错误）
        var project = new Project { Name = "P" };
        var group = new TagGroup { Name = "IO" };
        group.Tags.Add(new Tag { Name = "Start", Address = "M0", DataType = DataType.Bool });
        project.TagGroups.Add(group);

        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget { Name = "灯", TagName = "IO.Start" });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.Equal(0, report.ErrorCount);
        Assert.Equal("IO", project.TagGroups[0].Tags[0].GroupName);   // 已被回填
    }

    // ─── 地址偏移配置的静态检查 ───

    [Fact]
    public void Run_HealthyAddressOffset_NoOffsetWarning()
    {
        var project = new Project { Name = "P" };
        var group = new TagGroup { Name = "参数" };
        group.Tags.Add(new Tag { Name = "索引", Address = "D900", DataType = DataType.Int16 });
        project.TagGroups.Add(group);

        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget
        {
            Name = "数组元件",
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectDataType = DataType.Int16,
            DirectAddressOffset = 2,
            DirectAddressOffsetTag = "参数.索引",
        });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.DoesNotContain(report.Items, i => i.Message.Contains("偏移") || i.Message.Contains("地址偏移"));
    }

    [Fact]
    public void Run_MissingIndexTag_ReportsOffsetWarning()
    {
        var project = new Project { Name = "P" };
        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget
        {
            Name = "数组元件",
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectDataType = DataType.Int16,
            DirectAddressOffsetTag = "参数.不存在",
        });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.Contains(report.Items, i => i.Level == "Warning" && i.Message.Contains("偏移索引变量"));
    }

    [Fact]
    public void Run_OffsetOnVariableMode_ReportsNotEffectiveWarning()
    {
        var project = new Project { Name = "P" };
        var group = new TagGroup { Name = "IO" };
        group.Tags.Add(new Tag { Name = "Start", Address = "M0", DataType = DataType.Bool });
        project.TagGroups.Add(group);

        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget
        {
            Name = "灯",
            DataSource = DataSourceType.Variable,
            TagName = "IO.Start",
            DirectAddressOffset = 3,
        });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.Contains(report.Items, i => i.Message.Contains("不会生效"));
    }

    [Fact]
    public void Run_OffsetOnDotBitAddress_ReportsUnshiftableWarning()
    {
        var project = new Project { Name = "P" };
        var screen = new Screen { Name = "S", ScreenNumber = 1 };
        screen.Widgets.Add(new LampWidget
        {
            Name = "点位",
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "M0.0",
            DirectDataType = DataType.Bool,
            DirectAddressOffset = 1,
        });
        project.Screens.Add(screen);
        project.StartScreenId = screen.Id;

        var report = ProjectCheck.Run(project);

        Assert.Contains(report.Items, i => i.Message.Contains("无法应用地址偏移"));
    }
}
