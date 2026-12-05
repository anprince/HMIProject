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
    public void Render_ShowHeaderFalse_CollapsesHeaderButKeepsStructure()
    {
        StaRun(() =>
        {
            var w = new AlarmDisplayWidget { ShowHeader = false, ShowBulkAckButtons = false };
            var fe = new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s).Render(w, designMode: true);

            // 表头元素仍在视觉树里（运行端按 Tag 定位 ListBox 不受影响），只是折叠
            var header = ScreenRenderer.FindTaggedChild<System.Windows.FrameworkElement>(fe, "AlarmHeader");
            Assert.NotNull(header);
            Assert.Equal(System.Windows.Visibility.Collapsed, header!.Visibility);
        });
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

    /// <summary>旧签名（时间/消息/优先级 + 确认按钮）走列配置驱动的新实现，列结构见下。</summary>
    [Fact]
    public void BuildAlarmRow_LegacySignature_KeepsThreeVisibleColumns()
    {
        StaRun(() =>
        {
            var row = (Grid)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12);

            // 色条 + 时间 + 消息 + 优先级 + 类别 + 状态 + 操作员 + 行内按钮
            Assert.Equal(8, row.ColumnDefinitions.Count);
            Assert.Equal(80, row.ColumnDefinitions[1].Width.Value);   // 旧布局：时间列 80
            Assert.Equal(50, row.ColumnDefinitions[3].Width.Value);   // 旧布局：优先级列 50
            // 旧布局不显示类别/状态/操作员（列宽 0 且不加子元素）
            Assert.Equal(0, row.ColumnDefinitions[4].Width.Value);
            Assert.Equal(0, row.ColumnDefinitions[5].Width.Value);
            Assert.Equal(0, row.ColumnDefinitions[6].Width.Value);
            Assert.DoesNotContain(row.Children.OfType<TextBlock>(), t => Grid.GetColumn(t) is 4 or 5 or 6);

            var timeTb = row.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 1);
            Assert.Equal("14:30:00", timeTb.Text);
            var prioTb = row.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 3);
            Assert.Equal("8", prioTb.Text);
        });
    }

    private static ScreenRenderer.AlarmRowData Row(string message = "高温报警", int priority = 8,
        AlarmHistoryStateKind state = AlarmHistoryStateKind.Active, string? category = null, string? op = null)
        => new("14:30:00", message, priority, category, state, "活动", op);

    [Fact]
    public void BuildAlarmRow_AckButton_AddedWhenActionProvided()
    {
        StaRun(() =>
        {
            var ackCalls = 0;
            var row = (Grid)ScreenRenderer.BuildAlarmRow(Row(), ScreenRenderer.AlarmListLayout.Legacy, 12, false, ackAction: () => ackCalls++);

            var actions = row.Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 7);
            var ackBtn = Assert.IsType<Button>(actions.Children[0]);
            Assert.Equal("确认", ackBtn.Content);
            ackBtn.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, ackCalls);
        });
    }

    [Fact]
    public void BuildAlarmRow_JumpButton_UsesSuppliedLocalizedText()
    {
        StaRun(() =>
        {
            var jumpCalls = 0;
            var row = (Grid)ScreenRenderer.BuildAlarmRow(Row(), ScreenRenderer.AlarmListLayout.Legacy, 12, false,
                jumpAction: () => jumpCalls++, jumpText: "跳转");

            var actions = row.Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 7);
            var jumpBtn = Assert.IsType<Button>(actions.Children[0]);
            Assert.Equal("跳转", jumpBtn.Content);
            jumpBtn.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, jumpCalls);
        });
    }

    [Fact]
    public void BuildAlarmRow_NoActions_OmitsActionColumn()
    {
        StaRun(() =>
        {
            // 操作列由调用方传入的动作决定：不传动作（已确认行就是这种）就不该生成按钮列
            var row = (Grid)ScreenRenderer.BuildAlarmRow(Row(state: AlarmHistoryStateKind.Acked), ScreenRenderer.AlarmListLayout.Legacy, 12, isAcked: true);
            Assert.DoesNotContain(row.Children.OfType<StackPanel>(), p => Grid.GetColumn(p) == 7);
        });
    }

    /// <summary>列配置驱动：开启的列才有子元素，且列宽来自控件属性（与历史报警共用同一套列宽语义）。</summary>
    [Fact]
    public void BuildAlarmRow_FullLayout_RendersAllConfiguredColumns()
    {
        StaRun(() =>
        {
            var layout = new ScreenRenderer.AlarmListLayout(
                ShowTime: true, ShowPriority: true, ShowCategory: true, ShowState: true, ShowOperator: true,
                TimeWidth: 140, PriorityWidth: 60, CategoryWidth: 90, StateWidth: 120, OperatorWidth: 90,
                HighlightUnacked: true);

            var row = (Grid)ScreenRenderer.BuildAlarmRow(
                Row(category: "温度", state: AlarmHistoryStateKind.Acked, op: "admin"), layout, 13, isAcked: true);

            Assert.Equal(140, row.ColumnDefinitions[1].Width.Value);
            Assert.Equal(60, row.ColumnDefinitions[3].Width.Value);
            Assert.Equal(90, row.ColumnDefinitions[4].Width.Value);
            Assert.Equal(120, row.ColumnDefinitions[5].Width.Value);
            Assert.Equal(90, row.ColumnDefinitions[6].Width.Value);

            var texts = row.Children.OfType<TextBlock>().ToDictionary(t => Grid.GetColumn(t), t => t.Text);
            Assert.Equal("温度", texts[4]);
            Assert.Equal("活动", texts[5]);
            Assert.Equal("admin", texts[6]);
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

    /// <summary>行内消息文本（列 2）；列配置驱动后，行的第 2 列固定是消息。</summary>
    private static TextBlock MessageOf(Grid row)
        => row.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 2);

    [Fact]
    public void BuildAlarmRow_DisplayColor_OverridesPriorityColor()
    {
        StaRun(() =>
        {
            var custom = new ColorArgb(255, 33, 150, 243); // 蓝色
            var row = (Grid)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, displayColor: custom);
            var msgBrush = (SolidColorBrush)MessageOf(row).Foreground;
            var prioBrush = (SolidColorBrush)row.Children.OfType<TextBlock>()
                .Single(t => Grid.GetColumn(t) == 3).Foreground;

            Assert.Equal(new Color { A = 255, R = 33, G = 150, B = 243 }, msgBrush.Color);
            Assert.Equal(msgBrush.Color, prioBrush.Color);
        });
    }

    [Fact]
    public void BuildAlarmRow_DisplayColorNull_FallsBackToPriority()
    {
        StaRun(() =>
        {
            // 未配置自定义色（null）→ 按优先级（≥8 = 红）
            var row = (Grid)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, displayColor: null);
            var brush = (SolidColorBrush)MessageOf(row).Foreground;

            Assert.Equal(Colors.Red, brush.Color);
        });
    }

    [Fact]
    public void BuildAlarmRow_Acked_DimsMessageAndIgnoresDisplayColor()
    {
        StaRun(() =>
        {
            var custom = new ColorArgb(255, 33, 150, 243);
            var row = (Grid)ScreenRenderer.BuildAlarmRow("14:30:00", "高温报警", 8, 12, isAcked: true, displayColor: custom);
            var brush = (SolidColorBrush)MessageOf(row).Foreground;

            // 已确认报警降饱和优先，忽略自定义色（与历史报警同一取值）
            Assert.Equal(Color.FromRgb(0x9E, 0x9E, 0x9E), brush.Color);
        });
    }
}
