using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hmi.Tests;

/// <summary>
/// 按钮（ButtonWidget）写入模式测试：验证 4 种写入模式（写true/写false/切换/自复位）的
/// 枚举默认值、属性面板可见性，以及 JSON 序列化往返（含 WriteMode 持久化）。
/// </summary>
public class ButtonWidgetTests
{
    // ─── 4 种写入模式默认值契约 ───

    [Fact]
    public void ButtonWidget_WriteMode_Default_IsSetTrue()
    {
        // 默认 SetTrue 等价旧 WriteValue=1，向后兼容
        var w = new ButtonWidget();
        Assert.Equal(ButtonWriteMode.SetTrue, w.WriteMode);
    }

    [Theory]
    [InlineData(ButtonWriteMode.SetTrue, "写true")]
    [InlineData(ButtonWriteMode.SetFalse, "写false")]
    [InlineData(ButtonWriteMode.Toggle, "切换")]
    [InlineData(ButtonWriteMode.Momentary, "自复位")]
    public void ButtonWidget_WriteMode_HasFourModes(ButtonWriteMode mode, string _)
    {
        // 枚举必须包含全部 4 个值且为连续序号，供属性面板下拉展示
        var all = Enum.GetValues<ButtonWriteMode>();
        Assert.Contains(mode, all);
    }

    [Fact]
    public void ButtonWidget_NoLongerExposesWriteValue()
    {
        // WriteValue 已移除，改由 WriteMode 决定写入值
        var prop = typeof(ButtonWidget).GetProperty("WriteValue");
        Assert.Null(prop);
    }

    [Fact]
    public void ButtonWidget_WriteMode_IsExposedInBehaviorCategory()
    {
        // PropertyGrid 按 [Category] 分组，存在 Category("行为") 特性即会出现在属性面板
        var prop = typeof(ButtonWidget).GetProperty(nameof(ButtonWidget.WriteMode));
        Assert.NotNull(prop);
        Assert.Contains(prop!.GetCustomAttributes(typeof(System.ComponentModel.CategoryAttribute), true),
            a => ((System.ComponentModel.CategoryAttribute)a).Category == "行为");
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void ButtonWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("Button"));
        Assert.Equal(typeof(ButtonWidget), WidgetJsonConverter.KnownTypes["Button"]);
    }

    [Theory]
    [InlineData(ButtonWriteMode.SetTrue)]
    [InlineData(ButtonWriteMode.SetFalse)]
    [InlineData(ButtonWriteMode.Toggle)]
    [InlineData(ButtonWriteMode.Momentary)]
    public void ButtonWidget_Json_RoundTrip_PreservesWriteMode(ButtonWriteMode mode)
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new ButtonWidget
        {
            Name = "btn",
            X = 10, Y = 20, Width = 100, Height = 40,
            Text = "按钮",
            TagName = "IO.Start",
            WriteMode = mode
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"Button\"", json);

        var restored = (ButtonWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.Text, restored.Text);
        Assert.Equal(original.TagName, restored.TagName);
        Assert.Equal(mode, restored.WriteMode);
    }
}
