using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 内置控件的类型枚举。
/// <para>
/// ⚠️ 该枚举已降级为「内置控件的常量别名」：<see cref="WidgetRegistry"/> 的公共查表键已改为
/// string 类型的 discriminator（见 <see cref="WidgetTypeRegistration"/> 注册的 <c>$type</c> 值）。
/// 本枚举仅供 <see cref="WidgetRegistry.CreateDefault"/> 内部用 <c>nameof(WidgetType.X)</c>
/// 生成 discriminator 使用，以保证旧工程序列化 <c>$type</c> 逐字不变；第三方插件控件不会有对应枚举成员。
/// </para>
/// </summary>
public enum WidgetType
{
    // 基础图元 (4)
    Line, Rectangle, Ellipse, Image,
    // 组容器
    GroupContainer,
    // 指示类 (4)
    Lamp, NumStateLamp, DynamicText, TextLabel,
    // 输入类 (4)
    Button, Numeric, TextInput, ToggleSwitch,
    // 自定义数字键盘
    FunctionKey, KeypadDisplay,
    // 数据显示 (3)
    BarGraph, Clock, AnalogClock,
    // 系统 (1)
    ScreenJump,
    // 弹出窗口（威纶通「弹出窗口」对象：把一张画面以浮动小窗口弹出来）
    PopupWindow,
    // 图表类 (M2)
    RealtimeTrend, HistoricalTrend,
    // 表格
    Table,
    // M2-6 补全
    Polyline, Polygon, Arc, ScrollLabel, StateImage,
    DropdownSelect, Slider, ScreenKeyboard, BitStateSet,
    Gauge, LiquidLevel, PieChart,
    AlarmDisplay, AlarmBar, AlarmHistory, EventDisplay,
    SoundPlayer, VideoPlayer, UserLogin, RecipeCall,
    // 样式美化类 (M4)
    Progress, Step, Panel,
    // 数据显示扩展 (M4)
    Led, Wave,
    // 工业设备类 (M4)
    Blower, Conveyor, Bottle, Thermometer, KnifeSwitch
}

/// <summary>触发静态构造，注册所有 Widget 子类到多态序列化转换器</summary>
public static class WidgetTypeRegistration
{
    static WidgetTypeRegistration()
    {
        // 基础图元
        WidgetJsonConverter.Register(nameof(WidgetType.Line), typeof(LineWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Rectangle), typeof(RectangleWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Ellipse), typeof(EllipseWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Image), typeof(ImageWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.GroupContainer), typeof(GroupContainerWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Table), typeof(TableWidget));
        // 指示类
        WidgetJsonConverter.Register(nameof(WidgetType.TextLabel), typeof(TextLabelWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Lamp), typeof(LampWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.NumStateLamp), typeof(NumStateLampWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.DynamicText), typeof(DynamicTextWidget));
        // 输入类
        WidgetJsonConverter.Register(nameof(WidgetType.Button), typeof(ButtonWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Numeric), typeof(NumericWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.TextInput), typeof(TextInputWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.ToggleSwitch), typeof(ToggleSwitchWidget));
        // 自定义数字键盘
        WidgetJsonConverter.Register(nameof(WidgetType.FunctionKey), typeof(FunctionKeyWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.KeypadDisplay), typeof(KeypadDisplayWidget));
        // 数据显示
        WidgetJsonConverter.Register(nameof(WidgetType.BarGraph), typeof(BarGraphWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Clock), typeof(ClockWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.AnalogClock), typeof(AnalogClockWidget));
        // 系统
        WidgetJsonConverter.Register(nameof(WidgetType.ScreenJump), typeof(ScreenJumpWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.PopupWindow), typeof(PopupWindowWidget));
        // 图表类
        WidgetJsonConverter.Register(nameof(WidgetType.RealtimeTrend), typeof(RealtimeTrendWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.HistoricalTrend), typeof(HistoricalTrendWidget));
        // M2-6 补全
        WidgetJsonConverter.Register(nameof(WidgetType.Polyline), typeof(PolylineWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Polygon), typeof(PolygonWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Arc), typeof(ArcWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.ScrollLabel), typeof(ScrollLabelWidget));
        // 说明：旧鉴别名 "ScrollText"（ScrollTextWidget 时代）不再注册为别名。
        // 含该 $type 的旧工程会被严格加载明确拒绝，由 Hmi.ProjectDoctor 的
        // FixRules.WidgetTypeRenames 做 ScrollText → ScrollLabel 改名升级。
        WidgetJsonConverter.Register(nameof(WidgetType.StateImage), typeof(StateImageWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.DropdownSelect), typeof(DropdownSelectWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Slider), typeof(SliderWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.ScreenKeyboard), typeof(ScreenKeyboardWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.BitStateSet), typeof(BitStateSetWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Gauge), typeof(GaugeWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.LiquidLevel), typeof(LiquidLevelWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.PieChart), typeof(PieChartWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.AlarmDisplay), typeof(AlarmDisplayWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.AlarmBar), typeof(AlarmBarWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.AlarmHistory), typeof(AlarmHistoryWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.EventDisplay), typeof(EventDisplayWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.SoundPlayer), typeof(SoundPlayerWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.VideoPlayer), typeof(VideoPlayerWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.UserLogin), typeof(UserLoginWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.RecipeCall), typeof(RecipeCallWidget));
        // 样式美化类 (M4)
        WidgetJsonConverter.Register(nameof(WidgetType.Progress), typeof(ProgressWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Step), typeof(StepWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Panel), typeof(PanelWidget));
        // 数据显示扩展 (M4)
        WidgetJsonConverter.Register(nameof(WidgetType.Led), typeof(LedWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Wave), typeof(WaveWidget));
        // 工业设备类 (M4)
        WidgetJsonConverter.Register(nameof(WidgetType.Blower), typeof(BlowerWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Conveyor), typeof(ConveyorWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Bottle), typeof(BottleWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.Thermometer), typeof(ThermometerWidget));
        WidgetJsonConverter.Register(nameof(WidgetType.KnifeSwitch), typeof(KnifeSwitchWidget));
    }

    /// <summary>确保静态构造函数已执行（在应用启动时调用）</summary>
    public static void EnsureRegistered() { }
}

/// <summary>
/// 程序集加载即注册控件类型。
/// <para>
/// 严格加载下"未注册"的后果不再是被静默跳过，而是**整份工程判为未知控件**——
/// 任何加载路径（Studio / Runtime / MCP / 离线工具 / 单测）都必须保证注册已发生，
/// 靠"记得在启动时调一次"太脆弱。模块初始化器在 Hmi.Controls 被加载时必执行，且注册幂等。
/// </para>
/// </summary>
internal static class WidgetTypeAutoRegistration
{
    // CA2255 警告的本意是"库不该用模块初始化器做副作用"，但这里的副作用正是我们需要的：
    // 注册必须与程序集加载同生命周期，否则任何忘记调用 EnsureRegistered 的加载路径
    // 都会把整份工程判成未知控件。注册本身幂等，重复执行无副作用。
#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Initialize() => WidgetTypeRegistration.EnsureRegistered();
#pragma warning restore CA2255
}
