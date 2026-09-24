using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hmi.Tests;

/// <summary>
/// 事件列表（EventDisplayWidget）测试：验证事件流缓冲（EventLogBuffer）入队/容量/订阅、
/// 按 LevelFilter 过滤、级别→刷子映射、列式行结构（所见即所得）、JSON 往返。
/// </summary>
public class EventDisplayTests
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

    private static EventLogEntry Entry(string level, string message) => new()
    {
        Timestamp = DateTime.UtcNow,
        Level = level,
        Module = "Test",
        Message = message
    };

    // ─── EventLogBuffer 缓冲逻辑 ───

    [Fact]
    public void EventLogBuffer_AddAndSnapshot()
    {
        var buf = new EventLogBuffer();
        buf.Add(Entry("Info", "启动"));
        buf.Add(Entry("Error", "故障"));
        Assert.Equal(2, buf.Count);
        Assert.Equal(2, buf.Snapshot().Count);
        Assert.Equal("故障", buf.Snapshot()[1].Message);
    }

    [Fact]
    public void EventLogBuffer_Capacity_DropsOldest()
    {
        var buf = new EventLogBuffer(3);
        buf.Add(Entry("Info", "e1"));
        buf.Add(Entry("Info", "e2"));
        buf.Add(Entry("Info", "e3"));
        buf.Add(Entry("Info", "e4")); // 超出容量，丢弃 e1
        Assert.Equal(3, buf.Count);
        Assert.Equal("e2", buf.Snapshot()[0].Message);
    }

    [Fact]
    public void EventLogBuffer_EntryAdded_FiresOnAdd()
    {
        var buf = new EventLogBuffer();
        EventLogEntry? received = null;
        buf.EntryAdded += e => received = e;
        var entry = Entry("Audit", "登录");
        buf.Add(entry);
        Assert.Same(entry, received);
    }

    [Fact]
    public void EventLogBuffer_Clear_Empties()
    {
        var buf = new EventLogBuffer();
        buf.Add(Entry("Info", "e1"));
        buf.Clear();
        Assert.Equal(0, buf.Count);
    }

    /// <summary>
    /// 版本号语义：每次入队/清空自增，供 200ms 刷新的消费端先判"缓冲变没变"，
    /// 没变就不必 Snapshot()（原先每 tick 都拷一份列表）。
    /// </summary>
    [Fact]
    public void EventLogBuffer_Version_IncreasesOnAddAndClear()
    {
        var buf = new EventLogBuffer();
        var initial = buf.Version;

        buf.Add(Entry("Info", "e1"));
        var afterAdd = buf.Version;
        Assert.True(afterAdd > initial, "入队后版本号必须增加");

        buf.Add(Entry("Info", "e2"));
        Assert.True(buf.Version > afterAdd, "再次入队后版本号必须继续增加");

        var beforeClear = buf.Version;
        buf.Clear();
        Assert.True(buf.Version > beforeClear, "清空后版本号必须增加（消费端据此重建为「无事件」）");
    }

    // ─── 控件契约与默认值 ───

    [Fact]
    public void EventDisplayWidget_Implements_BorderInterface()
    {
        var w = new EventDisplayWidget();
        Assert.IsAssignableFrom<IHasBorder>(w);
    }

    [Fact]
    public void EventDisplayWidget_DefaultLevelFilter_IsAll()
    {
        var w = new EventDisplayWidget();
        Assert.Equal("All", w.LevelFilter);
    }

    // ─── 级别 → 刷子映射 ───

    [Theory]
    [InlineData("Error", 255, 0, 0)]       // Red
    [InlineData("Warning", 255, 165, 0)]   // Orange
    [InlineData("Audit", 0, 255, 255)]     // Cyan
    [InlineData("Info", 245, 245, 245)]    // WhiteSmoke
    [InlineData("Unknown", 245, 245, 245)] // default → WhiteSmoke
    public void EventLevelBrush_MapsLevels(string level, byte r, byte g, byte b)
    {
        var brush = (SolidColorBrush)ScreenRenderer.EventLevelBrush(level);
        Assert.Equal(r, brush.Color.R);
        Assert.Equal(g, brush.Color.G);
        Assert.Equal(b, brush.Color.B);
    }

    // ─── BuildEventRow 列式结构（STA）───

    [Fact]
    public void BuildEventRow_HasTimeLevelMessage_Columns()
    {
        StaRun(() =>
        {
            var row = (DockPanel)ScreenRenderer.BuildEventRow("14:30:01", "Error", "设备故障", 11);
            Assert.Equal(3, row.Children.Count); // 时间 / 级别 / 消息
            var timeTb = (TextBlock)row.Children[0];
            Assert.Equal(70, timeTb.Width);
            Assert.Equal("14:30:01", timeTb.Text);
            var levelTb = (TextBlock)row.Children[1];
            Assert.Equal("[Error]", levelTb.Text);
            Assert.Equal(80, levelTb.Width);
            var msgTb = (TextBlock)row.Children[2];
            Assert.Equal("设备故障", msgTb.Text);
        });
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void EventDisplayWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("EventDisplay"));
        Assert.Equal(typeof(EventDisplayWidget), WidgetJsonConverter.KnownTypes["EventDisplay"]);
    }

    [Fact]
    public void EventDisplayWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new EventDisplayWidget
        {
            Name = "eventList",
            X = 30, Y = 50, Width = 500, Height = 300,
            LevelFilter = "Warning",
            BackgroundColor = new ColorArgb(255, 20, 20, 20)
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"EventDisplay\"", json);

        var restored = (EventDisplayWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.LevelFilter, restored.LevelFilter);
        Assert.Equal(original.BackgroundColor, restored.BackgroundColor);
    }
}
