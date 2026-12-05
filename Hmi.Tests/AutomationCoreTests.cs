using System.Text.Json;
using Hmi.Automation;
using Hmi.Automation.Dto;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class AutomationCoreTests
{
    [Fact]
    public void Ensure_MissingPermission_ThrowsWithChineseMessage()
    {
        AutomationContext.Initialize(new AutomationOptions
        {
            Enable = true, Port = 0, Token = "t", Role = "studio",
            Permissions = AutomationPermissions.Read,
        });

        AutomationContext.Ensure(AutomationPermissions.Read);            // 不抛

        var ex = Assert.Throws<InvalidOperationException>(
            () => AutomationContext.Ensure(AutomationPermissions.WriteProject));
        Assert.Contains("写入工程", ex.Message);
    }

    [Fact]
    public void Ensure_WriteRuntimeOnly_RejectsWriteProject()
    {
        AutomationContext.Initialize(new AutomationOptions
        {
            Permissions = AutomationPermissions.Read | AutomationPermissions.WriteRuntime,
        });

        AutomationContext.Ensure(AutomationPermissions.WriteRuntime);     // 不抛
        Assert.Throws<InvalidOperationException>(
            () => AutomationContext.Ensure(AutomationPermissions.WriteProject));
    }

    [Fact]
    public void WidgetPropertySetter_ParsesColorHexAndNumbers()
    {
        var lamp = new LampWidget();

        Assert.True(WidgetPropertySetter.TrySet(lamp, "OnColor", "#112233", out _));
        Assert.Equal((byte)0x11, lamp.OnColor.R);
        Assert.Equal((byte)0x33, lamp.OnColor.B);

        Assert.True(WidgetPropertySetter.TrySet(lamp, "Blink", true, out _));
        Assert.True(lamp.Blink);

        // JsonElement 形态（MCP 客户端传参的反序列化结果）也要能写入
        using var doc = JsonDocument.Parse("42");
        Assert.True(WidgetPropertySetter.TrySet(lamp, "ZIndex", doc.RootElement, out _));
        Assert.Equal(42, lamp.ZIndex);

        // 属性名大小写不敏感
        Assert.True(WidgetPropertySetter.TrySet(lamp, "blink", false, out _));
        Assert.False(lamp.Blink);
    }

    [Fact]
    public void WidgetPropertySetter_UnknownProperty_ReturnsFalseWithReason()
    {
        var lamp = new LampWidget();

        Assert.False(WidgetPropertySetter.TrySet(lamp, "NotAProperty", 1, out var error));
        Assert.NotNull(error);
        Assert.Contains("NotAProperty", error);
    }

    [Fact]
    public void WidgetFinder_FindsNestedWidgetInsideGroupContainer()
    {
        var inner = new LampWidget { Name = "子灯" };
        var group = new GroupContainerWidget { Children = { inner } };
        var screen = new Screen { Name = "S" };
        screen.Widgets.Add(group);

        Assert.Same(inner, WidgetFinder.FindById(screen, inner.Id));
        Assert.Null(WidgetFinder.FindById(screen, "no-such-id"));
    }

    [Fact]
    public void PermissionPolicy_ComposesFlags()
    {
        Assert.Equal(AutomationPermissions.Read,
            AutomationPermissionPolicy.Compose(read: true, writeProject: false, writeRuntime: false));

        Assert.Equal(AutomationPermissions.Read | AutomationPermissions.WriteProject,
            AutomationPermissionPolicy.Compose(true, true, false));

        Assert.Equal(
            AutomationPermissions.Read | AutomationPermissions.WriteProject | AutomationPermissions.WriteRuntime,
            AutomationPermissionPolicy.Compose(true, true, true));
    }

    [Fact]
    public void PermissionPolicy_AllOff_StillGrantsRead()
    {
        // 全不勾时不能给 None：端点能连上但每个工具都报无权限，比不启用更让人困惑
        Assert.Equal(AutomationPermissions.Read,
            AutomationPermissionPolicy.Compose(false, false, false));

        // 但只勾写、不勾读时不强行加读（用户可能刻意如此，读工具会正常报无权限）
        Assert.Equal(AutomationPermissions.WriteProject,
            AutomationPermissionPolicy.Compose(false, true, false));
    }

    [Fact]
    public void AutomationJson_UsesCamelCaseAndKeepsChineseReadable()
    {
        var json = AutomationJson.Serialize(new ScreenSummary("id1", "主画面", 1, "1024x768", 3, null, null, null));

        Assert.Contains("\"screenNumber\": 1", json);
        Assert.Contains("主画面", json);          // 中文不被转义
    }
}
