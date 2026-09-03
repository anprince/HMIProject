using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hmi.Tests;

/// <summary>
/// 数值控件（NumericWidget）测试：验证 NumDisplay/NumInput 合并后的统一控件
/// 默认仅显示（AllowInput=false）、属性融合、序列化往返。
/// </summary>
public class NumericWidgetTests
{
    // ─── 默认值契约 ───

    [Fact]
    public void NumericWidget_DefaultAllowInput_IsFalse()
    {
        // 用户确认：新数值控件默认仅显示，需手动开启输入
        var w = new NumericWidget();
        Assert.False(w.AllowInput);
    }

    [Fact]
    public void NumericWidget_DisplayAndInputProps_Merged()
    {
        // 融合原 NumDisplay（Decimals/Unit/FontColor）+ NumInput（Min/Max/Step/DefaultValue/IsEnabled）
        var w = new NumericWidget
        {
            Decimals = 2,
            Unit = "℃",
            Min = -50,
            Max = 300,
            Step = 0.5,
            DefaultValue = 25,
            AllowInput = true,
            IsEnabled = true
        };
        Assert.Equal(2, w.Decimals);
        Assert.Equal("℃", w.Unit);
        Assert.Equal(-50, w.Min);
        Assert.Equal(300, w.Max);
        Assert.Equal(0.5, w.Step);
        Assert.Equal(25, w.DefaultValue);
        Assert.True(w.AllowInput);
        Assert.True(w.IsEnabled);
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void NumericWidget_IsRegisteredInJsonConverter()
    {
        // 触发 WidgetTypeRegistration 静态构造，把 Numeric → NumericWidget 注册进 WidgetJsonConverter
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("Numeric"));
        Assert.Equal(typeof(NumericWidget), WidgetJsonConverter.KnownTypes["Numeric"]);
    }

    [Fact]
    public void NumericWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new NumericWidget
        {
            Name = "numTemp",
            X = 10, Y = 20, Width = 160, Height = 50,
            TagName = "TEMP_PV",
            Decimals = 1,
            Unit = " ℃",
            Min = 0,
            Max = 300,
            AllowInput = true,
            FontColor = new ColorArgb(255, 45, 130, 210)
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"Numeric\"", json);

        var restored = (NumericWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.TagName, restored.TagName);
        Assert.Equal(original.Decimals, restored.Decimals);
        Assert.Equal(original.Unit, restored.Unit);
        Assert.Equal(original.Min, restored.Min);
        Assert.Equal(original.Max, restored.Max);
        Assert.Equal(original.AllowInput, restored.AllowInput);
        Assert.Equal(original.FontColor, restored.FontColor);
    }

    [Fact]
    public void NumericWidget_Implements_BindingAndAppearanceInterfaces()
    {
        var w = new NumericWidget();
        // 数据绑定 + 边框 + 字体 + 交互四类契约必须齐全
        Assert.IsAssignableFrom<DataBoundWidget>(w);
        Assert.IsAssignableFrom<IHasBorder>(w);
        Assert.IsAssignableFrom<IHasFont>(w);
        Assert.IsAssignableFrom<IHasInteraction>(w);
    }
}
