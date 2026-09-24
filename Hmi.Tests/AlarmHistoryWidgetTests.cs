using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hmi.Tests;

/// <summary>
/// 历史报警（AlarmHistoryWidget）测试：控件属性默认值契约、JSON 注册往返、
/// 渲染树结构（过滤栏/表头/列表/空态）、以及数据行的状态推导与列式结构（所见即所得）。
/// 渲染用例在 STA 线程执行（WPF 元素构造要求 STA）。
/// </summary>
public class AlarmHistoryWidgetTests
{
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

    private static FrameworkElement Render(AlarmHistoryWidget widget)
    {
        widget.Width = 800;
        widget.Height = 400;
        return new ScreenRenderer(WidgetRegistry.CreateDefault(), s => s).Render(widget, designMode: false);
    }

    // ─── 接口契约与默认值 ───

    [Fact]
    public void AlarmHistoryWidget_Implements_BorderAndFontInterfaces()
    {
        var w = new AlarmHistoryWidget();
        Assert.IsAssignableFrom<IHasBorder>(w);
        Assert.IsAssignableFrom<IHasFont>(w);
    }

    [Fact]
    public void AlarmHistoryWidget_Defaults_AreDarkTableWithTodayRange()
    {
        var w = new AlarmHistoryWidget();
        Assert.Equal(new ColorArgb(255, 20, 20, 20), w.BackgroundColor);
        Assert.Equal(new ColorArgb(255, 80, 80, 80), w.BorderBrush);
        Assert.Equal(1, w.BorderThickness);
        Assert.Equal(12, w.FontSize);
        Assert.Equal(40, w.RowHeight);
        Assert.True(w.ShowHeader);
        Assert.True(w.ShowFilterBar);
        Assert.True(w.ShowExportButton);
        Assert.Equal(20, w.PageSize);
        Assert.Equal(AlarmHistoryRange.Today, w.DefaultRange);
        Assert.Equal(AlarmHistoryAckFilter.All, w.AckFilter);
        Assert.Equal("", w.CategoryFilter);
        Assert.Null(w.MinPriority);
    }

    [Fact]
    public void AlarmHistoryWidget_Props_ExposeCategoryForPropertyGrid()
    {
        var type = typeof(AlarmHistoryWidget);
        AssertCategory(type, nameof(AlarmHistoryWidget.PageSize), "数据");
        AssertCategory(type, nameof(AlarmHistoryWidget.CategoryFilter), "数据");
        AssertCategory(type, nameof(AlarmHistoryWidget.ShowFilterBar), "行为");
        AssertCategory(type, nameof(AlarmHistoryWidget.FontSize), "外观");
        AssertCategory(type, nameof(AlarmHistoryWidget.RowHeight), "外观");
    }

    private static void AssertCategory(Type type, string propertyName, string expected)
    {
        var prop = type.GetProperty(propertyName);
        Assert.NotNull(prop);
        Assert.Contains(prop!.GetCustomAttributes(typeof(System.ComponentModel.CategoryAttribute), true),
            a => ((System.ComponentModel.CategoryAttribute)a).Category == expected);
    }

    // ─── 序列化 ───

