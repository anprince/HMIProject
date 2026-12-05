using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 控件登记一致性 + 本次审阅修复点的回归测试：
/// <para>
/// ① 登记漂移防线：新增 Widget 子类若漏登记（WidgetTypeRegistration 的 JSON 鉴别名 /
///    WidgetRegistry.CreateDefault 的 Schema），加载即静默丢控件——用反射扫描全部子类逐一对账。
/// ② DeepClone 集合深拷：复制/粘贴、克隆画面不得与原控件共享列表引用。
/// ③ Polyline/Polygon 顶点回填保护：存盘再加载不丢自定义顶点（Points 先于 SegmentCount 回填）。
/// ④ ToggleSwitch 真视觉：ApplyToggleState 切换轨道色/圆钮侧/文字（设计/运行共用）。
/// ⑤ UserLoginWidget 不得再用 new 隐藏基类 MinSecurityLevel（安全门读基类引用）。
/// </para>
/// WPF 元素必须在 STA 线程创建，涉及渲染的用例统一经 RunInSta 执行。
/// </summary>
public class WidgetRegistrationDriftTests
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

    /// <summary>与 ProjectService.JsonOptions 同口径（序列化往返测试必须用同一套选项）。</summary>
    private static JsonSerializerOptions Options() => new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        IncludeFields = true,
        Converters = { new WidgetJsonConverter(), new ColorArgbJsonConverter() }
    };

    private static IReadOnlyList<Type> ConcreteWidgetTypes()
        => typeof(Widget).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(Widget).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

    // ══════════════════════════════════════════════════════════════
    // ① 登记漂移防线
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 每个 Widget 子类的「类名去 Widget 后缀」鉴别名都必须已注册到 WidgetJsonConverter——
    /// 漏登记的表现是：保存正常（$type 由类名派生），加载时被静默跳过，控件丢失。
    /// </summary>
    [Fact]
    public void EveryWidgetSubclass_IsRegisteredForPolymorphicJson()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);

        var missing = ConcreteWidgetTypes()
            .Where(t => !WidgetJsonConverter.KnownTypes.ContainsKey(WidgetJsonConverter.ComputeDiscriminator(t)))
            .Select(t => t.Name)
            .ToList();

        Assert.True(missing.Count == 0,
            "以下控件类未注册多态序列化（请在 WidgetTypeRegistration 或 WidgetRegistry.RegisterWidget 补登记）: "
            + string.Join(", ", missing));
    }

    /// <summary>
    /// 每个 Widget 子类都必须在默认注册表里有 Schema（工具箱/渲染/MCP list_widget_types 的共同来源）——
    /// 漏登记的表现是：类型存在但画布渲染直接抛「未注册到 WidgetRegistry」。
    /// </summary>
    [Fact]
    public void EveryWidgetSubclass_HasSchemaInDefaultRegistry()
    {
        var registry = WidgetRegistry.CreateDefault();

        var missing = ConcreteWidgetTypes()
            .Where(t => registry.GetSchema(t) == null)
            .Select(t => t.Name)
            .ToList();

        Assert.True(missing.Count == 0,
            "以下控件类未注册 Schema（请在 WidgetRegistry.CreateDefault 补 RegisterWidget）: "
            + string.Join(", ", missing));
    }

    // ══════════════════════════════════════════════════════════════
    // ② DeepClone 集合深拷
    // ══════════════════════════════════════════════════════════════

    /// <summary>组容器克隆后 Children 必须是独立列表且子控件各自克隆（否则粘贴出的两个组互相牵连）。</summary>
    [Fact]
    public void GroupContainer_DeepClone_DoesNotShareChildrenList()
    {
        var group = new GroupContainerWidget();
        group.Children.Add(new TextLabelWidget { Text = "子1" });
        group.Children.Add(new ButtonWidget { Text = "子2" });

        var clone = (GroupContainerWidget)group.DeepClone();

        Assert.NotSame(group.Children, clone.Children);
        Assert.Equal(2, clone.Children.Count);
        Assert.NotSame(group.Children[0], clone.Children[0]);
        Assert.NotEqual(group.Children[0].Id, clone.Children[0].Id);

        // 克隆的列表原地修改不影响原件
        clone.Children.Add(new TextLabelWidget());
        Assert.Equal(2, group.Children.Count);
    }

    /// <summary>趋势 TagNames / 表格 CellTexts / 柱状图 Bars 等集合克隆后不得共享引用。</summary>
    [Fact]
    public void CollectionProperties_DeepClone_AreIndependent()
    {
        var trend = new RealtimeTrendWidget();
        trend.TagNames.Add("数值.Speed");
        var trendClone = (RealtimeTrendWidget)trend.DeepClone();
        Assert.NotSame(trend.TagNames, trendClone.TagNames);
        trendClone.TagNames.Add("数值.Temp");
        Assert.Single(trend.TagNames);

        var table = new TableWidget();
        table.CellTexts.Add("A1");
        var tableClone = (TableWidget)table.DeepClone();
        Assert.NotSame(table.CellTexts, tableClone.CellTexts);
        tableClone.CellTexts[0] = "changed";
        Assert.Equal("A1", table.CellTexts[0]);

        var bar = new BarGraphWidget();
        bar.Bars.Add(new BarItem { Label = "1#", TagName = "数值.P", Value = 5 });
        var barClone = (BarGraphWidget)bar.DeepClone();
        Assert.NotSame(bar.Bars, barClone.Bars);
        Assert.NotSame(bar.Bars[0], barClone.Bars[0]);   // 可变元素也要换实例
        barClone.Bars[0].Value = 99;
        Assert.Equal(5, bar.Bars[0].Value);

        var pie = new PieChartWidget();
        pie.Slices.Add(new PieSlice { Label = "A", TagName = "数值.X", Value = 1 });
        var pieClone = (PieChartWidget)pie.DeepClone();
        Assert.NotSame(pie.Slices, pieClone.Slices);
        Assert.NotSame(pie.Slices[0], pieClone.Slices[0]);
    }

    // ══════════════════════════════════════════════════════════════
    // ③ Polyline/Polygon 顶点存盘往返
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 自定义顶点经保存/加载往返必须原样保留：JSON 里 Points 先于 SegmentCount 回填，
    /// SegmentCount 的 setter 不得把刚加载的顶点重建掉。
    /// </summary>
    [Fact]
    public void Polyline_CustomPoints_SurviveJsonRoundTrip()
    {
        var polyline = new PolylineWidget { Width = 200, Height = 100 };
        polyline.Points.Clear();
        polyline.Points.Add(new PointD(1, 2));
        polyline.Points.Add(new PointD(3, 4));
        polyline.Points.Add(new PointD(5, 6));
        polyline.Points.Add(new PointD(7, 8));

        var json = JsonSerializer.Serialize((Widget)polyline, Options());
        var restored = Assert.IsType<PolylineWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));

        Assert.Equal(polyline.Points, restored.Points);
    }

    [Fact]
    public void Polygon_CustomPoints_SurviveJsonRoundTrip()
    {
        var polygon = new PolygonWidget { Width = 120, Height = 90 };
        polygon.Points.Clear();
        for (var i = 0; i < 5; i++)
            polygon.Points.Add(new PointD(i * 10, i * 7));

        var json = JsonSerializer.Serialize((Widget)polygon, Options());
        var restored = Assert.IsType<PolygonWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));

        Assert.Equal(polygon.Points, restored.Points);
    }

    /// <summary>顶点数量变化时仍要重新生成等分顶点（SegmentCount 的正常编辑路径）。</summary>
    [Fact]
    public void Polyline_ChangingSegmentCount_RegeneratesPoints()
    {
        var polyline = new PolylineWidget { Width = 200, Height = 100 };
        Assert.Equal(4, polyline.Points.Count);

        polyline.SegmentCount = 8;
        Assert.Equal(8, polyline.Points.Count);
        Assert.Equal(new PointD(10, 90), polyline.Points[0]);   // 生成逻辑不受守卫影响
    }

    // ══════════════════════════════════════════════════════════════
    // ④ ToggleSwitch 真视觉
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 开关渲染出轨道/圆钮/文字三件套；ApplyToggleState 切换时圆钮换列、文字换文案、轨道换色。
    /// </summary>
    [Fact]
    public void ToggleSwitch_RendersVisual_AppliesState()
    {
        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(WidgetRegistry.Default, s => s);
            var fe = renderer.Render(new ToggleSwitchWidget { Width = 100, Height = 40, OnText = "启动" }, false);

            // 刚渲染出的元素还没经过布局：ContentPresenter 的内容未物化，视觉树里搜不到子元素，
            // 必须先走一次 Measure/Arrange（运行端不存在此问题——刷新发生在画面布局完成之后）
            fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            fe.Arrange(new Rect(0, 0, fe.Width, fe.Height));
            fe.UpdateLayout();

            var track = ScreenRenderer.FindTaggedChild<Border>(fe, "ToggleTrack");
            var thumb = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "ToggleThumb");
            var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "ToggleText");
            Assert.NotNull(track);
            Assert.NotNull(thumb);
            Assert.NotNull(text);

            // 关闭态：圆钮在 0 列
            Assert.Equal(0, Grid.GetColumn(thumb!));

            var widget = new ToggleSwitchWidget { Width = 100, Height = 40, OnText = "启动", OffText = "停止" };
            ScreenRenderer.ApplyToggleState(fe, widget, isOn: true);
            Assert.Equal(1, Grid.GetColumn(thumb!));
            Assert.Equal("启动", text!.Text);

            ScreenRenderer.ApplyToggleState(fe, widget, isOn: false);
            Assert.Equal(0, Grid.GetColumn(thumb!));
            Assert.Equal("停止", text!.Text);
        });
    }

    // ══════════════════════════════════════════════════════════════
    // ⑤ UserLoginWidget 安全级别走基类
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// MinSecurityLevel 必须声明在 Widget 基类上（且 UserLogin 上只有一份）：
    /// 运行时安全门通过基类引用读取，用 new 隐藏会让配置变成死旋钮。
    /// </summary>
    [Fact]
    public void UserLoginWidget_MinSecurityLevel_ComesFromBase()
    {
        var props = typeof(UserLoginWidget).GetProperties(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(p => p.Name == nameof(Widget.MinSecurityLevel))
            .ToList();

        var declaredOnDerived = props.Where(p => p.DeclaringType == typeof(UserLoginWidget)).ToList();
        Assert.True(declaredOnDerived.Count == 0,
            "UserLoginWidget 不得用 new 隐藏基类 MinSecurityLevel（安全门读基类引用会拿到 0）");
        Assert.Equal(typeof(Widget), typeof(UserLoginWidget).GetProperty(nameof(Widget.MinSecurityLevel))!.DeclaringType);
    }

    // ══════════════════════════════════════════════════════════════
    // ⑥ 音频播放控件
    // ══════════════════════════════════════════════════════════════

    /// <summary>音频控件渲染出卡片（图标/文件名/循环徽标），不再是被拦截的占位假按钮。</summary>
    [Fact]
    public void SoundPlayer_RendersVisualWithFileNameAndLoopBadge()
    {
        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(WidgetRegistry.Default, s => s);
            var fe = renderer.Render(new SoundPlayerWidget
            {
                Width = 200,
                Height = 46,
                File = @"C:\sounds\alert.wav",
                Loop = true,
                Volume = 60,
            }, false);

            // 新渲染元素需先走一次布局，ContentPresenter 的内容才会进入视觉树（同 ToggleSwitch 测试）
            fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            fe.Arrange(new Rect(0, 0, fe.Width, fe.Height));
            fe.UpdateLayout();

            Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "SoundIcon"));
            var label = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "SoundLabel");
            Assert.NotNull(label);
            Assert.Equal("alert.wav", label!.Text);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "SoundLoopBadge"));
        });
    }

    /// <summary>未配置文件时显示占位文案（走 @lang 翻译链），且不渲染循环徽标。</summary>
    [Fact]
    public void SoundPlayer_WithoutFile_ShowsFallbackLabel()
    {
        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(WidgetRegistry.Default, s => s);
            var fe = renderer.Render(new SoundPlayerWidget { Width = 200, Height = 46, File = "" }, false);

            fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            fe.Arrange(new Rect(0, 0, fe.Width, fe.Height));
            fe.UpdateLayout();

            var label = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "SoundLabel");
            Assert.NotNull(label);
            Assert.Equal("@lang:sound_player", label!.Text);   // 测试解析器 s => s 原样返回
            Assert.Null(ScreenRenderer.FindTaggedChild<TextBlock>(fe, "SoundLoopBadge"));
        });
    }

    /// <summary>音频配置（文件/循环/音量）随工程保存/加载往返无损。</summary>
    [Fact]
    public void SoundPlayer_Configuration_SurvivesJsonRoundTrip()
    {
        var w = new SoundPlayerWidget { File = @"sounds\alert.wav", Loop = true, Volume = 65 };
        var json = JsonSerializer.Serialize((Widget)w, Options());
        var restored = Assert.IsType<SoundPlayerWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));

        Assert.Equal(@"sounds\alert.wav", restored.File);
        Assert.True(restored.Loop);
        Assert.Equal(65, restored.Volume);
    }

    /// <summary>
    /// 每个数据绑定控件的 Schema 都要暴露「地址偏移 / 偏移索引变量」两行，且编辑器口径正确
    /// （Numeric / TagPicker）。漏了的话：属性面板看不到、AI/自动化侧也生成不出来。
    /// </summary>
    [Fact]
    public void DataBoundWidgetSchema_ExposesAddressOffsetRows()
    {
        var registry = WidgetRegistry.CreateDefault();
        var dataBoundSchemas = registry.GetAllSchemas()
            .Where(s => typeof(IHasDataBinding).IsAssignableFrom(s.WidgetType))
            .ToList();

        Assert.NotEmpty(dataBoundSchemas);

        foreach (var schema in dataBoundSchemas)
        {
            var offset = schema.Properties.FirstOrDefault(p =>
                p.Name == nameof(IHasDataBinding.DirectAddressOffset));
            Assert.NotNull(offset);
            Assert.Equal("Numeric", offset!.Editor);

            var indexTag = schema.Properties.FirstOrDefault(p =>
                p.Name == nameof(IHasDataBinding.DirectAddressOffsetTag));
            Assert.NotNull(indexTag);
            Assert.Equal("TagPicker", indexTag!.Editor);
        }
    }
}
