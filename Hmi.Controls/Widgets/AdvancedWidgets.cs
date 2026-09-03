using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 仪表与图表 ----

/// <summary>仪表盘弧度形态。枚举值即扫过角度（度），可直接 (double)ArcAngle 取用。</summary>
public enum GaugeArcAngle
{
    /// <summary>半圆：从 9 点钟经 12 点钟到 3 点钟（起始 -90°，扫过 180°）</summary>
    Half = 180,
    /// <summary>3/4 圆：从 7 点半经 12 点钟到 4 点半（起始 -135°，扫过 270°）</summary>
    ThreeQuarter = 270
}

/// <summary>
/// 指针仪表控件：半圆/3-4圆刻度盘 + 指针 + 中央数值/单位/标题。
/// 支持 Min/Max 量程、单位文本、连续报警区段（Warning）与单阈值报警变色（AlarmHigh/AlarmLow）。
/// 渲染（ScreenRenderer.RenderGauge）与运行时刷新（MainWindow.UpdateGaugeValue）共用
/// GaugeGeometry 与 ResolveGaugeValueColor，保证设计态与运行态完全一致。
/// </summary>
public sealed class GaugeWidget : DataBoundWidget, IHasBorder
{
    public GaugeWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        // 仪表为横向布局（上半部表盘 + 下半部文字区），给出合理默认尺寸
        Width = 260;
        Height = 180;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量（从工程变量表读取）或直接地址（直连PLC）"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为\"直接地址\"时生效")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID（不填则使用工程首个设备）"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }
    [Category("数据"), DisplayName("最小值"), Description("量程最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; }
    [Category("数据"), DisplayName("最大值"), Description("量程最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;

    [Category("外观"), DisplayName("表盘弧度"), Description("半圆（180°）或 3/4 圆（270°）"), WidgetEditor("ComboBox", Options = new[] { "Half:半圆(180°)", "ThreeQuarter:3/4圆(270°)" })]
    public GaugeArcAngle ArcAngle { get; set; } = GaugeArcAngle.Half;
    [Category("外观"), DisplayName("刻度色"), Description("刻度线与刻度数字的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ScaleColor { get; set; } = new(255, 90, 90, 90);
    [Category("外观"), DisplayName("刻度字号"), Description("刻度数字字号（0=按控件尺寸自动推算）"), WidgetEditor("Numeric", Min = 0, Max = 72)]
    public double ScaleFontSize { get; set; }
    [Category("外观"), DisplayName("刻度带粗细"), Description("外圈刻度带弧线粗细（0=按控件尺寸自动推算）"), WidgetEditor("Numeric", Min = 0, Max = 100)]
    public double ArcThickness { get; set; }
    [Category("外观"), DisplayName("指针色"), Description("指针颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb NeedleColor { get; set; } = new(255, 220, 40, 40);
    [Category("外观"), DisplayName("值弧"), Description("是否绘制从最小值到当前值的进度弧")]
    public bool ShowProgressArc { get; set; } = false;
    [Category("外观"), DisplayName("值弧色"), Description("从最小值到当前值的进度弧颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ProgressColor { get; set; } = new(255, 33, 150, 243);

    [Category("中央显示"), DisplayName("显示数值"), Description("是否在表盘中央显示当前值")]
    public bool ShowValue { get; set; } = true;
    [Category("中央显示"), DisplayName("单位"), Description("单位文本（如 km/h、℃、MPa），显示在数值下方")]
    public string Unit { get; set; } = "";
    [Category("中央显示"), DisplayName("小数位"), Description("数值文本小数位数（0=仅整数）"), WidgetEditor("Numeric", Min = 0, Max = 6)]
    public int DecimalPlaces { get; set; } = 1;
    [Category("中央显示"), DisplayName("数值字号"), Description("中央数值字号（0=按控件尺寸自动推算）"), WidgetEditor("Numeric", Min = 0, Max = 200)]
    public double ValueFontSize { get; set; }
    [Category("中央显示"), DisplayName("数值色"), Description("中央数值颜色（报警时自动切换为报警色）"), WidgetEditor("ColorPicker")]
    public ColorArgb ValueColor { get; set; } = new(255, 40, 40, 40);

    [Category("中央显示"), DisplayName("底部标题"), Description("表盘底部标题文本（如\"当前车速\"），留空则不显示")]
    public string CenterTitle { get; set; } = "";
    [Category("中央显示"), DisplayName("标题字号"), Description("底部标题字号（0=按控件尺寸自动推算）"), WidgetEditor("Numeric", Min = 0, Max = 200)]
    public double TitleFontSize { get; set; }
    [Category("中央显示"), DisplayName("标题色"), Description("底部标题颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TitleColor { get; set; } = new(255, 110, 110, 110);

    [Category("报警"), DisplayName("高报警值"), Description("高于此值时指针与中央数值变高报警色；未设置表示不启用"), WidgetEditor("Numeric")]
    public double? AlarmHigh { get; set; }
    [Category("报警"), DisplayName("低报警值"), Description("低于此值时指针与中央数值变低报警色；未设置表示不启用"), WidgetEditor("Numeric")]
    public double? AlarmLow { get; set; }
    [Category("报警"), DisplayName("高报警色"), Description("超过高报警值时的指针与数值颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb AlarmHighColor { get; set; } = new(255, 200, 0, 0);
    [Category("报警"), DisplayName("低报警色"), Description("低于低报警值时的指针与数值颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb AlarmLowColor { get; set; } = new(255, 0, 120, 200);

    [Category("报警"), DisplayName("报警区段起始"), Description("刻度带上高亮的报警区段起始值；与结束值同时设置才生效"), WidgetEditor("Numeric")]
    public double? WarningStart { get; set; }
    [Category("报警"), DisplayName("报警区段结束"), Description("刻度带上高亮的报警区段结束值；与起始值同时设置才生效"), WidgetEditor("Numeric")]
    public double? WarningEnd { get; set; }
    [Category("报警"), DisplayName("报警区段色"), Description("报警区段刻度带的高亮颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb WarningColor { get; set; } = new(255, 220, 0, 0);
}

public sealed class LiquidLevelWidget : DataBoundWidget, IHasBorder
{
    public LiquidLevelWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量（从工程变量表读取）或直接地址（直连PLC）"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为\"直接地址\"时生效")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID（不填则使用工程首个设备）"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }
    [Category("数据"), DisplayName("最小值"), Description("最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; }
    [Category("数据"), DisplayName("最大值"), Description("最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("外观"), DisplayName("填充色"), Description("填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FillColor { get; set; } = new(255, 33, 150, 243);
}

public sealed class PieChartWidget : Widget
{
    [Category("数据"), DisplayName("扇区映射"), Description("扇区（标签-PLC变量名）映射列表")]
    public List<(string Label, string TagName)> Slices { get; set; } = new();
}

// ---- 报警与事件 ----

public sealed class AlarmDisplayWidget : Widget, IHasBorder, IHasFont
{
    public AlarmDisplayWidget()
    {
        // 默认黑底（与原硬编码 ListBox 黑底一致），用户可改 BackgroundColor 自定义列表背景
        BackgroundColor = new ColorArgb(255, 0, 0, 0);
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("外观"), Description("字体名称")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }
    [Category("外观"), DisplayName("字号"), Description("报警列表字号"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 12;
    [Category("外观"), DisplayName("行高"), Description("行高（0=自动）"), WidgetEditor("Numeric", Min = 0, Max = 200)]
    public double RowHeight { get; set; }
    [Category("外观"), DisplayName("显示表头"), Description("是否显示列头（时间/消息/优先级）")]
    public bool ShowHeader { get; set; } = true;

    [Category("行为"), DisplayName("显示已确认"), Description("是否显示已确认的报警")]
    public bool ShowAcked { get; set; } = true;
    [Category("数据"), DisplayName("最低优先级"), Description("报警最低优先级（null=全部）"),
     WidgetEditor("Numeric")]
    public int? MinPriority { get; set; }
}

public sealed class AlarmBarWidget : Widget, IHasFont, IHasBorder
{
    public AlarmBarWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
        // 默认外观与旧硬编码保持一致（黑底深灰边、1px 边框、直角），防视觉回归
        BackgroundColor = new(255, 20, 20, 20);
        BorderBrush = new(255, 80, 80, 80);
        BorderThickness = 1;
        BorderRadius = 0;
    }

    [Category("外观"), Description("字体名称")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("行为"), DisplayName("闪烁"), Description("是否闪烁")]
    public bool Blink { get; set; } = true;
}

public sealed class EventDisplayWidget : Widget, IHasBorder
{
    public EventDisplayWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("数据"), DisplayName("级别过滤"), Description("事件级别过滤（All/Info/Warn/Error）"),
     WidgetEditor("ComboBox", Options = new[] { "All", "Info", "Warning", "Error", "Audit" })]
    public string LevelFilter { get; set; } = "All";
    [Category("外观"), DisplayName("字号"), Description("事件列表字号"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 11;
}

// ---- 系统 ----

public sealed class ScreenJumpWidget : Widget, IHasBorder
{
    public ScreenJumpWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("内容"), DisplayName("目标画面"), Description("目标画面ID"),
     WidgetEditor("ScreenSelector")]
    public string TargetScreenId { get; set; } = "";
    [Category("内容"), DisplayName("按钮标签"), Description("按钮显示文本")]
    public string Label { get; set; } = ">>";
}

public sealed class UserLoginWidget : Widget, IHasBorder
{
    public UserLoginWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("安全"), DisplayName("安全级别"), Description("登录所需的最低安全级别"),
     WidgetEditor("Numeric", Min = 0, Max = 99)]
    public new int MinSecurityLevel { get; set; } = 0;
}

public sealed class RecipeCallWidget : Widget, IHasBorder
{
    public RecipeCallWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("内容"), DisplayName("配方组ID"), Description("目标配方组ID")]
    public string RecipeGroupId { get; set; } = "";
}

// ---- 多媒体 ----

public sealed class SoundPlayerWidget : Widget, IHasBorder
{
    public SoundPlayerWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("内容"), DisplayName("音频文件"), Description("音频文件路径")]
    public string File { get; set; } = "";
    [Category("行为"), DisplayName("循环播放"), Description("是否循环播放")]
    public bool Loop { get; set; }
    [Category("行为"), DisplayName("音量"), Description("音量（0~100）"),
     WidgetEditor("Numeric", Min = 0, Max = 100)]
    public int Volume { get; set; } = 80;
}

public sealed class VideoPlayerWidget : Widget
{
    [Category("内容"), DisplayName("视频路径"), Description("视频文件路径/URL")]
    public string Source { get; set; } = "";
    [Category("行为"), DisplayName("自动播放"), Description("是否自动播放")]
    public bool AutoPlay { get; set; }
}

public sealed class WebBrowserWidget : Widget
{
    [Category("内容"), DisplayName("网页地址"), Description("网页URL")]
    public string Url { get; set; } = "";
}
