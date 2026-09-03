using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hmi.Tests;

/// <summary>
/// 报警条（AlarmBarWidget）测试：验证实现 IHasBorder 后属性面板出现背景/边框/圆角，
/// 且默认值与原硬编码外观（黑底 20/20/20、深灰边 80/80/80、1px、直角）完全一致防视觉回归。
/// </summary>
public class AlarmBarTests
{
    // ─── 接口契约 ───

    [Fact]
    public void AlarmBarWidget_Implements_FontAndBorderInterfaces()
    {
        // 报警条既是文本显示（IHasFont）又是外观可配容器（IHasBorder）
        var w = new AlarmBarWidget();
        Assert.IsAssignableFrom<IHasFont>(w);
        Assert.IsAssignableFrom<IHasBorder>(w);
    }

    // ─── 默认值契约（与原硬编码一致，防视觉回归）───

    [Fact]
    public void AlarmBarWidget_DefaultBorder_MatchesLegacyHardcodedAppearance()
    {
        var w = new AlarmBarWidget();
        // 原 RenderAlarmBar 硬编码：Background=Color.FromRgb(20,20,20)、BorderBrush=Color.FromRgb(80,80,80)、1px、直角
        Assert.NotNull(w.BackgroundColor);
        Assert.Equal(new ColorArgb(255, 20, 20, 20), w.BackgroundColor);
        Assert.NotNull(w.BorderBrush);
        Assert.Equal(new ColorArgb(255, 80, 80, 80), w.BorderBrush);
        Assert.Equal(1, w.BorderThickness);
        Assert.Equal(0, w.BorderRadius);
    }

    [Fact]
    public void AlarmBarWidget_DefaultFont_IsNormalLeftCenter()
    {
        var w = new AlarmBarWidget();
        Assert.Null(w.FontFamily);
        Assert.Equal(WidgetFontWeight.Normal, w.FontWeight);
        Assert.Equal(WidgetFontStyle.Normal, w.FontStyle);
        Assert.Equal(WidgetTextAlignment.Left, w.TextAlignment);
        Assert.Equal(WidgetVerticalAlignment.Center, w.VerticalAlignment);
        Assert.True(w.Blink);
    }

    // ─── 属性面板可见性（反射层面验证 4 项外观属性）───

    [Fact]
    public void AlarmBarWidget_BorderProps_ExposeCategoryAndDefault()
    {
        var type = typeof(AlarmBarWidget);
        foreach (var propName in new[] { nameof(AlarmBarWidget.BackgroundColor), nameof(AlarmBarWidget.BorderBrush),
                                          nameof(AlarmBarWidget.BorderThickness), nameof(AlarmBarWidget.BorderRadius) })
        {
            var prop = type.GetProperty(propName);
            Assert.NotNull(prop);
            // PropertyGrid 按 [Category] 分组，存在 Category 特性即会出现在属性面板
            Assert.Contains(prop!.GetCustomAttributes(typeof(System.ComponentModel.CategoryAttribute), true),
                a => ((System.ComponentModel.CategoryAttribute)a).Category == "外观");
        }
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void AlarmBarWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("AlarmBar"));
        Assert.Equal(typeof(AlarmBarWidget), WidgetJsonConverter.KnownTypes["AlarmBar"]);
    }

    [Fact]
    public void AlarmBarWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new AlarmBarWidget
        {
            Name = "alarmBar",
            X = 80, Y = 650, Width = 600, Height = 30,
            FontFamily = "微软雅黑",
            Blink = true,
            BackgroundColor = new ColorArgb(255, 30, 30, 30),
            BorderBrush = new ColorArgb(255, 100, 100, 100),
            BorderThickness = 2,
            BorderRadius = 4
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"AlarmBar\"", json);

        var restored = (AlarmBarWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.FontFamily, restored.FontFamily);
        Assert.Equal(original.Blink, restored.Blink);
        Assert.Equal(original.BackgroundColor, restored.BackgroundColor);
        Assert.Equal(original.BorderBrush, restored.BorderBrush);
        Assert.Equal(original.BorderThickness, restored.BorderThickness);
        Assert.Equal(original.BorderRadius, restored.BorderRadius);
    }
}
