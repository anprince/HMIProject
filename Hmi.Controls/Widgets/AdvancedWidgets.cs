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
    [Category("中央显示"), DisplayName("单位"), Description("单位文本（如 km/h、℃、MPa），显示在数值下方（单位Key 为空时使用）")]
    public string Unit { get; set; } = "";
    [Category("多语言"), DisplayName("单位Key"), Description("单位的多语言词条 Key；留空则直接显示单位"), WidgetEditor("LangKey")]
    public string? UnitKey { get; set; }
    [Category("中央显示"), DisplayName("小数位"), Description("数值文本小数位数（0=仅整数）"), WidgetEditor("Numeric", Min = 0, Max = 6)]
    public int DecimalPlaces { get; set; } = 1;
    [Category("中央显示"), DisplayName("数值字号"), Description("中央数值字号（0=按控件尺寸自动推算）"), WidgetEditor("Numeric", Min = 0, Max = 200)]
    public double ValueFontSize { get; set; }
    [Category("中央显示"), DisplayName("数值色"), Description("中央数值颜色（报警时自动切换为报警色）"), WidgetEditor("ColorPicker")]
    public ColorArgb ValueColor { get; set; } = new(255, 40, 40, 40);

    [Category("中央显示"), DisplayName("底部标题"), Description("表盘底部标题文本（如\"当前车速\"），留空则不显示（标题Key 为空时使用）")]
    public string CenterTitle { get; set; } = "";
    [Category("多语言"), DisplayName("标题Key"), Description("底部标题的多语言词条 Key；留空则直接显示标题"), WidgetEditor("LangKey")]
    public string? CenterTitleKey { get; set; }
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
    [Category("数据"), DisplayName("扇区"), Description("扇区列表：每项可绑一个变量取实时值，不绑变量则用静态值（属性面板里点右侧按钮编辑）")]
    public List<PieSlice> Slices { get; set; } = new();

    [Category("外观"), DisplayName("显示百分比"), Description("在扇区上标注占比与数值")]
    public bool ShowPercent { get; set; } = true;

    [Category("外观"), DisplayName("显示图例"), Description("在右侧显示「颜色 + 标签 + 数值」的图例")]
    public bool ShowLegend { get; set; } = true;

    [Category("行为"), DisplayName("按值排序"), Description("按数值从大到小排列扇区（小扇区不再被挤在一起）")]
    public bool SortByValue { get; set; } = true;
}

/// <summary>
/// 饼图的一个扇区：绑变量取实时值，或（不绑变量时）使用静态值。
/// </summary>
/// <remarks>
/// 属性名 <see cref="TagName"/> 是对外的兼容锚点：<c>Screen.GetAllReferencedTagNames</c> 用反射按这个名字
/// 采集变量引用（供变量校验与可见变量解析用）。早期用 <c>(string Label, string TagName)</c> 元组时，
/// 元组的元素是**字段** Item1/Item2 而不是属性，反射按 "TagName" 取不到任何东西，
/// 饼图的变量因此从未进入引用清单——改成显式类型后这条路径才真正生效。
/// </remarks>
public sealed class PieSlice
{
    [Category("数据"), DisplayName("标签"), Description("图例与扇区上显示的名称")]
    public string Label { get; set; } = "";

    [Category("数据"), DisplayName("变量"), Description("绑定的PLC变量名（写法与其它控件一致，通常是「分组.变量名」）；留空则用静态值")]
    public string TagName { get; set; } = "";

    [Category("数据"), DisplayName("静态值"), Description("不绑变量时使用的固定数值")]
    public double Value { get; set; }

    [Category("外观"), DisplayName("颜色"), Description("扇区颜色（#RRGGBB / #AARRGGBB）；留空则用内置调色板")]
    public ColorArgb? Color { get; set; }

    /// <summary>深拷贝：Widget.DeepClone 复制 Slices 列表时逐元素调用（可变类必须换新实例）。</summary>
    public PieSlice Clone() => new()
    { Label = Label, TagName = TagName, Value = Value, Color = Color };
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

    // ─── 列显隐与列宽（与历史报警共用同一套列语义，两张表并排像同一个控件族）───

