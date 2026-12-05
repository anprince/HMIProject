using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using Hmi.Core;
// 渲染工厂委托别名：(渲染器实例, 控件数据, 是否设计态) → WPF 元素
using WidgetRenderFactory = System.Func<global::Hmi.Controls.ScreenRenderer, global::Hmi.Core.Widget, bool, System.Windows.FrameworkElement>;
// 运行时刷新委托别名：(渲染出的元素, 控件数据, 绑定Key, 本轮值快照)
using WidgetValueUpdater = System.Action<System.Windows.FrameworkElement, global::Hmi.Core.Widget, string?, System.Collections.Generic.IReadOnlyDictionary<string, global::Hmi.Core.TagValue>>;

namespace Hmi.Controls;

/// <summary>
/// 控件注册表——维护「discriminator（类型鉴别名）↔ CLR Type ↔ WidgetSchema」三组映射。
/// <para>
/// 主键是 <b>string 类型的 discriminator</b>（多态 JSON 的 <c>$type</c> 值，如 "AnalogClock"、
/// 插件的 "MyGauge"），而非封闭的 <see cref="WidgetType"/> 枚举——这样第三方控件无需修改本程序集
/// 即可注册进来，并被渲染器、工具箱、属性面板同时看到。
/// </para>
/// </summary>
public sealed class WidgetRegistry
{
    private readonly ConcurrentDictionary<string, Type> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, WidgetSchema> _schemas = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Type, string> _discriminators = new();
    private readonly ConcurrentDictionary<string, WidgetSchema> _schemasByFullName = new(StringComparer.Ordinal);