    [Fact]
    public void AlarmHistoryWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("AlarmHistory"));
        Assert.Equal(typeof(AlarmHistoryWidget), WidgetJsonConverter.KnownTypes["AlarmHistory"]);
    }

    [Fact]
    public void AlarmHistoryWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions { Converters = { new WidgetJsonConverter() } };

        var original = new AlarmHistoryWidget
        {
            Name = "history",
            X = 10, Y = 20, Width = 700, Height = 360,
            PageSize = 50,
            DefaultRange = AlarmHistoryRange.Last7Days,
            AckFilter = AlarmHistoryAckFilter.Unacked,
            CategoryFilter = "温度",
            MinPriority = 3,
            RowHeight = 44,
            ShowFilterBar = false
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"AlarmHistory\"", json);

        var restored = (AlarmHistoryWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(50, restored!.PageSize);
        Assert.Equal(AlarmHistoryRange.Last7Days, restored.DefaultRange);
        Assert.Equal(AlarmHistoryAckFilter.Unacked, restored.AckFilter);
        Assert.Equal("温度", restored.CategoryFilter);
        Assert.Equal(3, restored.MinPriority);
        Assert.Equal(44, restored.RowHeight);
        Assert.False(restored.ShowFilterBar);
    }

    // ─── 渲染树 ───

    [Fact]
    public void Render_HasFilterBarHeaderListAndEmptyState() => RunInSta(() =>
    {
        var fe = Render(new AlarmHistoryWidget());

        Assert.NotNull(ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmHistoryFilterBar"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmHistoryHeader"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<ListBox>(fe, "AlarmHistoryList"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryEmpty"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<ProgressBar>(fe, "AlarmHistoryBusy"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryToast"));

        // 过滤栏控件齐备：时间范围 / 自定义起止 / 翻页 / 页码 / 导出
        Assert.NotNull(ScreenRenderer.FindTaggedChild<ComboBox>(fe, "AlarmHistoryRange"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<StackPanel>(fe, "AlarmHistoryCustomRange"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<DatePicker>(fe, "AlarmHistoryFrom"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<DatePicker>(fe, "AlarmHistoryTo"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryPrev"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryNext"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryPageLabel"));
        Assert.NotNull(ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryExport"));
    });

    [Fact]
    public void Render_HonorsVisibilitySwitches() => RunInSta(() =>
    {
        var fe = Render(new AlarmHistoryWidget { ShowFilterBar = false, ShowExportButton = false, ShowHeader = false });

        Assert.Null(ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmHistoryFilterBar"));
        Assert.Null(ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryExport"));
        var header = ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmHistoryHeader");
        Assert.NotNull(header);
        Assert.Equal(Visibility.Collapsed, header!.Visibility);   // 表头保留结构、折叠显示（列宽由同一套常量保证对齐）
    });

    [Fact]
    public void Render_DesignMode_FillsSampleRows() => RunInSta(() =>
    {
        // 设计模式（Studio 预览）填示例行：活动/已清除/已确认各一，便于所见即所得
        var registry = WidgetRegistry.CreateDefault();
        var w = new AlarmHistoryWidget { Width = 800, Height = 400 };
        var fe = new ScreenRenderer(registry, s => s).Render(w, designMode: true);

        var list = ScreenRenderer.FindTaggedChild<ListBox>(fe, "AlarmHistoryList");
        Assert.NotNull(list);
        Assert.Equal(3, list!.Items.Count);
    });

    [Fact]
    public void Render_OnTwoThreads_DoesNotShareUnfrozenFreezables()
    {
        // 静态共享的 Freezable（画刷）若未冻结会记住首个创建线程：
        // UI 线程渲染一次、离线出图的 STA 渲染线程再渲染一次，就会抛
        // 「无法使用属于与父 Freezable 不同的线程的 DependencyObject」——整张画面出图直接失败（实测于 MCP 联机出图）。
        // 这里用两个彼此独立的 STA 线程复现"先 UI 线程、后渲染线程"的时序，
        // 且必须真的走一次渲染（只构造可视树不触发 Freezable 的线程校验）。
        RunInSta(() => RenderAndRasterize(new AlarmHistoryWidget()));
        RunInSta(() => RenderAndRasterize(new AlarmHistoryWidget()));
    }

    /// <summary>渲染并光栅化一帧——Freezable 的线程归属校验只在渲染通道里发生。</summary>
    private static void RenderAndRasterize(AlarmHistoryWidget widget)
    {
        var fe = Render(widget);
        fe.Measure(new Size(800, 400));
        fe.Arrange(new Rect(0, 0, 800, 400));
        fe.UpdateLayout();

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            800, 400, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(fe);
    }

    // ─── 数据行 ───

    [Fact]
    public void ResolveHistoryState_PrefersAckedThenCleared() 
    {
        var raised = new DateTime(2026, 9, 24, 8, 0, 0, DateTimeKind.Utc);
        Assert.Equal(AlarmHistoryStateKind.Active, ScreenRenderer.ResolveHistoryState(new AlarmRecord { Raised = raised }));
        Assert.Equal(AlarmHistoryStateKind.Cleared, ScreenRenderer.ResolveHistoryState(new AlarmRecord { Raised = raised, Cleared = raised }));
        Assert.Equal(AlarmHistoryStateKind.Acked, ScreenRenderer.ResolveHistoryState(new AlarmRecord { Raised = raised, Cleared = raised, Acked = raised }));
    }

    [Fact]
    public void BuildAlarmHistoryRow_LaysOutSixAlignedColumns() => RunInSta(() =>
    {
        var record = new AlarmRecord
        {
            Raised = new DateTime(2026, 9, 24, 8, 15, 0, DateTimeKind.Utc),
            Priority = 9,
            Message = "急停触发",
            Operator = "admin",
            Cleared = new DateTime(2026, 9, 24, 8, 20, 0, DateTimeKind.Utc)
        };

        var row = (Grid)ScreenRenderer.BuildAlarmHistoryRow(record, "09-24 16:15:00", "已清除", 12);

        // 6 列：3px 状态色条 | 时间 | 消息 | 优先级 | 状态 | 操作员
        Assert.Equal(6, row.ColumnDefinitions.Count);

        var cells = row.Children.OfType<TextBlock>()
            .Select(tb => (Column: Grid.GetColumn(tb), Text: tb.Text))
            .ToList();
        Assert.Contains(cells, c => c.Column == 1 && c.Text == "09-24 16:15:00");
        Assert.Contains(cells, c => c.Column == 2 && c.Text == "急停触发");
        Assert.Contains(cells, c => c.Column == 3 && c.Text == "9");
        Assert.Contains(cells, c => c.Column == 4 && c.Text == "已清除");
        Assert.Contains(cells, c => c.Column == 5 && c.Text == "admin");
        // 行只展示：不拦命中，滚动/触摸交给 ListBoxItem
        Assert.False(row.IsHitTestVisible);
    });
    [Fact]
    public void BuildAlarmHistoryRow_StateColors_AreSemanticAndAckedGoesDimmed() => RunInSta(() =>
    {
        // 断言全部在 STA 线程内完成：WPF 元素有线程亲和性，跨线程读 Children/Foreground 会抛
        var raised = new DateTime(2026, 9, 24, 8, 0, 0, DateTimeKind.Utc);

        var active = (Grid)ScreenRenderer.BuildAlarmHistoryRow(new AlarmRecord { Raised = raised, Priority = 9 }, "-", "活动", 12);
        var acked = (Grid)ScreenRenderer.BuildAlarmHistoryRow(new AlarmRecord { Raised = raised, Priority = 9, Acked = raised }, "-", "已确认", 12);

        static Color ColorOf(Grid row, int column, Func<TextBlock, Brush> pick)
            => ((SolidColorBrush)pick(row.Children.OfType<TextBlock>().Single(tb => Grid.GetColumn(tb) == column))).Color;

        // 状态列语义色：活动红 / 已确认绿
        Assert.Equal(Color.FromRgb(0xE5, 0x39, 0x35), ColorOf(active, 4, tb => tb.Foreground));
        Assert.Equal(Color.FromRgb(0x32, 0xCD, 0x32), ColorOf(acked, 4, tb => tb.Foreground));

        // 已确认行整体降饱和：消息列用次级文本色，活动行用主文本色
        Assert.Equal(Color.FromRgb(0xE6, 0xE6, 0xE6), ColorOf(active, 2, tb => tb.Foreground));
        Assert.Equal(Color.FromRgb(0x9E, 0x9E, 0x9E), ColorOf(acked, 2, tb => tb.Foreground));
    });
}
