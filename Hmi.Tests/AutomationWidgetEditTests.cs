using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 写工具的底层能力（属性写入的类型转换）。Studio 侧的 Undo/Redo 接线在 WinExe 里，
/// 由联机实测覆盖；这里守住「agent 传进来的值能被正确落到控件上」这条最易出错的链路。
/// </summary>
public class AutomationWidgetEditTests
{
    [Fact]
    public void TrySet_MultipleProperties_AllApplied()
    {
        var label = new TextLabelWidget();
        var errors = new List<string>();

        foreach (var (k, v) in new Dictionary<string, object?>
                 {
                     ["Text"] = "启动",
                     ["FontSize"] = 18,
                     ["FontColor"] = "#FF8800",
                 })
        {
            if (!WidgetPropertySetter.TrySet(label, k, v, out var e)) errors.Add(e!);
        }

        Assert.Empty(errors);
        Assert.Equal("启动", label.Text);
        Assert.Equal(18, label.FontSize);
        Assert.Equal((byte)0xFF, label.FontColor.R);
        Assert.Equal((byte)0x88, label.FontColor.G);
    }

    [Fact]
    public void TrySet_EnumByName_Works()
    {
        var lamp = new LampWidget();

        Assert.True(WidgetPropertySetter.TrySet(lamp, "DataSource", "DirectAddress", out _));
        Assert.Equal(DataSourceType.DirectAddress, lamp.DataSource);

        // 大小写不敏感（agent 常传小写）
        Assert.True(WidgetPropertySetter.TrySet(lamp, "DataSource", "variable", out _));
        Assert.Equal(DataSourceType.Variable, lamp.DataSource);
    }

    [Fact]
    public void TrySet_GeometryProperties_Work()
    {
        var lamp = new LampWidget();

        Assert.True(WidgetPropertySetter.TrySet(lamp, "X", 120.5, out _));
        Assert.True(WidgetPropertySetter.TrySet(lamp, "Width", 60, out _));   // int → double

        Assert.Equal(120.5, lamp.X);
        Assert.Equal(60, lamp.Width);
    }

    [Fact]
    public void TrySet_InvalidEnumValue_FailsWithReason()
    {
        var lamp = new LampWidget();

        Assert.False(WidgetPropertySetter.TrySet(lamp, "DataSource", "NotAnEnumMember", out var error));
        Assert.NotNull(error);
    }
}