    [Category("列"), DisplayName("时间列"), Description("是否显示时间列")]
    public bool ShowTimeColumn { get; set; } = true;
    [Category("列"), DisplayName("优先级列"), Description("是否显示优先级列")]
    public bool ShowPriorityColumn { get; set; } = true;
    [Category("列"), DisplayName("类别列"), Description("是否显示报警类别列（默认关：多数工程未填类别）")]
    public bool ShowCategoryColumn { get; set; }
    [Category("列"), DisplayName("状态列"), Description("是否显示状态列（活动/已清除/已确认）")]
    public bool ShowStateColumn { get; set; } = true;
    [Category("列"), DisplayName("操作员列"), Description("是否显示操作员列（确认人；默认关）")]
    public bool ShowOperatorColumn { get; set; }

    [Category("列"), DisplayName("时间列宽"), Description("时间列宽度（像素）"), WidgetEditor("Numeric", Min = 40, Max = 400)]
    public double TimeColumnWidth { get; set; } = 140;
    [Category("列"), DisplayName("优先级列宽"), Description("优先级列宽度（像素）"), WidgetEditor("Numeric", Min = 20, Max = 200)]
    public double PriorityColumnWidth { get; set; } = 60;
    [Category("列"), DisplayName("类别列宽"), Description("类别列宽度（像素）"), WidgetEditor("Numeric", Min = 20, Max = 300)]
    public double CategoryColumnWidth { get; set; } = 90;
    [Category("列"), DisplayName("状态列宽"), Description("状态列宽度（像素）"), WidgetEditor("Numeric", Min = 20, Max = 300)]
    public double StateColumnWidth { get; set; } = 120;
    [Category("列"), DisplayName("操作员列宽"), Description("操作员列宽度（像素）"), WidgetEditor("Numeric", Min = 20, Max = 300)]
    public double OperatorColumnWidth { get; set; } = 90;

    [Category("列"), DisplayName("时间格式"), Description("时间列显示格式")]
    public AlarmTimeFormat TimeFormat { get; set; } = AlarmTimeFormat.HHmmss;

    // ─── 过滤 / 排序 / 条数 ───

    [Category("数据"), DisplayName("类别过滤"), Description("只显示该类别（报警定义的类别字段）；空=全部类别")]
    public string CategoryFilter { get; set; } = "";

    [Category("数据"), DisplayName("排序字段"), Description("排序依据")]
    public AlarmSortField SortBy { get; set; } = AlarmSortField.Priority;

    [Category("数据"), DisplayName("降序"), Description("排序方向：勾选=降序（优先级高的在前 / 时间新的在前）")]
    public bool SortDescending { get; set; } = true;

    [Category("数据"), DisplayName("最多显示"), Description("最多显示条数（0=不限）"), WidgetEditor("Numeric", Min = 0, Max = 500)]
    public int MaxRows { get; set; }

    [Category("行为"), DisplayName("自动滚到最新"), Description("列表刷新后自动滚到最新一条（排序为时间降序时有意义）")]
    public bool AutoScrollToNewest { get; set; }

    // ─── 处置（A 组）───

    [Category("行为"), DisplayName("行内确认按钮"), Description("每行显示「确认」按钮")]
    public bool ShowAckButtons { get; set; } = true;

    [Category("行为"), DisplayName("批量确认按钮"), Description("表头显示「确认选中」「全部确认」按钮")]
    public bool ShowBulkAckButtons { get; set; } = true;

    [Category("行为"), DisplayName("未确认闪烁"), Description("未确认的行整行闪烁（默认关，避免干扰）")]
    public bool BlinkUnacked { get; set; }

    // ─── 行点击（C 组）───

    [Category("行为"), DisplayName("行点击动作"), Description("单击行的行为：选中 / 跳转画面")]
    public AlarmRowClickAction RowClickAction { get; set; } = AlarmRowClickAction.Select;

    [Category("行为"), DisplayName("跳转目标画面"), Description("行点击动作=跳转时的目标画面"),
     WidgetEditor("ScreenSelector")]
    public string TargetScreenId { get; set; } = "";

    [Category("行为"), DisplayName("行内跳转按钮"), Description("每行显示「跳转」按钮（不改变行点击行为）")]
    public bool ShowJumpButton { get; set; }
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

