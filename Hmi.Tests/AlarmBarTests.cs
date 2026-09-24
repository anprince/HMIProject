using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Hmi.Tests;

/// <summary>
/// 报警条（AlarmBarWidget）测试：验证实现 IHasBorder 后属性面板出现背景/边框/圆角，
/// 且默认值与原硬编码外观（黑底 20/20/20、深灰边 80/80/80、1px、直角）完全一致防视觉回归；
/// 另覆盖三态显示（静态/横向滚动/多条轮播）的默认值与渲染树结构。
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

    // ─── 三态显示（静态 / 横向滚动 / 多条轮播）───

    [Fact]
    public void AlarmBarWidget_DefaultDisplayMode_IsStatic()
    {
        var w = new AlarmBarWidget();
        // 静态为默认值 → 既有画面零视觉回归
        Assert.Equal(AlarmBarScrollMode.Static, w.ScrollMode);
        Assert.Equal(3, w.DisplayCount);
        Assert.Equal(60, w.ScrollSpeed);
        Assert.Equal(3000, w.CarouselIntervalMs);
        Assert.Equal("", w.TargetScreenId);
    }

    [Fact]
    public void AlarmBarWidget_DisplayModeProps_ExposeBehaviorCategory()
    {
        var type = typeof(AlarmBarWidget);
        foreach (var propName in new[] { nameof(AlarmBarWidget.ScrollMode), nameof(AlarmBarWidget.DisplayCount),
                                          nameof(AlarmBarWidget.ScrollSpeed), nameof(AlarmBarWidget.CarouselIntervalMs),
                                          nameof(AlarmBarWidget.TargetScreenId) })
        {
            var prop = type.GetProperty(propName);
            Assert.NotNull(prop);
            Assert.Contains(prop!.GetCustomAttributes(typeof(System.ComponentModel.CategoryAttribute), true),
                a => ((System.ComponentModel.CategoryAttribute)a).Category == "行为");
        }
    }

    [Fact]
    public void AlarmBarWidget_TargetScreenId_UsesScreenSelectorEditor()
    {
        var prop = typeof(AlarmBarWidget).GetProperty(nameof(AlarmBarWidget.TargetScreenId));
        var editor = prop!.GetCustomAttributes(typeof(WidgetEditorAttribute), true)
            .Cast<WidgetEditorAttribute>().Single();
        Assert.Equal("ScreenSelector", editor.Editor);
    }

    [Fact]
    public void Render_StaticMode_KeepsLegacyTextOnlyTree() => RunInSta(() =>
    {
        var fe = Render(new AlarmBarWidget { ScrollMode = AlarmBarScrollMode.Static });
        var root = Assert.IsType<Border>(fe);                                  // 根元素即外层 Border（Tag 被 ApplyCommon 覆盖为 Widget）
        var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarText");

        Assert.NotNull(text);
        Assert.Same(text, root.Child);                                         // 静态：Border 直挂文本，与旧结构一致
        Assert.Null(ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmBarAccent"));
    });

    [Fact]
    public void Render_ScrollMode_HasAccentBarScrollableTextAndCount() => RunInSta(() =>
    {
        var fe = Render(new AlarmBarWidget { ScrollMode = AlarmBarScrollMode.Scroll });
        var accent = ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmBarAccent");
        var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarText");
        var count = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarCount");

        Assert.NotNull(accent);
        Assert.NotNull(text);
        Assert.NotNull(count);
        Assert.Equal(Visibility.Visible, count!.Visibility);                   // 滚动：右侧固定显示剩余计数
        Assert.IsType<System.Windows.Media.TranslateTransform>(text!.RenderTransform);
        Assert.Equal(TextTrimming.None, text.TextTrimming);                    // 完整消息参与滚动，不截断
    });

    [Fact]
    public void Render_CarouselMode_HidesSeparateCount() => RunInSta(() =>
    {
        var fe = Render(new AlarmBarWidget { ScrollMode = AlarmBarScrollMode.Carousel, DisplayCount = 5 });
        var accent = ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmBarAccent");
        var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarText");
        var count = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarCount");

        Assert.NotNull(accent);
        Assert.NotNull(text);
        Assert.NotNull(count);
        Assert.Equal(Visibility.Collapsed, count!.Visibility);                 // 轮播：i/N 前缀已在文本里，不再另设计数
    });

    [Fact]
    public void Render_AppliesDeclaredBorderOnRoot() => RunInSta(() =>
    {
        // 回归：ApplyCommon 只给 Control 应用边框，Border 承载的控件此前丢掉了自己声明的 1px 灰边
        var fe = Render(new AlarmBarWidget());
        var root = Assert.IsType<Border>(fe);

        Assert.NotNull(root.BorderBrush);
        Assert.Equal(1, root.BorderThickness.Left);
    });

    /// <summary>在专用 STA 线程上执行用例（WPF FrameworkElement 要求 STA），异常回传到测试线程。</summary>
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    private static FrameworkElement Render(AlarmBarWidget widget)
    {
        widget.Width = 600;
        widget.Height = 30;
        return new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s).Render(widget, designMode: false);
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
