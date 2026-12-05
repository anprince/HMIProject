using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Plugins.Sample;
using Hmi.Plugins.Sample.Widgets;
using Prism;
using Prism.Ioc;

namespace Hmi.Tests;

/// <summary>
/// 插件控件端到端集成测试（TODO 第 11 章 C/D）。
/// <para>
/// 以 <c>Hmi.Plugins.Sample</c> 的「产出计数卡片」为载体，验证第三方控件经
/// <see cref="SampleWidgetModule"/> 注册后，五个注册点全通：
/// ①注册表可见（等价于工具箱可见）②序列化往返不丢控件 ③设计态渲染 ④运行时 ValueUpdater 刷新 ⑤与内置控件共存。
/// </para>
/// WPF 元素必须在 STA 线程创建，故涉及渲染的用例统一经由 RunInSta 执行。
/// </summary>
public class SamplePluginEndToEndTests
{
    private const string Disc = SampleWidgetModule.OutputCounterDiscriminator; // "OutputCounter"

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

    /// <summary>内置注册表 + 插件控件，模拟宿主 DI 的真实装配结果</summary>
    private static WidgetRegistry CreateHostRegistry()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var registry = WidgetRegistry.CreateDefault();
        SampleWidgetModule.RegisterWidgets(registry);
        return registry;
    }

    // ══════════════ ① 模块注册 → 注册表可见 ══════════════

    /// <summary>IModule.OnInitialized 只依赖 WidgetRegistry（这正是 Runtime 也能挂载它的前提）。</summary>
    [Fact]
    public void Module_OnInitialized_RegistersWidgetViaContainer()
    {
        var registry = WidgetRegistry.CreateDefault();
        var module = new SampleWidgetModule();

        module.OnInitialized(new StubContainerProvider(registry));

        var schema = registry.GetSchema(Disc);
        Assert.NotNull(schema);
        Assert.Equal("产出计数", schema!.DisplayName);
        Assert.Equal("插件示例", schema.Category);
        Assert.NotNull(schema.RenderFactory);
        Assert.NotNull(schema.ValueUpdater);
        Assert.Equal(typeof(OutputCounterWidget), schema.WidgetType);
    }

    /// <summary>注册后三种查表入口与工具箱数据源（GetAllSchemas/GetCategories）都能看到它。</summary>
    [Fact]
    public void RegisteredPluginWidget_VisibleFromEveryLookupPath()
    {
        var registry = CreateHostRegistry();
        var instance = new OutputCounterWidget();

        Assert.Same(registry.GetSchema(Disc), registry.GetSchema(typeof(OutputCounterWidget)));
        Assert.Same(registry.GetSchema(Disc), registry.GetSchema(instance));
        Assert.Same(registry.GetSchema(Disc), registry.GetSchemaByFullName(typeof(OutputCounterWidget).FullName!));
        Assert.Equal(Disc, registry.GetDiscriminator(typeof(OutputCounterWidget)));

        // 工具箱直接读 GetAllSchemas() 分组 → 新分类必须出现
        Assert.Contains("插件示例", registry.GetCategories());
        Assert.Contains(registry.GetAllSchemas(), s => s.Discriminator == Disc);
    }

    /// <summary>
    /// 工具箱在 Shell 构造时就快照了列表，插件在其之后注册 → 必须靠 SchemasChanged 事件才能刷新出来。
    /// 本例锁定这个时序契约（去掉事件会导致插件控件在工具箱里永远不可见）。
    /// </summary>
    [Fact]
    public void RegisteringWidget_RaisesSchemasChangedEvent()
    {
        var registry = WidgetRegistry.CreateDefault();
        var fired = 0;
        registry.SchemasChanged += (_, _) => Interlocked.Increment(ref fired);

        // 模拟插件在 IModule.OnInitialized（Shell 之后）注册
        SampleWidgetModule.RegisterWidgets(registry);

        // 只断言"注册确实通知了工具箱"：写死次数会把"新增示例控件"变成假失败
        Assert.True(fired > 0, "注册插件控件必须触发 SchemasChanged，否则工具箱永远看不到新控件");

        // 事件触发后读到的必须是完整 Schema（事件在写入完成之后触发）
        Assert.NotNull(registry.GetSchema(Disc)?.RenderFactory);
        Assert.NotNull(registry.GetSchema(SampleWidgetModule.CylinderDiscriminator)?.RenderFactory);
    }

    // ══════════════ ② 序列化往返 ══════════════

    /// <summary>插件控件保存后必须能被读回，否则工程一存一取就丢控件。</summary>
    [Fact]
    public void PluginWidget_SaveAndLoad_RoundTrips()
    {
        var registry = CreateHostRegistry();
        var widget = new OutputCounterWidget
        {
            Title = "今日产出",
            Value = 12,
            Target = 100,
            Unit = "件",
            Decimals = 1,
            X = 40,
            Y = 60
        };

        // $type 恒为「类名去 Widget 后缀」，且该名字与自定义 discriminator 都已登记
        const string writeDisc = "OutputCounter";
        Assert.Equal(writeDisc, WidgetJsonConverter.ComputeDiscriminator(typeof(OutputCounterWidget)));
        Assert.Equal(typeof(OutputCounterWidget), WidgetJsonConverter.KnownTypes[writeDisc]);
        Assert.Equal(typeof(OutputCounterWidget), WidgetJsonConverter.KnownTypes[Disc]);

        var json = JsonSerializer.Serialize((Widget)widget, Options());
        Assert.Contains($"\"$type\":\"{writeDisc}\"", json);

        var restored = Assert.IsType<OutputCounterWidget>(JsonSerializer.Deserialize<Widget>(json, Options()));
        Assert.Equal("今日产出", restored.Title);
        Assert.Equal(12, restored.Value);
        Assert.Equal(100, restored.Target);
        Assert.Equal("件", restored.Unit);
        Assert.Equal(60, restored.Y);
        // 反序列化后类型的查表路径依然通（Runtime 渲染/刷新依赖它）
        Assert.NotNull(registry.GetSchema(restored));
    }

    // ══════════════ ③ 渲染 ══════════════

    /// <summary>设计态与运行态都走同一渲染工厂，且能定位到带 Tag 的关键子元素。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PluginWidget_RendersTaggedChildren(bool designMode)
    {
        var registry = CreateHostRegistry();

        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(registry, s => s);
            var fe = renderer.Render(new OutputCounterWidget { Title = "今日产出", Value = 42, Target = 100 }, designMode);

            var title = ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.TitleTag);
            var value = ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.ValueTag);
            Assert.NotNull(title);
            Assert.NotNull(value);
            Assert.Equal("今日产出", title!.Text);
            Assert.Equal("42 件", value!.Text);
        });
    }

    /// <summary>插件控件与内置控件共存，且内置控件渲染不受影响（回归）。</summary>
    [Fact]
    public void PluginWidget_CoexistsWithBuiltins_WithoutRegression()
    {
        var registry = CreateHostRegistry();

        RunInSta(() =>
        {
            var renderer = new ScreenRenderer(registry, s => s);

            var gauge = renderer.Render(
                new GaugeWidget { Width = 260, Height = 180, Min = 0, Max = 100, Value = 50 }, false);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Polygon>(gauge, "GaugeNeedle"));

            var counter = renderer.Render(new OutputCounterWidget(), false);
            Assert.NotNull(ScreenRenderer.FindTaggedChild<TextBlock>(counter, OutputCounterRenderer.ValueTag));
        });
    }

    // ══════════════ ④ 运行时数值刷新（ValueUpdater） ══════════════

    /// <summary>
    /// 运行时刷新全链路：Runtime 的 UpdateWidgetValue 在内置 case 未命中时会回退调用
    /// Schema.ValueUpdater（签名与参数由 Runtime 传入），这里直接喂值断言渲染元素随之更新。
    /// </summary>
    [Fact]
    public void ValueUpdater_AppliesTagValueToRenderedElement()
    {
        var registry = CreateHostRegistry();
        var widget = new OutputCounterWidget { Title = "今日产出", Target = 100, Unit = "件" };
        widget.TagName = "grp.count";   // 变量模式 → bindingKey 即 TagName
        Assert.Equal("grp.count", widget.GetBindingKey());

        RunInSta(() =>
        {
            var fe = new ScreenRenderer(registry, s => s).Render(widget, false);
            var updater = registry.GetSchema(widget)!.ValueUpdater!;
            var valueText = ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.ValueTag)!;
            var progressText = ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.ProgressTag)!;

            Assert.Equal("0 件", valueText.Text);

            // 未达标：数值用普通色，达成率正常显示
            updater(fe, widget, widget.GetBindingKey(), Snapshot(65));
            Assert.Equal("65 件", valueText.Text);
            Assert.Equal("达成率 65%", progressText.Text);

            // 达标：数值文本更新（配色切换由插件内部处理，此处只验证不抛且文本正确）
            updater(fe, widget, widget.GetBindingKey(), Snapshot(120));
            Assert.Equal("120 件", valueText.Text);
            Assert.Equal("达成率 120%", progressText.Text);
        });
    }

    /// <summary>bindingKey 为空或值未命中时必须静默跳过，不能把 200ms 轮询线程打崩。</summary>
    [Fact]
    public void ValueUpdater_IgnoresMissingOrEmptyBindingKey()
    {
        var registry = CreateHostRegistry();
        var widget = new OutputCounterWidget();
        widget.TagName = "grp.count";

        RunInSta(() =>
        {
            var fe = new ScreenRenderer(registry, s => s).Render(widget, false);
            var updater = registry.GetSchema(widget)!.ValueUpdater!;
            var before = ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.ValueTag)!.Text;

            updater(fe, widget, null, Snapshot(9));                       // 未绑定
            updater(fe, widget, widget.GetBindingKey(), new Dictionary<string, TagValue>()); // 快照里没有该 key
            updater(fe, widget, "other.key", Snapshot(9));                // key 不匹配

            Assert.Equal(before, ScreenRenderer.FindTaggedChild<TextBlock>(fe, OutputCounterRenderer.ValueTag)!.Text);
        });
    }

    /// <summary>属性面板由反射生成：示例控件的关键属性必须出现在 Schema.Properties 里，否则用户改不动。</summary>
    [Fact]
    public void PluginWidget_Schema_ExposesEditableProperties()
    {
        var registry = CreateHostRegistry();
        var schema = registry.GetSchema(Disc)!;

        foreach (var name in new[] { "Title", "Target", "Unit", "Decimals", "ShowProgress",
                                     "ValueColor", "ValueFontSize", "BackgroundColor", "BorderRadius" })
        {
            Assert.Contains(schema.Properties, p => p.Name == name);
        }

        // 继承 DataBoundWidget → 绑定变量必须走 TagPicker 编辑器
        var tagProp = schema.Properties.First(p => p.Name == nameof(IHasDataBinding.TagName));
        Assert.Equal("TagPicker", tagProp.Editor);
    }

    private static IReadOnlyDictionary<string, TagValue> Snapshot(double value)
        => new Dictionary<string, TagValue>
        {
            ["grp.count"] = new TagValue("grp.count", DataType.Int16, value, Quality.Good, DateTime.UtcNow)
        };

    /// <summary>
    /// 最小 IContainerProvider 桩：只提供 WidgetRegistry。
    /// 用它跑通 IModule.OnInitialized，等价于证明该模块**不依赖**面板体系（Runtime 才能安全挂载）。
    /// </summary>
    private sealed class StubContainerProvider : IContainerProvider
    {
        private readonly WidgetRegistry _registry;
        public StubContainerProvider(WidgetRegistry registry) => _registry = registry;

        public object Resolve(Type type)
            => type == typeof(WidgetRegistry) ? _registry : throw new InvalidOperationException($"未预期的解析请求: {type.Name}");

        public object Resolve(Type type, params (Type Type, object Instance)[] parameters) => Resolve(type);

        public object Resolve(Type type, string name) => Resolve(type);

        public object Resolve(Type type, string name, params (Type Type, object Instance)[] parameters) => Resolve(type);

        public bool IsRegistered(Type type) => type == typeof(WidgetRegistry);

        public bool IsRegistered(Type type, string name) => IsRegistered(type);

        // 作用域相关的成员本模块用不到，显式抛错以免误用
        public IScopedProvider CreateScope() => throw new NotSupportedException("测试桩不支持作用域");

        public IScopedProvider CurrentScope => throw new NotSupportedException("测试桩不支持作用域");
    }
}