    [Category("行为"), DisplayName("显示形态"),
     Description("静态=最高优先级一条；横向滚动=消息右到左循环滚动；多条轮播=按优先级轮播前 N 条")]
    public AlarmBarScrollMode ScrollMode { get; set; } = AlarmBarScrollMode.Static;

    [Category("行为"), DisplayName("轮播条数"), Description("多条轮播时轮播的报警条数"),
     WidgetEditor("Numeric", Min = 1, Max = 20)]
    public int DisplayCount { get; set; } = 3;

    [Category("行为"), DisplayName("滚动速度"), Description("横向滚动速度（像素/秒）"),
     WidgetEditor("Numeric", Min = 1, Max = 600)]
    public double ScrollSpeed { get; set; } = 60;

    [Category("行为"), DisplayName("轮播间隔"), Description("多条轮播时每条停留时长（毫秒）"),
     WidgetEditor("Numeric", Min = 500, Max = 60000)]
    public int CarouselIntervalMs { get; set; } = 3000;

    [Category("行为"), DisplayName("目标画面"), Description("点击报警条跳转的画面（空=不跳转）"),
     WidgetEditor("ScreenSelector")]
    public string TargetScreenId { get; set; } = "";
}

/// <summary>报警条显示形态</summary>
public enum AlarmBarScrollMode
{
    /// <summary>静态：只显示最高优先级一条 + 剩余计数（默认，与旧版行为一致）</summary>
    Static = 0,

    /// <summary>横向滚动：整条消息从右到左循环滚动，右侧固定显示剩余计数</summary>
    Scroll = 1,

    /// <summary>多条轮播：按优先级降序轮播前 N 条，文本前缀 i/N</summary>
    Carousel = 2,
}

/// <summary>「历史报警」控件的默认时间范围</summary>
public enum AlarmHistoryRange
{
    Today = 0,
    Last24Hours = 1,
    Last7Days = 2,
    Last30Days = 3,
    All = 4,
    Custom = 5,
}

/// <summary>「历史报警」的确认状态过滤</summary>
public enum AlarmHistoryAckFilter
{
    All = 0,
    Acked = 1,
    Unacked = 2,
}

/// <summary>历史报警行的状态（由 AlarmRecord 的清除/确认时间推导；驱动状态文案配色）</summary>
public enum AlarmHistoryStateKind
{
    /// <summary>活动（未清除、未确认）</summary>
    Active = 0,

    /// <summary>已清除但未确认</summary>
    Cleared = 1,

    /// <summary>已确认（确认动作也意味着这条报警已被处理）</summary>
    Acked = 2,
}

