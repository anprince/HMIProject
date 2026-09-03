using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hmi.Tests;

/// <summary>
/// 报警列表（AlarmDisplayWidget）测试：验证实现 IHasFont 后新增字号/行高/表头开关属性，
/// 默认值契约、JSON 往返、优先级→刷子映射、列式行结构（所见即所得）。
/// </summary>
public class AlarmDisplayTests
{
    /// <summary>在 STA 线程执行创建 WPF 元素的断言（WPF 元素构造需 STA）</summary>
    private static void StaRun(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new System.Reflection.TargetInvocationException(error);
    }

    // ─── 接口契约 ───

    [Fact]
    public void AlarmDisplayWidget_Implements_BorderAndFontInterfaces()
    {
        var w = new AlarmDisplayWidget();
        Assert.IsAssignableFrom<IHasBorder>(w);
        Assert.IsAssignableFrom<IHasFont>(w);
    }

    // ─── 新属性默认值契约 ───

    [Fact]
    public void AlarmDisplayWidget_NewDisplayProps_Defaults()
    {
        var w = new AlarmDisplayWidget();
        Assert.Equal(12, w.FontSize);
        Assert.Equal(0, w.RowHeight);       // 0 = 自动行高
        Assert.True(w.ShowHeader);
        Assert.True(w.ShowAcked);
        Assert.Null(w.MinPriority);
        // IHasFont 默认
        Assert.Null(w.FontFamily);
        Assert.Equal(WidgetFontWeight.Normal, w.FontWeight);
    }

    [Fact]
    public void AlarmDisplayWidget_ShowHeader_ControlsVisibility()
    {
        var w = new AlarmDisplayWidget { ShowHeader = false };
        Assert.False(w.ShowHeader);
        // 渲染时表头 Border Visibility=Collapsed，但 Grid 结构不变，运行时定位 ListBox 不受影响
    }

    // ─── 优先级 → 刷子映射（设计/运行共用）───

    [Theory]
    [InlineData(10, 255, 0, 0)]    // Red
    [InlineData(8, 255, 0, 0)]     // Red
    [InlineData(7, 255, 165, 0)]   // Orange
    [InlineData(5, 255, 165, 0)]   // Orange
    [InlineData(4, 255, 255, 0)]   // Yellow
    [InlineData(3, 255, 255, 0)]   // Yellow
    [InlineData(2, 0, 255, 255)]   // Cyan
    [InlineData(0, 0, 255, 255)]   // Cyan
    public void PriorityBrush_MapsThresholds(int priority, byte r, byte g, byte b)
    {
        var brush = (SolidColorBrush)ScreenRenderer.PriorityBrush(priority);
        Assert.Equal(r, brush.Color.R);
        Assert.Equal(g, brush.Color.G);
        Assert.Equal(b, brush.Color.B);
    }

    // ─── BuildAlarmRow 列式结构 ───