    private static readonly Lazy<WidgetRegistry> _default =
        new(CreateDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// 进程级共享的默认注册表（懒加载，只构建一次）。
    /// 仅供测试与 <see cref="ScreenRenderer"/> 的无参构造兜底使用；
    /// 宿主（Studio/Runtime）必须通过 DI 注入自己的实例，否则插件注册的控件不会被渲染器看到。
    /// </summary>
    public static WidgetRegistry Default => _default.Value;

    /// <summary>
    /// 注册发生变更后触发（每次 <see cref="RegisterSchema"/> / <see cref="RegisterWidget{TWidget}"/> 成功后各触发一次）。
    /// <para>
    /// 存在意义：Prism 初始化顺序是 <c>RegisterTypes → CreateShell → InitializeModules</c>，
    /// 工具箱 ViewModel 在 Shell 构造时就把 <see cref="GetAllSchemas"/> 快照进内存了，
    /// 插件在 <c>IModule.OnInitialized</c>（Shell 之后）注册的控件若不靠此事件通知重建，
    /// 就永远不会出现在工具箱里。
    /// </para>
    /// </summary>
    public event EventHandler? SchemasChanged;

    // ─── 注册 ───

    /// <summary>注册「discriminator → CLR 类型」映射</summary>
    public void Register(string discriminator, Type cls)
    {
        if (string.IsNullOrWhiteSpace(discriminator))
            throw new ArgumentException("discriminator 不能为空", nameof(discriminator));
        _types[discriminator] = cls;
        _discriminators[cls] = discriminator;
    }

    /// <summary>
    /// 注册控件 Schema（含属性定义与渲染工厂），并同时维护 discriminator↔CLR 类型的双向映射。
    /// </summary>
    public void RegisterSchema(string discriminator, WidgetSchema schema)
    {
        if (string.IsNullOrWhiteSpace(discriminator))
            throw new ArgumentException("discriminator 不能为空", nameof(discriminator));

        // Schema 未自带 discriminator 时回填，保证任何查表路径拿到的值一致
        if (string.IsNullOrEmpty(schema.Discriminator))
            schema.Discriminator = discriminator;

        _schemas[discriminator] = schema;

        if (schema.WidgetType != null)
        {
            _types[discriminator] = schema.WidgetType;
            _discriminators[schema.WidgetType] = discriminator;
            var fullName = schema.WidgetType.FullName;
            if (!string.IsNullOrEmpty(fullName))
                _schemasByFullName[fullName] = schema;
        }

        // 通知工具箱等快照型订阅者重建列表（事件在写入完成之后触发，订阅者读到的一定是完整 Schema）
        SchemasChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 一步完成控件注册：多态 JSON 类型注册 + Schema 注册（含反射生成的属性清单）+ 渲染工厂绑定。
    /// 第三方插件（Prism IModule）只需在 OnInitialized 中调用本方法一次。
    /// </summary>
    /// <typeparam name="TWidget">控件数据类（纯数据，不得持有 WPF 绘制）</typeparam>
    /// <param name="discriminator">
    /// 注册表主键（如 "MyGauge"）。注意：工程文件里写入的 <c>$type</c> 恒为
    /// <see cref="WidgetJsonConverter.ComputeDiscriminator"/> 的结果（类名去 "Widget" 后缀），
    /// 本方法会同时登记两者，因此自定义名字也能被反序列化识别。
    /// </param>
    /// <param name="displayName">工具箱显示名</param>
    /// <param name="category">工具箱分类</param>
    /// <param name="icon">FontAwesome 图标键名</param>
    /// <param name="renderFactory">渲染工厂</param>
    /// <param name="valueUpdater">运行时数值刷新委托（可选）：内置控件走 Runtime 的类型 switch，插件控件必须提供它才能在运行时刷新数值</param>
    /// <param name="excludeBaseProps">要从属性面板排除的属性名</param>
    /// <param name="extraProps">手动追加的属性定义</param>
    public void RegisterWidget<TWidget>(string discriminator, string displayName, string category,
        string icon, WidgetRenderFactory renderFactory,
        WidgetValueUpdater? valueUpdater = null,
        string[]? excludeBaseProps = null, params PropertyDef[] extraProps)
        where TWidget : Widget, new()
    {
        // 1) 多态序列化：保证保存/加载工程时该控件能被识别。
        //    注意：写入侧（WidgetJsonConverter.Write）固定用「类名去 Widget 后缀」作为 $type，
        //    因此除了调用方传入的 discriminator，还必须登记这个写入名，否则工程保存后再加载会丢控件。
        var writeDiscriminator = WidgetJsonConverter.ComputeDiscriminator(typeof(TWidget));
        WidgetJsonConverter.Register(writeDiscriminator, typeof(TWidget));
        if (!string.Equals(writeDiscriminator, discriminator, StringComparison.OrdinalIgnoreCase))
            WidgetJsonConverter.Register(discriminator, typeof(TWidget));

        // 2) 类型映射
        Register(discriminator, typeof(TWidget));

        // 3) Schema（属性清单 + 默认实例工厂 + 渲染工厂 + 运行时刷新委托）
        RegisterSchema(discriminator, BuildSchema<TWidget>(displayName, category, icon,
            excludeBaseProps, extraProps, renderFactory, valueUpdater));
    }

    // ─── 查询 ───

    /// <summary>按 discriminator 获取 CLR 类型</summary>
    public Type? Get(string discriminator)
        => _types.TryGetValue(discriminator, out var t) ? t : null;

    /// <summary>按 CLR 类型反查 discriminator（O(1)，替代旧的枚举线性遍历）</summary>
    public string? GetDiscriminator(Type cls)
        => _discriminators.TryGetValue(cls, out var d) ? d : null;

    /// <summary>按控件实例反查 discriminator</summary>
    public string? GetDiscriminator(Widget widget)
        => widget == null ? null : GetDiscriminator(widget.GetType());

    /// <summary>按 discriminator 获取 Schema</summary>
    public WidgetSchema? GetSchema(string discriminator)
        => _schemas.TryGetValue(discriminator, out var s) ? s : null;

    /// <summary>按 CLR 类型获取 Schema</summary>
    public WidgetSchema? GetSchema(Type cls)
    {
        var d = GetDiscriminator(cls);
        return d != null ? GetSchema(d) : null;
    }

    /// <summary>按控件实例获取 Schema（渲染分派走此路径）</summary>
    public WidgetSchema? GetSchema(Widget widget)
        => widget == null ? null : GetSchema(widget.GetType());

    /// <summary>按 CLR 类型全名获取 Schema（拖拽创建用，跨程序集亦命中）</summary>
    public WidgetSchema? GetSchemaByFullName(string typeFullName)
        => _schemasByFullName.TryGetValue(typeFullName, out var s) ? s : null;

    /// <summary>获取所有已注册的 Schema（用于工具箱列表）</summary>
    public IEnumerable<WidgetSchema> GetAllSchemas() => _schemas.Values;

    /// <summary>获取所有分类（用于工具箱分组）</summary>
    public IEnumerable<string> GetCategories()
        => _schemas.Values.Select(s => s.Category).Distinct().OrderBy(c => c);

    /// <summary>创建默认注册表——注册全部内置控件及其 Schema 与渲染工厂</summary>
    public static WidgetRegistry CreateDefault()
    {
        var r = new WidgetRegistry();

        // ─── 基础图元 (5+1) ───
        RegisterWidget<LineWidget>(r, nameof(WidgetType.Line), "直线", "基础图元", "Minus",
            static (rd, w, _) => rd.RenderLine((LineWidget)w),
            new[] { "Height" },
            p("Height", "高度", "布局", 1.0, "Numeric", new { Min = 0, Max = 4096 }));
        RegisterWidget<RectangleWidget>(r, nameof(WidgetType.Rectangle), "矩形", "基础图元", "Square",
            static (rd, w, _) => rd.RenderRect((RectangleWidget)w));
        RegisterWidget<EllipseWidget>(r, nameof(WidgetType.Ellipse), "椭圆", "基础图元", "Circle",
            static (rd, w, _) => rd.RenderEllipse((EllipseWidget)w),
            excludeBaseProps: new[] { "BorderRadius" });

        RegisterWidget<TextLabelWidget>(r, nameof(WidgetType.TextLabel), "文本标签", "指示类", "Font",
            static (rd, w, _) => rd.RenderLabel((TextLabelWidget)w));

        RegisterWidget<ImageWidget>(r, nameof(WidgetType.Image), "图片", "基础图元", "Image",
            static (rd, w, _) => rd.RenderImage((ImageWidget)w));

        // 后处理：IconGlyph 设为图标名→Unicode 映射的下拉选择器（带字形预览与样式可用性徽标）。
        // 状态图片继承 Image 且共用同一条图标渲染路径，故同样接线（否则它的 Icon 模式只能手打码点）。
        {
            var iconItems = IconGlyph.GetAllIcons()
                .Select(kv => new IconGlyphItem(kv.Key, kv.Value))
                .ToArray();

            foreach (var discriminator in new[] { nameof(WidgetType.Image), nameof(WidgetType.StateImage) })
            {
                var schema = r.GetSchema(discriminator);
                var iconDef = schema?.Properties.FirstOrDefault(p => p.Name == nameof(ImageWidget.IconGlyph));
                if (iconDef == null) continue;

                iconDef.Editor = "IconGlyphCombo";
                iconDef.EditorParams = iconItems;
            }
        }
        RegisterWidget<GroupContainerWidget>(r, nameof(WidgetType.GroupContainer), "组容器", "基础图元", "FolderOpen",
            static (rd, w, dm) => rd.RenderGroup((GroupContainerWidget)w, dm));
        RegisterWidget<TableWidget>(r, nameof(WidgetType.Table), "表格", "基础图元", "Table",
            static (rd, w, _) => rd.RenderTable((TableWidget)w));

        // 基础图元-补充 (M2-6)
        RegisterWidget<PolylineWidget>(r, nameof(WidgetType.Polyline), "折线", "基础图元", "ChartLine",
            static (rd, w, _) => rd.RenderPolyline((PolylineWidget)w));
        RegisterWidget<PolygonWidget>(r, nameof(WidgetType.Polygon), "多边形", "基础图元", "Shapes",
            static (rd, w, _) => rd.RenderPolygon((PolygonWidget)w));
        RegisterWidget<ArcWidget>(r, nameof(WidgetType.Arc), "圆弧", "基础图元", "CircleOutline",
            static (rd, w, _) => rd.RenderArcCurve((ArcWidget)w));

        // ─── 指示类 (5) ───
        RegisterWidget<LampWidget>(r, nameof(WidgetType.Lamp), "指示灯", "指示类", "Lightbulb",
            static (rd, w, _) => rd.RenderLamp((LampWidget)w));
        RegisterWidget<NumStateLampWidget>(r, nameof(WidgetType.NumStateLamp), "多态灯", "指示类", "TrafficLight",
            static (rd, w, _) => rd.RenderNumStateLamp((NumStateLampWidget)w));
        RegisterWidget<DynamicTextWidget>(r, nameof(WidgetType.DynamicText), "动态文本", "指示类", "Text",
            static (rd, w, dm) => rd.RenderDynText((DynamicTextWidget)w, dm));
        RegisterWidget<ScrollLabelWidget>(r, nameof(WidgetType.ScrollLabel), "滚动标签", "指示类", "Text",
            static (rd, w, _) => rd.RenderScrollLabel((ScrollLabelWidget)w));
        RegisterWidget<StateImageWidget>(r, nameof(WidgetType.StateImage), "状态图片", "指示类", "Image",
            static (rd, w, _) => rd.RenderStateImage((StateImageWidget)w));

        // ─── 输入类 (7) ───
        RegisterWidget<ButtonWidget>(r, nameof(WidgetType.Button), "按钮", "输入类", "CheckSquare",
            static (rd, w, dm) => rd.RenderBtn((ButtonWidget)w, dm));

        RegisterWidget<NumericWidget>(r, nameof(WidgetType.Numeric), "数值控件", "输入类", "Hashtag",
            static (rd, w, dm) => rd.RenderNumeric((NumericWidget)w, dm));

        RegisterWidget<TextInputWidget>(r, nameof(WidgetType.TextInput), "文本输入", "输入类", "Edit",
            static (rd, w, dm) => rd.RenderTxtIn((TextInputWidget)w, dm));

        RegisterWidget<ToggleSwitchWidget>(r, nameof(WidgetType.ToggleSwitch), "开关", "输入类", "ToggleOn",
            static (rd, w, dm) => rd.RenderToggle((ToggleSwitchWidget)w, dm));

        RegisterWidget<DropdownSelectWidget>(r, nameof(WidgetType.DropdownSelect), "下拉选择", "输入类", "List",
            static (rd, w, dm) =>
            {
                var x = (DropdownSelectWidget)w;
                return ScreenRenderer.SafeDesign(new System.Windows.Controls.ComboBox { ItemsSource = x.Options }, dm);
            });

        RegisterWidget<SliderWidget>(r, nameof(WidgetType.Slider), "滑动条", "输入类", "Sliders",
            static (rd, w, dm) =>
            {
                var x = (SliderWidget)w;
                return ScreenRenderer.SafeDesign(new System.Windows.Controls.Slider { Minimum = x.Min, Maximum = x.Max }, dm);
            });

        RegisterWidget<ScreenKeyboardWidget>(r, nameof(WidgetType.ScreenKeyboard), "软键盘", "输入类", "Keyboard",
            static (rd, w, dm) => rd.RenderScreenKeyboard((ScreenKeyboardWidget)w, dm));

        RegisterWidget<FunctionKeyWidget>(r, nameof(WidgetType.FunctionKey), "功能键", "输入类", "Keyboard",
            static (rd, w, dm) => rd.RenderFunctionKey((FunctionKeyWidget)w, dm));

        RegisterWidget<KeypadDisplayWidget>(r, nameof(WidgetType.KeypadDisplay), "键盘显示", "指示类", "Font",
            static (rd, w, dm) => rd.RenderKeypadDisplay((KeypadDisplayWidget)w, dm));

        // ─── 数据显示 (2) ───
        RegisterWidget<BarGraphWidget>(r, nameof(WidgetType.BarGraph), "柱状图", "数据显示", "ChartBar",
            static (rd, w, _) => rd.RenderBar((BarGraphWidget)w));
        RegisterWidget<ClockWidget>(r, nameof(WidgetType.Clock), "时钟", "数据显示", "Clock",
            static (rd, w, _) => rd.RenderClock((ClockWidget)w));
        RegisterWidget<AnalogClockWidget>(r, nameof(WidgetType.AnalogClock), "表盘时钟", "数据显示", "Clock",
            static (rd, w, _) => rd.RenderAnalogClock((AnalogClockWidget)w));

        // ─── 图表类 (2) ───
        RegisterWidget<RealtimeTrendWidget>(r, nameof(WidgetType.RealtimeTrend), "实时曲线", "图表", "ChartLine",
            static (rd, w, designMode) => rd.RenderRealtimeTrend((RealtimeTrendWidget)w, designMode));
        RegisterWidget<HistoricalTrendWidget>(r, nameof(WidgetType.HistoricalTrend), "历史曲线", "图表", "ChartArea",
            static (rd, w, designMode) => rd.RenderHistoricalTrend((HistoricalTrendWidget)w, designMode));

        // ─── 系统 (8) ───
        RegisterWidget<ScreenJumpWidget>(r, nameof(WidgetType.ScreenJump), "画面跳转", "系统", "ArrowRight",
            static (rd, w, dm) => rd.RenderJump((ScreenJumpWidget)w, dm));
        RegisterWidget<PopupWindowWidget>(r, nameof(WidgetType.PopupWindow), "弹出窗口", "系统", "WindowRestore",
            static (rd, w, dm) => rd.RenderPopupButton((PopupWindowWidget)w, dm));
        RegisterWidget<BitStateSetWidget>(r, nameof(WidgetType.BitStateSet), "位状态设置", "系统", "Sliders",
            static (rd, w, dm) => rd.RenderBitStateSet((BitStateSetWidget)w, dm));
        RegisterWidget<GaugeWidget>(r, nameof(WidgetType.Gauge), "仪表盘", "图表", "Gauge",
            static (rd, w, _) => rd.RenderGauge((GaugeWidget)w));
        RegisterWidget<LiquidLevelWidget>(r, nameof(WidgetType.LiquidLevel), "液位图", "图表", "Flask",
            static (rd, w, dm) =>
            {
                var x = (LiquidLevelWidget)w;
                return ScreenRenderer.SafeDesign(new System.Windows.Controls.ProgressBar
                {
                    Minimum = x.Min,
                    Maximum = x.Max,
                    Orientation = System.Windows.Controls.Orientation.Vertical
                }, dm);
            });
        RegisterWidget<PieChartWidget>(r, nameof(WidgetType.PieChart), "饼图", "图表", "ChartPie",
            static (rd, w, designMode) => rd.RenderPieChart((PieChartWidget)w, designMode));
        RegisterWidget<AlarmDisplayWidget>(r, nameof(WidgetType.AlarmDisplay), "报警列表", "系统", "ExclamationTriangle",
            static (rd, w, dm) => rd.RenderAlarmDisplay((AlarmDisplayWidget)w, dm));
        RegisterWidget<AlarmBarWidget>(r, nameof(WidgetType.AlarmBar), "报警条", "系统", "ExclamationCircle",
            static (rd, w, _) => rd.RenderAlarmBar((AlarmBarWidget)w));
        RegisterWidget<AlarmHistoryWidget>(r, nameof(WidgetType.AlarmHistory), "历史报警", "系统", "History",
            static (rd, w, dm) => rd.RenderAlarmHistory((AlarmHistoryWidget)w, dm));
        RegisterWidget<EventDisplayWidget>(r, nameof(WidgetType.EventDisplay), "事件列表", "系统", "List",
            static (rd, w, _) => rd.RenderEventDisplay((EventDisplayWidget)w));

        // ─── 多媒体 & 其他 (3) ───
        RegisterWidget<SoundPlayerWidget>(r, nameof(WidgetType.SoundPlayer), "音频播放", "多媒体", "VolumeUp",
            static (rd, w, dm) => rd.RenderSoundPlayer((SoundPlayerWidget)w, dm));
        RegisterWidget<VideoPlayerWidget>(r, nameof(WidgetType.VideoPlayer), "视频播放", "多媒体", "Video",
            static (rd, w, _) => new System.Windows.Controls.Border
            {
                Background = System.Windows.Media.Brushes.Black,
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = rd.T("@lang:video_player"),
                    Foreground = System.Windows.Media.Brushes.White
                }
            });
        RegisterWidget<UserLoginWidget>(r, nameof(WidgetType.UserLogin), "用户登录", "系统", "User",
            static (rd, w, dm) =>
            {
                var ulw = (UserLoginWidget)w;
                if (ulw.DisplayMode == UserLoginDisplayMode.CurrentUser)
                {
                    // 当前用户显示：运行时由 MainWindow 在登录状态变化时回填文本
                    // （按 Tag=UserDisplayText 查找，与报警条计数同一路径）。设计态给占位文案。
                    return ScreenRenderer.SafeDesign(new System.Windows.Controls.Border
                    {
                        Background = System.Windows.Media.Brushes.Transparent,
                        Child = new System.Windows.Controls.TextBlock
                        {
                            Tag = "UserDisplayText",
                            Text = rd.T("@lang:not_logged_in"),
                            Foreground = System.Windows.Media.Brushes.DimGray,
                            TextAlignment = System.Windows.TextAlignment.Center,
                            VerticalAlignment = System.Windows.VerticalAlignment.Center,
                            TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
                        }
                    }, dm);
                }
                return ScreenRenderer.SafeDesign(new System.Windows.Controls.Button
                {
                    Content = rd.T("@lang:login"),
                    Background = System.Windows.Media.Brushes.LightBlue
                }, dm);
            });
        RegisterWidget<RecipeCallWidget>(r, nameof(WidgetType.RecipeCall), "配方调用", "系统", "Book",
            static (rd, w, dm) => ScreenRenderer.SafeDesign(new System.Windows.Controls.Button
            {
                Content = rd.T("@lang:recipe"),
                Background = System.Windows.Media.Brushes.LightGreen
            }, dm));

        // ─── 样式美化类 (3) ───
        RegisterWidget<ProgressWidget>(r, nameof(WidgetType.Progress), "进度条", "样式美化", "Spinner",
            static (rd, w, dm) => rd.RenderProgress((ProgressWidget)w, dm));
        RegisterWidget<StepWidget>(r, nameof(WidgetType.Step), "步骤条", "样式美化", "ListOl",
            static (rd, w, _) => rd.RenderStep((StepWidget)w));
        RegisterWidget<PanelWidget>(r, nameof(WidgetType.Panel), "圆角面板", "样式美化", "SquareFull",
            static (rd, w, dm) => rd.RenderPanel((PanelWidget)w, dm));

        // ─── 数据显示扩展 (2) ───
        RegisterWidget<LedWidget>(r, nameof(WidgetType.Led), "LED数字", "数据显示", "Microchip",
            static (rd, w, _) => rd.RenderLed((LedWidget)w));
        RegisterWidget<WaveWidget>(r, nameof(WidgetType.Wave), "波形图", "数据显示", "Stopwatch",
            static (rd, w, _) => rd.RenderWave((WaveWidget)w));

        // ─── 工业设备类 (6) ───
        RegisterWidget<BlowerWidget>(r, nameof(WidgetType.Blower), "鼓风机", "工业设备", "Wind",
            static (rd, w, dm) => rd.RenderBlower((BlowerWidget)w, dm));
        RegisterWidget<ConveyorWidget>(r, nameof(WidgetType.Conveyor), "传送带", "工业设备", "RightLong",
            static (rd, w, dm) => rd.RenderConveyor((ConveyorWidget)w, dm));
        RegisterWidget<BottleWidget>(r, nameof(WidgetType.Bottle), "瓶子/液罐", "工业设备", "WineBottle",
            static (rd, w, _) => rd.RenderBottle((BottleWidget)w));
        RegisterWidget<ThermometerWidget>(r, nameof(WidgetType.Thermometer), "温度计", "工业设备", "ThermometerHalf",
            static (rd, w, _) => rd.RenderThermometer((ThermometerWidget)w));
        RegisterWidget<KnifeSwitchWidget>(r, nameof(WidgetType.KnifeSwitch), "切换开关", "工业设备", "ToggleOn",
            static (rd, w, dm) => rd.RenderKnifeSwitch((KnifeSwitchWidget)w, dm));

        return r;
    }

    // ─── helper ───

    /// <summary>
    /// 构建控件 Schema：扫描 <typeparamref name="TWidget"/> 及其父类（非 Widget/DataBoundWidget）的属性，
    /// 自动生成 PropertyDef，并绑定渲染工厂。
    /// </summary>
    private static WidgetSchema BuildSchema<TWidget>(string displayName, string category, string icon,
        string[]? excludeBaseProps, PropertyDef[] extraProps, WidgetRenderFactory renderFactory,
        WidgetValueUpdater? valueUpdater)
        where TWidget : Widget, new()
    {
        var typeInfo = typeof(TWidget);

        // 统一排除集合：用户显式传入的属性 + 自动判断（顶点型图元不可旋转）
        var excludeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (excludeBaseProps != null)
            excludeSet.UnionWith(excludeBaseProps);
        if (!WidgetRotation.SupportsRotation(typeInfo))
            excludeSet.Add(nameof(Widget.Rotation));

        // ── Widget 基类 + DataBoundWidget 基类的属性名集合（这些由 allBaseProps 手动管理） ──
        var widgetBasePropNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            nameof(Widget.Id), nameof(Widget.Name), nameof(Widget.X), nameof(Widget.Y),
            nameof(Widget.Width), nameof(Widget.Height), nameof(Widget.Rotation),
            nameof(Widget.Visible), nameof(Widget.Opacity), nameof(Widget.Locked),
            nameof(Widget.ZIndex), nameof(Widget.LayerId), nameof(Widget.TooltipKey),
            nameof(Widget.TooltipText), nameof(Widget.MinSecurityLevel),
            nameof(Widget.ScriptTriggers), nameof(Widget.Bindings),
            // DataBoundWidget base props
            nameof(DataBoundWidget.DataSource), nameof(DataBoundWidget.TagName),
            nameof(DataBoundWidget.DirectAddress), nameof(DataBoundWidget.DirectDataType),
            nameof(DataBoundWidget.DirectDeviceId),
        };

        // ── 基类公共属性（所有控件通用，仍需手动定义） ──
        var allBaseProps = new List<PropertyDef>
        {
            p("Name", "名称", "通用", ""),
            p("X", "X", "布局", 0.0, "Numeric"),
            p("Y", "Y", "布局", 0.0, "Numeric"),
            p("Width", "宽度", "布局", 100.0, "Numeric", new { Min = 1, Max = 4096 }),
            p("Height", "高度", "布局", 40.0, "Numeric", new { Min = 1, Max = 4096 }),
            p("Rotation", "旋转", "布局", 0.0, "Numeric", new { Min = 0, Max = 360 }),
            p("Visible", "可见", "通用", true, "CheckBox"),
            p("Opacity", "不透明度", "外观", 1.0, "Numeric", new { Min = 0, Max = 1, Step = 0.05 }),
            p("Locked", "锁定", "通用", false, "CheckBox"),
            p("ZIndex", "层级", "布局", 0, "Numeric", new { Min = 0, Max = 999 }),
        };

        // 应用排除列表
        var allProps = new List<PropertyDef>();
        if (excludeSet != null)
        {
            foreach (var bp in allBaseProps)
            {
                if (!excludeSet.Contains(bp.Name))
                    allProps.Add(bp);
            }
        }
        else
        {
            allProps.AddRange(allBaseProps);
        }

        // ── 控件及其父类的属性：扫描所有 Public Instance 属性，排除 Widget/DataBoundWidget 基类的 ──
        var defaults = new TWidget();

        foreach (var prop in typeInfo.GetProperties(
            BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0) continue;
            if (!prop.CanRead || !prop.CanWrite) continue;
            // 跳过 Widget 基类 + DataBoundWidget 基类的属性（已由 allBaseProps 手动管理）
            if (widgetBasePropNames.Contains(prop.Name)) continue;
            // 跳过排除列表中的属性
            if (excludeSet != null && excludeSet.Contains(prop.Name)) continue;

            var browsable = prop.GetCustomAttribute<BrowsableAttribute>();
            if (browsable?.Browsable == false) continue;

            var catAttr = prop.GetCustomAttribute<CategoryAttribute>();
            var descAttr = prop.GetCustomAttribute<DescriptionAttribute>();
            var displayAttr = prop.GetCustomAttribute<DisplayNameAttribute>();
            var editorAttr = prop.GetCustomAttribute<WidgetEditorAttribute>();

            var defaultValue = prop.GetValue(defaults);

            allProps.Add(new PropertyDef
            {
                Name = prop.Name,
                DisplayName = displayAttr?.DisplayName ?? prop.Name,
                Category = catAttr?.Category ?? category,
                Description = descAttr?.Description ?? "",
                PropertyType = prop.PropertyType,
                DefaultValue = defaultValue,
                Editor = editorAttr?.Editor ?? "TextBox",
                EditorParams = editorAttr?.ToEditorParams(),
            });
        }

        // ── 手动额外属性（接口属性显式注册等） ──
        if (extraProps.Length > 0)
            allProps.AddRange(extraProps);

        // ── 数据控件统一定向 TagPicker 编辑器：绑定变量 → 只读输入框 + 弹窗搜索选择。
        //    注意：派生类 override 的 TagName 与基类同名，在上面的 widgetBasePropNames 按名排除时
        //    一并被跳过，因此这里**必然走注入分支**（existing == null）——统一注入 Editor="TagPicker"
        //    的 PropertyDef，绑定变量的编辑器口径对所有数据控件保持一致。
        if (typeof(IHasDataBinding).IsAssignableFrom(typeInfo))
        {
            var existing = allProps.FirstOrDefault(p =>
                string.Equals(p.Name, nameof(IHasDataBinding.TagName), StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.Editor = "TagPicker";
            }
            else
            {
                allProps.Add(new PropertyDef
                {
                    Name = nameof(IHasDataBinding.TagName),
                    DisplayName = "绑定变量",
                    Category = "数据",
                    Description = "绑定的PLC变量名（从工程变量表选择）",
                    PropertyType = typeof(string),
                    DefaultValue = "",
                    Editor = "TagPicker",
                });
            }
        }

        return new WidgetSchema
        {
            DisplayName = displayName,
            Category = category,
            IconKey = icon,
            WidgetType = typeInfo,
            Properties = allProps,
            DefaultFactory = () => new TWidget(),
            RenderFactory = renderFactory,
            ValueUpdater = valueUpdater,
        };
    }

    /// <summary>注册内置控件（CreateDefault 专用，discriminator 取枚举成员名以兼容旧工程 $type）</summary>
    private static void RegisterWidget<TWidget>(WidgetRegistry r, string discriminator,
        string displayName, string category, string icon, WidgetRenderFactory renderFactory,
        string[]? excludeBaseProps = null, params PropertyDef[] extraProps)
        where TWidget : Widget, new()
        => r.RegisterWidget<TWidget>(discriminator, displayName, category, icon, renderFactory,
            valueUpdater: null, excludeBaseProps: excludeBaseProps, extraProps: extraProps);

    /// <summary>创建属性定义</summary>
    private static PropertyDef p(string name, string displayName, string category,
        object? defaultValue, string editor = "TextBox", object? editorParams = null, int sortOrder = 0)
        => new()
        {
            Name = name,
            DisplayName = displayName,
            Category = category,
            PropertyType = defaultValue?.GetType() ?? typeof(string),
            DefaultValue = defaultValue,
            Editor = editor,
            EditorParams = editorParams,
            SortOrder = sortOrder,
        };
}
