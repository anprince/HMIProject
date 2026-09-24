using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 控件渲染插件化（TODO 第 11 章 A+B）回归测试：
/// ① 渲染分派由硬编码 switch 改为注册表 RenderFactory 查表；
/// ② 注册表主键由封闭枚举 WidgetType 改为 string discriminator。
/// <para>
/// 覆盖目标：第三方控件注册后能被渲染 + 序列化 + 在工具箱可见；未注册控件抛明确异常；
/// 内置控件改造后渲染产物与 $type 契约完全不变。
/// </para>
/// WPF 元素必须在 STA 线程创建，故涉及渲染的用例统一经由 RunInSta 执行。
/// </summary>
public class WidgetRenderRegistryTests
{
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

    private static JsonSerializerOptions Options() => new()
    {
        Converters = { new WidgetJsonConverter() }
    };

    // ══════════════════════════════════════════════════════════════
    // ① 插件控件：一次注册 → 渲染 / 序列化 / 工具箱 三处同时可用
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 端到端验证注册表驱动渲染：模拟第三方插件控件（不在内置 51 种之列、也没有 WidgetType 枚举成员），
    /// 仅靠 RegisterWidget&lt;T&gt; 一次注册，就必须能「渲染 + 序列化往返 + 工具箱可见」。
    /// 这正是改造前（switch 硬编码）做不到的事。
    /// </summary>
    [Fact]
    public void PluginWidget_AfterRegister_RendersAndRoundTrips()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);

        var registry = new WidgetRegistry();
        const string disc = "TstPluginDemo";

        registry.RegisterWidget<PluginDemoWidget>(disc, "插件演示控件", "插件", "PuzzlePiece",
            static (r, w, dm) => new Border
            {
                Background = System.Windows.Media.Brushes.Orange,
                Child = new TextBlock
                {
                    Text = ((PluginDemoWidget)w).Caption,
                    Tag = dm ? "PluginText-Design" : "PluginText-Runtime"
                }
            });

        // 1) 注册表三向映射都成立
        Assert.Equal(typeof(PluginDemoWidget), registry.Get(disc));
        Assert.Equal(disc, registry.GetDiscriminator(typeof(PluginDemoWidget)));
        Assert.NotNull(registry.GetSchema(typeof(PluginDemoWidget)));

        // 2) 工具箱可见（工具箱直接读 GetAllSchemas）
        var schema = Assert.Single(registry.GetAllSchemas());
        Assert.Equal("插件演示控件", schema.DisplayName);
        Assert.Equal(disc, schema.Discriminator);
        Assert.NotNull(schema.RenderFactory);
        Assert.Contains("Caption", schema.Properties.Select(p => p.Name));

        // 3) 渲染：渲染器必须带着同一个注册表实例，否则插件控件画不出来（本次改造最关键的契约）
        var widget = new PluginDemoWidget { Caption = "Hello", Width = 120, Height = 40 };
        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(registry, s => s);
            var fe = renderer.Render(widget, designMode: false);

            var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "PluginText-Runtime");
            Assert.NotNull(text);
            Assert.Equal("Hello", text!.Text);
            Assert.Equal(120, fe.Width);
        });

        // 4) 序列化往返：RegisterWidget 必须同时登记「写入名」与「注册表主键」，
        //    否则工程保存后 $type 解析不到、控件静默丢失（写入名 = 类名去 "Widget" 后缀）。
        const string writeDisc = "PluginDemo";
        Assert.Equal(writeDisc, WidgetJsonConverter.ComputeDiscriminator(typeof(PluginDemoWidget)));
        Assert.Equal(typeof(PluginDemoWidget), WidgetJsonConverter.KnownTypes[writeDisc]);
        Assert.Equal(typeof(PluginDemoWidget), WidgetJsonConverter.KnownTypes[disc]);

        var json = JsonSerializer.Serialize((Widget)widget, Options());
        Assert.Contains($"\"$type\":\"{writeDisc}\"", json);
        var restored = Assert.IsType<PluginDemoWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));
        Assert.Equal("Hello", restored.Caption);
    }

    /// <summary>未注册到注册表的控件必须抛明确异常，而不是静默渲染成灰块（改造前的行为）。</summary>
    [Fact]
    public void UnregisteredWidget_Render_ThrowsInvalidOperation()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);

        RunInSta(() =>
        {
            // 空注册表：GaugeWidget 是内置控件，但本实例未注册 → 应抛异常
            var renderer = new ScreenRenderer(new WidgetRegistry(), s => s);

            var ex = Assert.Throws<InvalidOperationException>(
                () => renderer.Render(new GaugeWidget { Width = 100, Height = 60 }, false));

            Assert.Contains("GaugeWidget", ex.Message);
            Assert.Contains("WidgetRegistry", ex.Message);
        });
    }

    /// <summary>Schema 存在但缺 RenderFactory 时同样要抛明确异常（提示是哪个 discriminator）。</summary>
    [Fact]
    public void SchemaWithoutRenderFactory_Render_ThrowsInvalidOperation()
    {
        var registry = new WidgetRegistry();
        registry.RegisterSchema("TstNoFactory", new WidgetSchema
        {
            DisplayName = "无工厂控件",
            WidgetType = typeof(PluginDemoWidget)
        });

        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(registry, s => s);
            var ex = Assert.Throws<InvalidOperationException>(
                () => renderer.Render(new PluginDemoWidget(), false));
            Assert.Contains("TstNoFactory", ex.Message);
        });
    }

    // ══════════════════════════════════════════════════════════════
    // ② 去枚举化：内置控件契约不变
    // ══════════════════════════════════════════════════════════════

    /// <summary>每个内置 Schema 都必须带 discriminator 与 RenderFactory，否则该控件在画布/运行时会渲染失败。</summary>
    [Fact]
    public void BuiltinSchemas_AllHaveDiscriminatorAndRenderFactory()
    {
        var registry = WidgetRegistry.CreateDefault();
        var schemas = registry.GetAllSchemas().ToList();

        Assert.NotEmpty(schemas);
        foreach (var s in schemas)
        {
            Assert.False(string.IsNullOrEmpty(s.Discriminator), $"控件 {s.DisplayName} 缺少 discriminator");
            Assert.NotNull(s.RenderFactory);
            Assert.NotNull(s.WidgetType);
        }

        // discriminator 唯一（大小写不敏感，与 WidgetJsonConverter.KnownTypes 一致）
        var dup = schemas.GroupBy(s => s.Discriminator, StringComparer.OrdinalIgnoreCase)
                         .FirstOrDefault(g => g.Count() > 1);
        Assert.Null(dup);
    }

    /// <summary>三种查表入口（discriminator / CLR 类型 / 控件实例）必须指向同一个 Schema。</summary>
    [Theory]
    [InlineData("Gauge", typeof(GaugeWidget))]
    [InlineData("Thermometer", typeof(ThermometerWidget))]
    [InlineData("AnalogClock", typeof(AnalogClockWidget))]
    [InlineData("Button", typeof(ButtonWidget))]
    [InlineData("GroupContainer", typeof(GroupContainerWidget))]
    public void BuiltinSchema_LookupByDiscriminatorAndType_AreSame(string disc, Type clrType)
    {
        var registry = WidgetRegistry.CreateDefault();

        var byDisc = registry.GetSchema(disc);
        var byType = registry.GetSchema(clrType);
        var byFullName = registry.GetSchemaByFullName(clrType.FullName!);

        Assert.NotNull(byDisc);
        Assert.Same(byDisc, byType);
        Assert.Same(byDisc, byFullName);
        Assert.Equal(disc, registry.GetDiscriminator(clrType));
    }

    /// <summary>
    /// 旧工程兼容红线：内置控件的 $type 值必须与枚举成员名逐字一致，
    /// 否则历史 .hproj 工程加载后控件类型会全部丢失。
    /// </summary>
    [Theory]
    [InlineData(typeof(AnalogClockWidget), "AnalogClock")]
    [InlineData(typeof(ThermometerWidget), "Thermometer")]
    [InlineData(typeof(ScrollLabelWidget), "ScrollLabel")]
    [InlineData(typeof(GroupContainerWidget), "GroupContainer")]
    public void BuiltinWidget_SerializedTypeDiscriminator_Unchanged(Type clrType, string expectedType)
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);

        var widget = (Widget)Activator.CreateInstance(clrType)!;
        var json = JsonSerializer.Serialize(widget, Options());

        Assert.Contains($"\"$type\":\"{expectedType}\"", json);
        Assert.IsType(clrType, JsonSerializer.Deserialize<Widget>(json, Options()));
    }

    /// <summary>
    /// 渲染分派改造后内置控件产物不变（抽查代表性控件）：
    /// 仪表盘指针 / LED 面板 / 温度计液柱 / 组容器子控件 仍能渲染出带 Tag 的关键子元素。
    /// </summary>
    [Fact]
    public void BuiltinWidgets_RenderThroughRegistry_ProducesSameStructure()
    {
        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(WidgetRegistry.Default, s => s);

            var gauge = renderer.Render(
                new GaugeWidget { Width = 260, Height = 180, Min = 0, Max = 100, Value = 50 }, false);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Polygon>(gauge, "GaugeNeedle"));

            var led = renderer.Render(new LedWidget { Digits = 4, Decimals = 0, Value = 12 }, false);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<StackPanel>(led, "LedPanel"));

            var thermo = renderer.Render(
                new ThermometerWidget { ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100, Value = 30 }, false);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<Border>(thermo, "ThermometerColumn"));

            // 实时趋势：运行态给空曲线 + 图例（等推点），设计态给坐标轴 + 提示——两种模式都不能是空白
            var trend = new RealtimeTrendWidget { Width = 300, Height = 160 };
            trend.TagNames.AddRange(new[] { "Speed", "Temp" });

            var runtimeTrend = renderer.Render(trend, false);
            var runtimePlot = ScreenRenderer.FindTaggedChild<TrendPlot>(runtimeTrend, TrendChart.ChartTag);
            Assert.NotNull(runtimePlot);
            Assert.Contains("等待采样", runtimePlot!.StatusText);

            var designTrend = renderer.Render(trend, true);
            var designPlot = ScreenRenderer.FindTaggedChild<TrendPlot>(designTrend, TrendChart.ChartTag);
            Assert.NotNull(designPlot);
            Assert.Contains("设计预览", designPlot!.StatusText);   // 设计画布/预览图不再是一块空白

        });
    }

    /// <summary>
    /// 组容器内部会创建子渲染器；子渲染器必须复用同一个注册表，
    /// 否则插件控件放进组容器后会渲染失败（这是最容易漏掉的一处 registry 传递）。
    /// </summary>
    [Fact]
    public void GroupContainer_ChildRenderer_ReusesSameRegistry()
    {
        // 组容器本身是内置控件，必须建立在内置注册表之上再叠加插件控件（模拟宿主真实注入方式）
        var registry = WidgetRegistry.CreateDefault();
        registry.RegisterWidget<PluginDemoWidget>("TstGroupChild", "组内插件控件", "插件", "PuzzlePiece",
            static (r, w, dm) => new Border
            {
                Child = new TextBlock
                {
                    Text = ((PluginDemoWidget)w).Caption,
                    Tag = "GroupChildText"
                }
            });

        var group = new GroupContainerWidget { Width = 200, Height = 200 };
        group.Children.Add(new PluginDemoWidget { Caption = "组内", Width = 80, Height = 30 });

        RunInSta(() =>
        {
            var fe = new ScreenRenderer(registry, s => s).Render(group, false);
            var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "GroupChildText");
            Assert.NotNull(text);
            Assert.Equal("组内", text!.Text);
        });
    }

    /// <summary>Default 是进程级共享实例，避免每个无参 ScreenRenderer 都重建一次带反射扫描的注册表。</summary>
    [Fact]
    public void RegistryDefault_IsSharedSingleton()
    {
        Assert.Same(WidgetRegistry.Default, WidgetRegistry.Default);
        Assert.NotEmpty(WidgetRegistry.Default.GetAllSchemas());
    }
}

/// <summary>
/// 模拟第三方插件控件：纯数据（无任何 WPF 绘制），渲染工厂在注册时提供。
/// 用于验证「不修改 Hmi.Controls 也能新增控件类型」。
/// </summary>
public sealed class PluginDemoWidget : Widget
{
    [Category("外观")]
    [Description("控件上显示的文字")]
    public string Caption { get; set; } = "插件";
}