    [Fact]
    public void BuildAlarmRow_HasThreeColumnStructure()
    {
        StaRun(() =>
        {
            // 时间80 / 消息 / 优先级50 三列 + DockPanel
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12);
            Assert.Equal(3, row.Children.Count); // 无确认按钮时 = 时间/消息/优先级
            // 时间列固定 80
            var timeTb = (TextBlock)row.Children[0];
            Assert.Equal(80, timeTb.Width);
            Assert.Equal("14:30:00", timeTb.Text);
            // 优先级列固定 50
            var prioTb = (TextBlock)row.Children[2];
            Assert.Equal(50, prioTb.Width);
            Assert.Equal("8", prioTb.Text);
        });
    }

    [Fact]
    public void BuildAlarmRow_AckButton_AddedWhenActionProvided()
    {
        StaRun(() =>
        {
            int ackCalls = 0;
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, ackAction: () => ackCalls++);
            // 有确认按钮 = 时间/消息/优先级 + 确认按钮
            Assert.Equal(4, row.Children.Count);
            var ackBtn = Assert.IsType<Button>(row.Children[3]);
            Assert.Equal("确认", ackBtn.Content);
            ackBtn.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, ackCalls);
        });
    }

    [Fact]
    public void BuildAlarmRow_Acked_DisablesAckButton()
    {
        StaRun(() =>
        {
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, isAcked: true);
            Assert.Equal(3, row.Children.Count); // 已确认报警不加确认按钮
        });
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void AlarmDisplayWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("AlarmDisplay"));
        Assert.Equal(typeof(AlarmDisplayWidget), WidgetJsonConverter.KnownTypes["AlarmDisplay"]);
    }

    [Fact]
    public void AlarmDisplayWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new AlarmDisplayWidget
        {
            Name = "alarmList",
            X = 20, Y = 40, Width = 400, Height = 200,
            ShowAcked = false,
            MinPriority = 3,
            FontSize = 14,
            RowHeight = 24,
            ShowHeader = false,
            FontWeight = WidgetFontWeight.Bold
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"AlarmDisplay\"", json);

        var restored = (AlarmDisplayWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.ShowAcked, restored.ShowAcked);
        Assert.Equal(original.MinPriority, restored.MinPriority);
        Assert.Equal(original.FontSize, restored.FontSize);
        Assert.Equal(original.RowHeight, restored.RowHeight);
        Assert.Equal(original.ShowHeader, restored.ShowHeader);
        Assert.Equal(original.FontWeight, restored.FontWeight);
    }

    // ─── AlarmDef.DisplayColor（方案 A：每条报警单独显示颜色，默认红色）───

    [Fact]
    public void AlarmDef_DisplayColor_DefaultsToRed()
    {
        var def = new AlarmDef();
        Assert.NotNull(def.DisplayColor);
        Assert.Equal(ColorArgb.Red, def.DisplayColor!.Value);
    }

    [Fact]
    public void AlarmDef_DisplayColor_CanSetNull()
    {
        var def = new AlarmDef();
        def.DisplayColor = null;
        Assert.Null(def.DisplayColor);
    }

    [Fact]
    public void AlarmDef_DisplayColor_JsonRoundTrip()
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new ColorArgbJsonConverter() }
        };

        // 默认红色应序列化为 hex 并可往返
        var def1 = new AlarmDef { Message = "A" };
        var json1 = JsonSerializer.Serialize(def1, options);
        Assert.Contains("\"#FF0000\"", json1);
        var back1 = JsonSerializer.Deserialize<AlarmDef>(json1, options);
        Assert.Equal(ColorArgb.Red, back1!.DisplayColor);

        // null（未配置）不落盘，反序列化缺省为默认红色
        def1.DisplayColor = null;
        var jsonNull = JsonSerializer.Serialize(def1, options);
        Assert.DoesNotContain("DisplayColor", jsonNull);
        var backNull = JsonSerializer.Deserialize<AlarmDef>(jsonNull, options);
        Assert.Equal(ColorArgb.Red, backNull!.DisplayColor);

        // 自定义颜色往返
        var custom = new ColorArgb(255, 33, 150, 243);
        def1.DisplayColor = custom;
        var jsonCustom = JsonSerializer.Serialize(def1, options);
        Assert.Contains("\"#2196F3\"", jsonCustom);
        var backCustom = JsonSerializer.Deserialize<AlarmDef>(jsonCustom, options);
        Assert.Equal(custom, backCustom!.DisplayColor);
    }

    [Fact]
    public void BuildAlarmRow_DisplayColor_OverridesPriorityColor()
    {
        StaRun(() =>
        {
            var custom = new ColorArgb(255, 33, 150, 243); // 蓝色
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, displayColor: custom);
            var msgTb = (TextBlock)row.Children[1];
            var prioTb = (TextBlock)row.Children[2];
            var msgBrush = (SolidColorBrush)msgTb.Foreground;
            var prioBrush = (SolidColorBrush)prioTb.Foreground;
            Assert.Equal((byte)33, msgBrush.Color.R);
            Assert.Equal((byte)150, msgBrush.Color.G);
            Assert.Equal((byte)243, msgBrush.Color.B);
            Assert.Equal(msgBrush.Color, prioBrush.Color);
        });
    }

    [Fact]
    public void BuildAlarmRow_DisplayColorNull_FallsBackToPriority()
    {
        StaRun(() =>
        {
            // 未配置自定义色（null）→ 按优先级（≥8 = 红）
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, displayColor: null);
            var msgTb = (TextBlock)row.Children[1];
            var brush = (SolidColorBrush)msgTb.Foreground;
            Assert.Equal((byte)255, brush.Color.R);
            Assert.Equal((byte)0, brush.Color.G);
            Assert.Equal((byte)0, brush.Color.B);
        });
    }

    [Fact]
    public void BuildAlarmRow_Acked_GrayOverridesDisplayColor()
    {
        StaRun(() =>
        {
            var custom = new ColorArgb(255, 33, 150, 243);
            var row = (DockPanel)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, isAcked: true, displayColor: custom);
            var msgTb = (TextBlock)row.Children[1];
            var brush = (SolidColorBrush)msgTb.Foreground;
            // 已确认报警灰显优先，忽略自定义色
            Assert.Equal(Brushes.Gray.Color, brush.Color);
        });
    }
}
