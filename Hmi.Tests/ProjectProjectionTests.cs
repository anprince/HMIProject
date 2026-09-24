using System.Text.Json;
using Hmi.Automation;
using Hmi.Automation.Dto;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class ProjectProjectionTests
{
    private static Project SampleProject()
    {
        var project = new Project { Name = "P1", Author = "tester", StartScreenId = "screen-1" };

        var group = new TagGroup { Name = "IO" };
        group.Tags.Add(new Tag { Name = "Start", DeviceId = "dev-1", Address = "M0", DataType = DataType.Bool });
        project.TagGroups.Add(group);

        project.Devices.Add(new DeviceConfig
        {
            Id = "dev-1", Name = "PLC1", PlcType = PlcType.ModbusTcp, Host = "192.168.1.10", Port = 502,
            Options = { ["SecretToken"] = "super-secret-value" }
        });

        var alarmGroup = new AlarmGroup { Name = "Alarms" };
        alarmGroup.Alarms.Add(new AlarmDef { Message = "高温", TagName = "IO.Start", Condition = CompareOp.BitOn });
        project.AlarmGroups.Add(alarmGroup);

        var screen = new Screen { Id = "screen-1", Name = "Main", ScreenNumber = 1, Width = 1024, Height = 768 };
        screen.Widgets.Add(new LampWidget
        {
            Name = "灯1", TagName = "IO.Start", OnColor = ColorArgb.Green, X = 10, Y = 10, Width = 40, Height = 40
        });
        project.Screens.Add(screen);

        // 敏感数据：必须永不出现在任何投影结果里
        project.Runtime.AgentSettings = new AgentSettings { ApiKey = "sk-secret-key-value" };
        project.Users.Add(new User { Username = "admin", PasswordHash = "pbkdf2-hash-value" });

        return project;
    }

    [Fact]
    public void ToSummary_CountsEverything()
    {
        var s = ProjectProjection.ToSummary(SampleProject());

        Assert.Equal("P1", s.Name);
        Assert.Equal("1024x768", s.BaseResolution);
        Assert.Equal(1, s.ScreenCount);
        Assert.Equal(1, s.WidgetCount);
        Assert.Equal(1, s.TagCount);
        Assert.Equal(1, s.DeviceCount);
        Assert.Equal(1, s.AlarmCount);
    }

    [Fact]
    public void NoProjection_LeaksSecrets()
    {
        var project = SampleProject();
        var payload = JsonSerializer.Serialize(new object[]
        {
            ProjectProjection.ToSummary(project),
            ProjectProjection.ToScreenList(project),
            ProjectProjection.ToScreenDetail(project, "Main"),
            ProjectProjection.ToTagGroups(project, null),
            ProjectProjection.ToDevices(project),
            ProjectProjection.ToAlarms(project),
        });

        Assert.DoesNotContain("sk-secret-key-value", payload);
        Assert.DoesNotContain("pbkdf2-hash-value", payload);
        Assert.DoesNotContain("super-secret-value", payload);
    }

    [Fact]
    public void ToDevices_ExposesOptionKeysOnly()
    {
        var device = Assert.Single(ProjectProjection.ToDevices(SampleProject()));

        Assert.Contains("SecretToken", device.OptionKeys);
        Assert.DoesNotContain("super-secret-value", JsonSerializer.Serialize(device));
    }

    [Fact]
    public void ToScreenDetail_ResolvesByNameNumberAndId()
    {
        var project = SampleProject();

        Assert.Equal("screen-1", ProjectProjection.ToScreenDetail(project, "Main").Id);
        Assert.Equal("screen-1", ProjectProjection.ToScreenDetail(project, "1").Id);
        Assert.Equal("screen-1", ProjectProjection.ToScreenDetail(project, "screen-1").Id);

        var ex = Assert.Throws<InvalidOperationException>(() => ProjectProjection.ToScreenDetail(project, "Nope"));
        Assert.Contains("Main", ex.Message);   // 错误信息要列出可用画面，方便 agent 自我纠正
    }

    [Fact]
    public void ToScreenDetail_WidgetCarriesDiscriminatorAndProperties()
    {
        var detail = ProjectProjection.ToScreenDetail(SampleProject(), "Main");
        var widget = Assert.Single(detail.Widgets);

        Assert.Equal("Lamp", widget.Type);            // 与序列化判别名一致（类名去 Widget 后缀）
        Assert.Equal("灯1", widget.Name);
        Assert.Equal(10, widget.X);

        Assert.Equal("IO.Start", widget.Properties["TagName"]);
        Assert.Equal("#FF00FF00", widget.Properties["OnColor"]);   // ColorArgb → #AARRGGBB
    }

    [Fact]
    public void ToTagGroups_FilterByGroupName()
    {
        var project = SampleProject();

        Assert.Single(ProjectProjection.ToTagGroups(project, "IO"));
        Assert.Empty(ProjectProjection.ToTagGroups(project, "Nope"));

        var tag = Assert.Single(Assert.Single(ProjectProjection.ToTagGroups(project, null)).Tags);
        Assert.Equal("IO.Start", tag.FullName);
    }

    [Fact]
    public void WidgetProjection_ExcludesBinaryData()
    {
        var image = new ImageWidget { Name = "img", ImageData = new byte[1024] };
        var map = WidgetProjection.ToPropertyMap(image);

        Assert.False(map.ContainsKey("ImageData"));
        Assert.Contains("Source", map.Keys);       // 普通属性仍然导出
    }
}