/// <summary>
/// 历史报警——从运行端 SQLite 历史库回看报警记录（时间范围/类别/优先级/确认状态过滤 + 分页 + CSV 导出）。
/// 控件本身不访问数据库：运行时由装配层查询并填充列表，设计模式填示例行（与报警列表同一套"所见即所得"约定）。
/// </summary>
public sealed class AlarmHistoryWidget : Widget, IHasBorder, IHasFont
{
    public AlarmHistoryWidget()
    {
        BackgroundColor = new ColorArgb(255, 20, 20, 20);
        BorderBrush = new ColorArgb(255, 80, 80, 80);
        BorderThickness = 1;
        BorderRadius = 0;
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    // ─── 外观（IHasBorder / IHasFont）───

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

    [Category("外观"), DisplayName("字号"), Description("表格字号"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 12;

    [Category("外观"), DisplayName("行高"), Description("数据行高度（像素）"), WidgetEditor("Numeric", Min = 20, Max = 200)]
    public double RowHeight { get; set; } = 40;

    [Category("外观"), DisplayName("显示表头"), Description("是否显示列头（时间/消息/优先级/状态/操作员）")]
    public bool ShowHeader { get; set; } = true;

    // ─── 数据与交互 ───

    [Category("数据"), DisplayName("默认时间范围"),
     Description("打开画面时的时间范围（自定义=运行时由起止日期选择器决定）")]
    public AlarmHistoryRange DefaultRange { get; set; } = AlarmHistoryRange.Today;

    [Category("数据"), DisplayName("类别过滤"), Description("报警类别（报警定义的类别字段）；空=全部类别")]
    public string CategoryFilter { get; set; } = "";

    [Category("数据"), DisplayName("最低优先级"), Description("报警最低优先级（null=全部）"),
     WidgetEditor("Numeric")]
    public int? MinPriority { get; set; }

    [Category("数据"), DisplayName("确认状态"), Description("确认状态过滤（全部/仅已确认/仅未确认）")]
    public AlarmHistoryAckFilter AckFilter { get; set; } = AlarmHistoryAckFilter.All;

    [Category("数据"), DisplayName("每页条数"), Description("分页大小（条/页）"), WidgetEditor("Numeric", Min = 5, Max = 500)]
    public int PageSize { get; set; } = 20;

    [Category("行为"), DisplayName("显示过滤栏"), Description("是否显示顶部过滤栏（时间范围/翻页/导出）")]
    public bool ShowFilterBar { get; set; } = true;

    [Category("行为"), DisplayName("显示导出"), Description("是否显示 CSV 导出按钮")]
    public bool ShowExportButton { get; set; } = true;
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
    [Category("内容"), DisplayName("按钮标签"), Description("按钮显示文本（标签Key 为空时使用）")]
    public string Label { get; set; } = ">>";
    [Category("多语言"), DisplayName("标签Key"), Description("按钮文字的多语言词条 Key；留空则直接显示按钮标签"), WidgetEditor("LangKey")]
    public string? LabelKey { get; set; }

    /// <summary>
    /// 按钮字号。**默认 0 = 不设置**，沿用 WPF Button 的既有默认值——
    /// 老画面（标题栏里的「IO 监控」「← 主画面」）外观因此完全不变；底部导航条这类新场景显式设 14。
    /// </summary>
    [Category("外观"), DisplayName("字号"), Description("按钮字号（0=沿用默认）"),
     WidgetEditor("Numeric", Min = 0, Max = 72)]
    public double FontSize { get; set; }

    /// <summary>
    /// 按钮文字颜色。默认深灰——与历史行为一致（此前硬编码浅蓝底 + 主题深色字）。
    /// 放在深色标题条上做导航时显式设为白色。
    /// </summary>
    [Category("外观"), DisplayName("文字色"), Description("按钮文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 32, 32, 32);

    // ─── 当前页高亮（底部导航条用：标出"你在这里"）───

    /// <summary>当前画面等于目标画面时用高亮色显示（默认关闭，保证既有画面零变化）</summary>
    [Category("行为"), DisplayName("当前页高亮"), Description("当前画面等于目标画面时用高亮色显示")]
    public bool HighlightWhenActive { get; set; }

    /// <summary>高亮底色（当前页）</summary>
    [Category("行为"), DisplayName("高亮底色"), Description("当前页的高亮底色"), WidgetEditor("ColorPicker")]
    public ColorArgb ActiveColor { get; set; } = new(255, 33, 150, 243);

    /// <summary>非当前页底色（null=沿用背景色）</summary>
    [Category("行为"), DisplayName("非高亮底色"), Description("非当前页的底色（空=沿用背景色）"), WidgetEditor("ColorPicker")]
    public ColorArgb? InactiveColor { get; set; }

    /// <summary>当前页文字色（null=沿用文字色）</summary>
    [Category("行为"), DisplayName("高亮文字色"), Description("当前页的文字色（空=沿用文字色）"), WidgetEditor("ColorPicker")]
    public ColorArgb? ActiveFontColor { get; set; }
}

// ---- 弹出窗口 ----

/// <summary>弹窗触发方式（数值序列化，只允许在末尾追加）</summary>
public enum PopupTriggerMode
{
    /// <summary>点击元件打开（由标题栏 ✕ / 点击窗外 / 超时关闭）</summary>
    Click = 0,

    /// <summary>绑定位电平：=1 显示、=0 关闭（对标威纶通「位地址触发」的电平语义）</summary>
    BitLevel = 1,
}

/// <summary>弹窗位置（数值序列化，只允许在末尾追加）</summary>
public enum PopupPositionMode
{
    /// <summary>跟随触发元件左上角，再用偏移微调</summary>
    AlignToObject = 0,

    /// <summary>在运行窗口可视区居中</summary>
    Center = 1,

    /// <summary>绝对坐标（相对画面左上角，随画面滚动一起移动）</summary>
    Absolute = 2,
}

/// <summary>
/// 弹出窗口元件——把一个「目标画面」以浮动小窗口的形式弹在运行画面上。
/// </summary>
/// <remarks>
/// <para>
/// 对标威纶通 EBPro 的「弹出窗口」对象：本元件是**纯数据**，不含任何 WPF 代码；
/// 弹窗内容就是工程里的一张普通画面（<see cref="TargetScreenId"/>），
/// 运行端把它渲染进一个带遮罩的浮动框里（见 <c>Hmi.Runtime/Views/MainWindow.Popups.cs</c>）。
/// </para>
/// <para>
/// 与「底层/中层/顶层画面」的区别：分层画面永远是整屏、每槽位只能有一张；
/// 弹窗是**局部窗口**、可同时开多个、可跟随触发元件定位，且不占用任何层槽位。
/// </para>
/// </remarks>
public sealed class PopupWindowWidget : DataBoundWidget
{
    public PopupWindowWidget()
    {
        Width = 100;
        Height = 36;
        Label = "弹窗";
        BorderRadius = 8;
        FrameBackgroundColor = null;
        BorderColor = null;
        ShowTitleBar = true;
        ShowCloseButton = true;
        AllowDrag = true;
        ShowShadow = true;
        DimBackground = true;
        OverlayColor = new(128, 0, 0, 0);
        CloseOnOutsideClick = true;
    }

    // ─── 内容 ───

    [Category("内容"), DisplayName("目标画面"), Description("弹窗内容画面（建议单独建一张小尺寸画面，如 400×260）"),
     WidgetEditor("ScreenSelector")]
    public string TargetScreenId { get; set; } = "";

    [Category("内容"), DisplayName("窗口标题"), Description("标题栏文字（标题Key 为空时使用；都为空则显示目标画面名）")]
    public string Title { get; set; } = "";
    [Category("多语言"), DisplayName("标题Key"), Description("窗口标题的多语言词条 Key；留空则直接显示窗口标题"), WidgetEditor("LangKey")]
    public string? TitleKey { get; set; }

    [Category("外观"), DisplayName("元件文字"), Description("触发元件上显示的文字（元件文字Key 为空时使用）")]
    public string Label { get; set; }
    [Category("多语言"), DisplayName("元件文字Key"), Description("触发元件文字的多语言词条 Key；留空则直接显示元件文字"), WidgetEditor("LangKey")]
    public string? LabelKey { get; set; }

    // ─── 触发 ───

    [Category("行为"), DisplayName("触发方式"), Description("点击元件打开 / 绑定位=1 显示、=0 关闭")]
    public PopupTriggerMode TriggerMode { get; set; } = PopupTriggerMode.Click;

    // ─── 位置与尺寸 ───

    [Category("位置"), DisplayName("弹出位置"), Description("跟随元件 / 窗口居中 / 绝对坐标")]
    public PopupPositionMode PositionMode { get; set; } = PopupPositionMode.AlignToObject;

    [Category("位置"), DisplayName("水平偏移"), Description("相对对齐点的水平偏移（像素）"),
     WidgetEditor("Numeric", Min = -4096, Max = 4096)]
    public double OffsetX { get; set; }

    [Category("位置"), DisplayName("垂直偏移"), Description("相对对齐点的垂直偏移（像素）"),
     WidgetEditor("Numeric", Min = -4096, Max = 4096)]
    public double OffsetY { get; set; }

    [Category("位置"), DisplayName("绝对 X"), Description("「绝对坐标」模式的 X（相对画面左上角）"),
     WidgetEditor("Numeric", Min = 0, Max = 8192)]
    public double AbsoluteX { get; set; }

    [Category("位置"), DisplayName("绝对 Y"), Description("「绝对坐标」模式的 Y（相对画面左上角）"),
     WidgetEditor("Numeric", Min = 0, Max = 8192)]
    public double AbsoluteY { get; set; }

    [Category("位置"), DisplayName("内容区宽"), Description("弹窗内容区宽度（0=目标画面宽度），超出时等比缩放"),
     WidgetEditor("Numeric", Min = 0, Max = 8192)]
    public double PopupWidth { get; set; }

    [Category("位置"), DisplayName("内容区高"), Description("弹窗内容区高度（0=目标画面高度），超出时等比缩放"),
     WidgetEditor("Numeric", Min = 0, Max = 8192)]
    public double PopupHeight { get; set; }

    [Category("位置"), DisplayName("叠放次序"), Description("多弹窗叠加时的次序（大的在上）"),
     WidgetEditor("Numeric", Min = 0, Max = 999)]
    public int ZOrder { get; set; }

    // ─── 外观 ───

    [Category("外观"), DisplayName("标题栏"), Description("是否显示标题栏")]
    public bool ShowTitleBar { get; set; }

    [Category("外观"), DisplayName("关闭按钮"), Description("标题栏右上角是否显示关闭按钮")]
    public bool ShowCloseButton { get; set; }

    [Category("外观"), DisplayName("可拖动"), Description("是否允许拖动标题栏移动窗口")]
    public bool AllowDrag { get; set; }

    [Category("外观"), DisplayName("窗口底色"), Description("弹窗底色（空=跟随主题）"),
     WidgetEditor("ColorPicker")]
    public ColorArgb? FrameBackgroundColor { get; set; }

    [Category("外观"), DisplayName("边框色"), Description("弹窗边框色（空=跟随主题强调色）"),
     WidgetEditor("ColorPicker")]
    public ColorArgb? BorderColor { get; set; }

    [Category("外观"), DisplayName("圆角半径"), Description("弹窗圆角半径"),
     WidgetEditor("Numeric", Min = 0, Max = 60)]
    public double BorderRadius { get; set; }

    [Category("外观"), DisplayName("投影"), Description("是否给弹窗加投影（浮起效果）")]
    public bool ShowShadow { get; set; }

    [Category("外观"), DisplayName("元件底色"), Description("触发元件底色（空=默认浅蓝）"),
     WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), DisplayName("元件文字色"), Description("触发元件文字颜色"),
     WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 32, 32, 32);

    [Category("外观"), DisplayName("元件字号"), Description("触发元件字号（0=沿用默认）"),
     WidgetEditor("Numeric", Min = 0, Max = 72)]
    public double FontSize { get; set; }

    // ─── 遮罩与关闭 ───

    [Category("行为"), DisplayName("背景遮罩"), Description("弹出时压暗下层并拦截下层点击")]
    public bool DimBackground { get; set; }

    [Category("行为"), DisplayName("遮罩色"), Description("背景遮罩颜色（含透明度）"),
     WidgetEditor("ColorPicker")]
    public ColorArgb? OverlayColor { get; set; }

    [Category("行为"), DisplayName("点窗外关闭"), Description("点击遮罩（窗口外）时关闭")]
    public bool CloseOnOutsideClick { get; set; }

    [Category("行为"), DisplayName("自动关闭"), Description("打开后多少秒自动关闭（0=不自动关闭）"),
     WidgetEditor("Numeric", Min = 0, Max = 86400)]
    public int AutoCloseSeconds { get; set; }
}

/// <summary>用户登录元件的显示模式（对标威纶通：登录/登出元件 与 当前使用者显示元件）</summary>
public enum UserLoginDisplayMode
{
    /// <summary>按钮：未登录点击弹登录框，已登录点击登出</summary>
    Login,
    /// <summary>只读显示当前登录用户（未登录时显示「未登录」）</summary>
    CurrentUser,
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

    [Category("行为"), DisplayName("显示模式"), Description("登录按钮：点击登录/登出；当前用户：只读显示已登录用户")]
    public UserLoginDisplayMode DisplayMode { get; set; } = UserLoginDisplayMode.Login;

    // 「安全级别」直接用基类 Widget.MinSecurityLevel（运行时 ApplySecurityLevel 按它灰显禁用）。
    // ⚠️ 不要在这里用 new 隐藏同名属性：安全门读的是基类引用，隐藏会让配置变成死旋钮。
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

    [Category("内容"), DisplayName("音频文件"), Description("音频文件路径（wav/mp3/wma 等；相对路径按工程目录解析）"),
     HasBrowseButton(Filter = "音频文件|*.wav;*.mp3;*.wma;*.m4a;*.flac|所有文件|*.*")]
    public string File { get; set; } = "";
    [Category("行为"), DisplayName("循环播放"), Description("播放到结尾后是否从头循环；关闭则播完即止")]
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
