using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Plugins.Sample;
using Hmi.Plugins.Sample.Widgets;

namespace Hmi.Tests;

/// <summary>
/// 「气缸操作」插件控件测试：验证复合插件控件的两种进阶扩展点——
/// <list type="bullet">
/// <item><see cref="IWriteActionSource"/> 点击写值：动作清单与渲染 ElementTag 对得上；</item>
/// <item><see cref="IExtraTagNamesSource"/> 多绑定轮询：画面级变量收集能扫到四个绑定。</item>
/// </list>
/// 以及基础闭环（Schema 注册 / JSON 往返 / 渲染 Tagged 部件 / ValueUpdater 状态机）。
/// WPF 元素必须在 STA 线程创建，涉及渲染的用例统一经由 RunInSta 执行。
/// </summary>
public class CylinderPluginTests
{
    private const string Disc = SampleWidgetModule.CylinderDiscriminator; // "Cylinder"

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

    private static JsonSerializerOptions Options() => new()
    {
        Converters = { new WidgetJsonConverter() }
    };

    private static WidgetRegistry CreateHostRegistry()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var registry = WidgetRegistry.CreateDefault();
        SampleWidgetModule.RegisterWidgets(registry);
        return registry;
    }

    /// <summary>构造一个四绑定齐全的气缸：输出去向 + 两个到位信号。</summary>
    private static CylinderWidget MakeBoundCylinder() => new()
    {
        GoHomeTag = "cyl.homeOut",
        GoWorkTag = "cyl.workOut",
        HomeSensorTag = "cyl.homeSns",
        WorkSensorTag = "cyl.workSns"
    };

    // ══════════════ 注册与序列化 ══════════════

    [Fact]
    public void Cylinder_Registered_WithRenderFactoryAndUpdater()
    {
        var registry = CreateHostRegistry();
        var schema = registry.GetSchema(Disc);

        Assert.NotNull(schema);
        Assert.Equal("气缸", schema!.DisplayName);
        Assert.Equal("插件示例", schema.Category);
        Assert.NotNull(schema.RenderFactory);
        Assert.NotNull(schema.ValueUpdater);
        Assert.Equal(typeof(CylinderWidget), schema.WidgetType);
    }

    [Fact]
    public void Cylinder_JsonRoundTrip_PreservesBindings()
    {
        CreateHostRegistry();

        // $type 恒为「类名去 Widget 后缀」，与自定义 discriminator 双登记
        Assert.Equal("Cylinder", WidgetJsonConverter.ComputeDiscriminator(typeof(CylinderWidget)));
        Assert.Equal(typeof(CylinderWidget), WidgetJsonConverter.KnownTypes["Cylinder"]);
        Assert.Equal(typeof(CylinderWidget), WidgetJsonConverter.KnownTypes[Disc]);

        var widget = new CylinderWidget
        {
            GoHomeTag = "cyl.homeOut",
            GoWorkTag = "cyl.workOut",
            HomeSensorTag = "cyl.homeSns",
            WorkSensorTag = "cyl.workSns",
            DesignHomeOn = false,
            DesignWorkOn = true,
            X = 30,
            Y = 50
        };

        var json = JsonSerializer.Serialize((Widget)widget, Options());
        Assert.Contains("\"$type\":\"Cylinder\"", json);

        var restored = Assert.IsType<CylinderWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));
        Assert.Equal("cyl.homeOut", restored.GoHomeTag);
        Assert.Equal("cyl.workOut", restored.GoWorkTag);
        Assert.Equal("cyl.homeSns", restored.HomeSensorTag);
        Assert.Equal("cyl.workSns", restored.WorkSensorTag);
        Assert.False(restored.DesignHomeOn);
        Assert.True(restored.DesignWorkOn);
        Assert.Equal(50, restored.Y);
    }

    // ══════════════ 渲染 ══════════════

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cylinder_RendersAllTaggedParts(bool designMode)
    {
        var registry = CreateHostRegistry();
        var widget = MakeBoundCylinder();

        RunInSta(() =>
        {
            var fe = new ScreenRenderer(registry, s => s).Render(widget, designMode);

            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(fe, CylinderRenderer.GoHomeButtonTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(fe, CylinderRenderer.GoWorkButtonTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, CylinderRenderer.SliderTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, CylinderRenderer.TravelTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, CylinderRenderer.HomeLampTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, CylinderRenderer.WorkLampTag));
            Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(fe, CylinderRenderer.MoveTextTag));
        });
    }

    /// <summary>未绑定输出变量的按钮必须禁用灰显，避免操作员点了没反应还以为写进去了。</summary>
    [Fact]
    public void Cylinder_UnboundOutput_RendersDisabledButton()
    {
        var registry = CreateHostRegistry();

        RunInSta(() =>
        {
            var fe = new ScreenRenderer(registry, s => s)
                .Render(new CylinderWidget { GoWorkTag = "cyl.workOut" }, false);

            var homeBtn = ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(fe, CylinderRenderer.GoHomeButtonTag);
            var workBtn = ScreenRenderer.FindTaggedChild<System.Windows.Controls.Button>(fe, CylinderRenderer.GoWorkButtonTag);
            Assert.False(homeBtn!.IsEnabled);
            Assert.True(workBtn!.IsEnabled);
        });
    }

    // ══════════════ 写值扩展点（IWriteActionSource） ══════════════

    /// <summary>
    /// 双电控阀成对写值：去原位按钮 = 置位去原位输出 + 复位去工位输出；去工位相反。
    /// 两条动作共用同一 ElementTag，Runtime 通用接线会把两条都挂到该按钮上依次下发。
    /// </summary>
    [Fact]
    public void WriteActions_PairSetAndResetPerButton()
    {
        var actions = MakeBoundCylinder().GetWriteActions().ToList();

        Assert.Equal(4, actions.Count);
        // 去原位按钮：置位去原位 + 复位去工位
        Assert.Equal(CylinderRenderer.GoHomeButtonTag, actions[0].ElementTag);
        Assert.Equal("cyl.homeOut", actions[0].BindingKey);
        Assert.Equal(WidgetWriteMode.SetTrue, actions[0].Mode);
        Assert.Equal(CylinderRenderer.GoHomeButtonTag, actions[1].ElementTag);
        Assert.Equal("cyl.workOut", actions[1].BindingKey);
        Assert.Equal(WidgetWriteMode.SetFalse, actions[1].Mode);
        // 去工位按钮：相反
        Assert.Equal(CylinderRenderer.GoWorkButtonTag, actions[2].ElementTag);
        Assert.Equal("cyl.workOut", actions[2].BindingKey);
        Assert.Equal(WidgetWriteMode.SetTrue, actions[2].Mode);
        Assert.Equal(CylinderRenderer.GoWorkButtonTag, actions[3].ElementTag);
        Assert.Equal("cyl.homeOut", actions[3].BindingKey);
        Assert.Equal(WidgetWriteMode.SetFalse, actions[3].Mode);
    }

    /// <summary>单线圈用法：只绑定去工位输出时，去原位按钮退化为复位去工位、去工位按钮置位去工位。</summary>
    [Fact]
    public void WriteActions_SingleCoilBinding_DegradesGracefully()
    {
        Assert.Empty(new CylinderWidget().GetWriteActions());

        var actions = new CylinderWidget { GoWorkTag = "cyl.workOut" }
            .GetWriteActions().ToList();

        Assert.Equal(2, actions.Count);
        Assert.Equal(CylinderRenderer.GoHomeButtonTag, actions[0].ElementTag);
        Assert.Equal("cyl.workOut", actions[0].BindingKey);
        Assert.Equal(WidgetWriteMode.SetFalse, actions[0].Mode);
        Assert.Equal(CylinderRenderer.GoWorkButtonTag, actions[1].ElementTag);
        Assert.Equal("cyl.workOut", actions[1].BindingKey);
        Assert.Equal(WidgetWriteMode.SetTrue, actions[1].Mode);
    }

    // ══════════════ 多绑定轮询扩展点（IExtraTagNamesSource） ══════════════

    /// <summary>
    /// 画面级变量收集必须扫到气缸的四个绑定（输出 + 到位信号），
    /// 否则运行态轮询不到值：显示冻结、Toggle 读不到当前值。
    /// </summary>
    [Fact]
    public void ScreenScanner_CollectsAllCylinderBindings()
    {
        var screen = new Screen
        {
            Widgets = { MakeBoundCylinder() }
        };

        var names = Screen.GetAllReferencedTagNames(new[] { screen });

        Assert.Subset(new HashSet<string> { "cyl.homeOut", "cyl.workOut", "cyl.homeSns", "cyl.workSns" }, names);
    }

    // ══════════════ 运行时刷新（ValueUpdater 状态机） ══════════════

    [Fact]
    public void ValueUpdater_HomeSensorOn_RetractsPiston()
    {
        var registry = CreateHostRegistry();
        var widget = MakeBoundCylinder();

        RunInSta(() =>
        {
            var fe = Layout(new ScreenRenderer(registry, s => s).Render(widget, false), widget);
            var updater = registry.GetSchema(widget)!.ValueUpdater!;
            var slider = (TranslateTransform)ScreenRenderer
                .FindTaggedChild<FrameworkElement>(fe, CylinderRenderer.SliderTag)!.RenderTransform!;

            updater(fe, widget, null, Snapshot(("cyl.homeSns", true)));
            Assert.Equal(0, slider.X);

            var homeLamp = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, CylinderRenderer.HomeLampTag)!;
            Assert.Equal(widget.OnColor, ToColorArgb(Assert.IsType<RadialGradientBrush>(homeLamp.Fill).GradientStops[1].Color));
        });
    }

    [Fact]
    public void ValueUpdater_WorkSensorOn_ExtendsPiston()
    {
        var registry = CreateHostRegistry();
        var widget = MakeBoundCylinder();

        RunInSta(() =>
        {
            var fe = Layout(new ScreenRenderer(registry, s => s).Render(widget, false), widget);
            var updater = registry.GetSchema(widget)!.ValueUpdater!;

            updater(fe, widget, null, Snapshot(("cyl.workSns", true)));

            var slider = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, CylinderRenderer.SliderTag)!;
            var translate = (TranslateTransform)slider.RenderTransform!;
            var travelWidth = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, CylinderRenderer.TravelTag)!.ActualWidth;
            // 行程 = 行程区宽 - 活塞宽，用生产常量表达（写死 24 会在几何口径调整时假红）
            Assert.Equal(travelWidth - CylinderRenderer.PistonWidth, translate.X, 1);
        });
    }

    [Fact]
    public void ValueUpdater_MovingAndFaultStates()
    {
        var registry = CreateHostRegistry();
        var widget = MakeBoundCylinder();

        RunInSta(() =>
        {
            var fe = Layout(new ScreenRenderer(registry, s => s).Render(widget, false), widget);
            var updater = registry.GetSchema(widget)!.ValueUpdater!;
            var moveText = ScreenRenderer.FindTaggedChild<TextBlock>(fe, CylinderRenderer.MoveTextTag)!;

            // 都不到位 = 动作中
            updater(fe, widget, null, Snapshot());
            Assert.Equal("动作中…", moveText.Text);

            // 双亮 = 信号异常，两灯红显
            updater(fe, widget, null, Snapshot(("cyl.homeSns", true), ("cyl.workSns", true)));
            Assert.Contains("同时为 ON", moveText.Text);
            var homeLamp = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, CylinderRenderer.HomeLampTag)!;
            Assert.Equal(CylinderPluginFaultColor, ToColorArgb(Assert.IsType<RadialGradientBrush>(homeLamp.Fill).GradientStops[1].Color));

            // 值缺失/变量未绑定：静默跳过不抛（200ms 轮询线程不能被打崩）
            updater(fe, widget, null, new Dictionary<string, TagValue>());
        });
    }

    // ─── 辅助 ───

    private static readonly ColorArgb CylinderPluginFaultColor = new(255, 214, 69, 57);

    private static ColorArgb ToColorArgb(Color c) => new(c.A, c.R, c.G, c.B);

    /// <summary>渲染后强制走一遍布局（Measure/Arrange），行程计算依赖 ActualWidth。</summary>
    private static FrameworkElement Layout(FrameworkElement fe, CylinderWidget w)
    {
        fe.Measure(new Size(w.Width, w.Height));
        fe.Arrange(new Rect(0, 0, w.Width, w.Height));
        return fe;
    }

    private static IReadOnlyDictionary<string, TagValue> Snapshot(params (string Tag, bool On)[] states)
        => states.ToDictionary(
            s => s.Tag,
            s => new TagValue(s.Tag, DataType.Bool, s.On, Quality.Good, DateTime.UtcNow));
}
