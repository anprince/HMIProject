using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 数据显示 ----

public sealed class BarGraphWidget : DataBoundWidget, IHasBorder
{
    public BarGraphWidget()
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
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;
    [Category("外观"), DisplayName("填充色"), Description("填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FillColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("轨道色"), Description("未填充部分（轨道）颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TrackColor { get; set; } = new(255, 232, 232, 232);
    [Category("外观"), DisplayName("垂直"), Description("是否垂直显示（从下往上填充）；仅单柱模式生效")]
    public bool Vertical { get; set; } = false;

    // ─── 图表模式（Bars 非空时启用：多柱 + 坐标轴 + 网格 + 柱顶数值）───

    [Category("数据"), DisplayName("数据项"), Description("每根柱子的标签与绑定变量；为空时退化为单柱模式（用上面的绑定变量与最小值/最大值）")]
    public List<BarItem> Bars { get; set; } = new();
    [Category("数据"), DisplayName("自动量程"), Description("打开：Y 轴上限按数据最大值自动确定（单柱模式用 最大值）；关闭：用最小值/最大值")]
    public bool AutoScale { get; set; } = true;

    [Category("外观"), DisplayName("显示网格"), Description("是否绘制横向网格线与 Y 轴刻度数值")]
    public bool ShowGrid { get; set; } = true;
    [Category("外观"), DisplayName("显示数值"), Description("是否在柱顶显示数值")]
    public bool ShowValue { get; set; } = true;
    [Category("外观"), DisplayName("小数位"), Description("数值与刻度文本的小数位数"), WidgetEditor("Numeric", Min = 0, Max = 3)]
    public int Decimals { get; set; } = 0;
    [Category("外观"), DisplayName("坐标轴色"), Description("坐标轴颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb AxisColor { get; set; } = new(255, 138, 138, 138);
    [Category("外观"), DisplayName("网格色"), Description("网格虚线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb GridColor { get; set; } = new(255, 224, 224, 224);
    [Category("外观"), DisplayName("文字色"), Description("标签与刻度文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TextColor { get; set; } = new(255, 96, 96, 96);
    [Category("外观"), DisplayName("柱宽比"), Description("柱子宽度占槽位的比例"), WidgetEditor("Numeric", Min = 0.2, Max = 1.0)]
    public double BarWidthRatio { get; set; } = 0.6;

    [Category("报警"), DisplayName("辅助线值"), Description("可选：画一条横向虚线标记（如 1000），留空不画"), WidgetEditor("Numeric")]
    public double? MarkValue { get; set; }
    [Category("报警"), DisplayName("辅助线色"), Description("辅助线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb MarkColor { get; set; } = new(255, 255, 152, 0);

    /// <summary>当前值相对 Min/Max 的填充比例（0~1）：单柱模式的渲染与运行时刷新共用，保证设计/运行一致。</summary>
    public static double FillRatio(BarGraphWidget w, double value)
    {
        var span = Math.Max(w.Max - w.Min, double.Epsilon);
        return Math.Clamp((value - w.Min) / span, 0, 1);
    }
}

/// <summary>柱状图的一根柱子：柱下标签、绑定变量、可选颜色与设计期预览值。</summary>
public sealed class BarItem
{
    [Description("柱下标签（如 周一 / 1# 机组）")]
    public string Label { get; set; } = "";
    [Description("绑定的PLC变量名（变量模式）")]
    public string TagName { get; set; } = "";
    [Description("柱子颜色；留空用控件的填充色")]
    public ColorArgb? Color { get; set; }
    [Description("设计期预览值（运行时由绑定变量覆盖）")]
    public double Value { get; set; }

    /// <summary>深拷贝：Widget.DeepClone 复制 Bars 列表时逐元素调用（可变类必须换新实例）。</summary>
    public BarItem Clone() => new()
    { Label = Label, TagName = TagName, Color = Color, Value = Value };
}

public sealed class ClockWidget : Widget, IHasFont
{
    public ClockWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Center;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    [Category("外观"), DisplayName("字体"), Description("字体名称，如 Consolas、LCD 等；留空=系统默认")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("内容"), DisplayName("运行模式"), Description("System=系统时间 | TagElapsed=从变量读取秒数 | TagCountdown=从变量读取倒计时秒数")]
    public ClockMode Mode { get; set; } = ClockMode.System;

    [Category("内容"), DisplayName("显示日期"), Description("是否同时显示日期和时间（仅 System 模式生效）")]
    public bool ShowDate { get; set; }

    [Category("内容"), DisplayName("时间格式"), Description("12/24小时制，是否显示秒")]
    public ClockTimeFormat TimeFormat { get; set; } = ClockTimeFormat.HHMMSS;

    [Category("内容"), DisplayName("日期格式"), Description("仅 ShowDate=true 时生效")]
    public ClockDateFormat DateFormat { get; set; } = ClockDateFormat.YMD;

    [Category("外观"), DisplayName("字号"), Description("字体大小（0=默认18）"),
     WidgetEditor("Numeric", Min = 8, Max = 128)]
    public double FontSize { get; set; }

    [Category("外观"), DisplayName("字体颜色"), Description("文字颜色，默认钢蓝色 #2D82D2"),
     WidgetEditor("ColorPicker")]
    public ColorArgb ForegroundColor { get; set; } = new(255, 45, 130, 210);

    [Category("外观"), DisplayName("闪烁冒号"), Description("冒号每秒交替显示，模拟电子钟效果")]
    public bool BlinkColon { get; set; }

    [Category("数据"), DisplayName("使用 UTC"), Description("使用世界协调时间（仅 System 模式生效）")]
    public bool IsUtcTime { get; set; }

    // ─── 内部运行时状态（非序列化，不显示在属性面板）───

    /// <summary>上次更新时间戳，用于 TagElapsed/TagCountdown 模式的差值检测</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    [System.ComponentModel.Browsable(false)]
    public double LastTagValue { get; set; } = double.NaN;

    /// <summary>根据当前时间和控件属性生成显示文本（仅 System 模式）</summary>
    public static string GetDisplayText(ClockWidget w)
    {
        if (w.Mode != ClockMode.System)
            return w.TimeFormat switch
            {
                ClockTimeFormat.HHMMSS => "00:00:00",
                ClockTimeFormat.HHMM => "00:00",
                ClockTimeFormat.HHMMSS12 => "12:00:00 AM",
                ClockTimeFormat.HHMM12 => "12:00 AM",
                _ => "00:00:00"
            };

        var now = w.IsUtcTime ? DateTime.UtcNow : DateTime.Now;

        if (w.ShowDate)
        {
            var datePart = w.DateFormat switch
            {
                ClockDateFormat.YMD => now.ToString("yyyy-MM-dd"),
                ClockDateFormat.MDY => now.ToString("MM/dd/yyyy"),
                ClockDateFormat.DMY => now.ToString("dd/MM/yyyy"),
                _ => now.ToString("yyyy-MM-dd")
            };
            var timePart = w.TimeFormat switch
            {
                ClockTimeFormat.HHMMSS => "HH:mm:ss",
                ClockTimeFormat.HHMM => "HH:mm",
                ClockTimeFormat.HHMMSS12 => "hh:mm:ss tt",
                ClockTimeFormat.HHMM12 => "hh:mm tt",
                _ => "HH:mm:ss"
            };
            return ApplyBlink($"{datePart} {now.ToString(timePart)}", w.BlinkColon);
        }

        var time = w.TimeFormat switch
        {
            ClockTimeFormat.HHMMSS => now.ToString("HH:mm:ss"),
            ClockTimeFormat.HHMM => now.ToString("HH:mm"),
            ClockTimeFormat.HHMMSS12 => now.ToString("hh:mm:ss tt"),
            ClockTimeFormat.HHMM12 => now.ToString("hh:mm tt"),
            _ => now.ToString("HH:mm:ss")
        };
        return ApplyBlink(time, w.BlinkColon);
    }

    /// <summary>将秒数格式化为时间文本</summary>
    public static string FormatSeconds(double totalSeconds, ClockTimeFormat fmt, bool blinkColon)
    {
        if (double.IsNaN(totalSeconds) || double.IsInfinity(totalSeconds))
            return "---";

        var isNegative = totalSeconds < 0;
        var abs = Math.Abs(totalSeconds);
        var ts = TimeSpan.FromSeconds(abs);

        var h = (int)ts.TotalHours;
        var m = ts.Minutes;
        var s = ts.Seconds;

        string text = fmt switch
        {
            ClockTimeFormat.HHMMSS => $"{(isNegative ? "-" : "")}{h:D2}:{m:D2}:{s:D2}",
            ClockTimeFormat.HHMM => $"{(isNegative ? "-" : "")}{h:D2}:{m:D2}",
            // 12小时制：显示 AM/PM 但用 24h 小时值（PLC 数值无 AM/PM 概念）
            ClockTimeFormat.HHMMSS12 => $"{(isNegative ? "-" : "")}{h:D2}:{m:D2}:{s:D2}",
            ClockTimeFormat.HHMM12 => $"{(isNegative ? "-" : "")}{h:D2}:{m:D2}",
            _ => $"{(isNegative ? "-" : "")}{h:D2}:{m:D2}:{s:D2}"
        };

        return ApplyBlink(text, blinkColon);
    }

    /// <summary>闪烁冒号：每秒交替替换 ":" 为 " " 模拟电子钟效果</summary>
    private static string ApplyBlink(string text, bool enabled)
    {
        if (!enabled) return text;
        return DateTime.Now.Second % 2 == 0 ? text : text.Replace(":", " ");
    }
}

/// <summary>
/// 表盘时钟控件（模拟指针式时钟）：圆形表盘 + 刻度 + 1~12 数字 + 时/分/秒三根指针。
/// 运行时以系统时间为准，指针随 UI 定时器旋转走动；设计模式渲染当前时刻静止表盘。
/// </summary>
public sealed class AnalogClockWidget : Widget, IHasBorder
{
    public AnalogClockWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        // 表盘半径取 min(Width, Height)/2 - 2，默认 100×40（基类）会缩成扁小的圆，
        // 刻度/数字/日期文本重叠不可读，故默认给正方形尺寸。
        Width = 180;
        Height = 180;
    }

    [Category("外观"), Description("控件背景色（圆角矩形背景，为空则透明）")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("表盘"), DisplayName("表盘底色"), Description("时钟圆盘背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb FaceColor { get; set; } = new(255, 255, 255, 255);
    [Category("表盘"), DisplayName("刻度颜色"), Description("刻度线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TickColor { get; set; } = new(255, 33, 33, 33);
    [Category("表盘"), DisplayName("显示数字"), Description("是否在表盘上显示 1~12 数字")]
    public bool ShowNumerals { get; set; } = true;
    [Category("表盘"), DisplayName("数字颜色"), Description("1~12 数字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb NumeralColor { get; set; } = new(255, 20, 20, 20);
    [Category("内容"), DisplayName("星期颜色"), Description("星期英文缩写文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb WeekdayColor { get; set; } = new(255, 20, 20, 20);
    [Category("内容"), DisplayName("日期颜色"), Description("日期文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb DateColor { get; set; } = new(255, 20, 20, 20);
    [Category("内容"), DisplayName("时间颜色"), Description("时间文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TimeColor { get; set; } = new(255, 20, 20, 20);

    [Category("指针"), DisplayName("时针颜色"), Description("时针颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb HourColor { get; set; } = new(255, 20, 20, 20);
    [Category("指针"), DisplayName("分针颜色"), Description("分针颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb MinuteColor { get; set; } = new(255, 20, 20, 20);
    [Category("指针"), DisplayName("秒针颜色"), Description("秒针颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb SecondColor { get; set; } = new(255, 220, 30, 30);
    [Category("指针"), DisplayName("中心圆点色"), Description("表盘中心圆点颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb CenterColor { get; set; } = new(255, 20, 20, 20);

    [Category("内容"), DisplayName("使用 UTC"), Description("使用世界协调时间（UTC）而非本地时间")]
    public bool UseUtc { get; set; }
    [Category("内容"), DisplayName("显示星期"), Description("在表盘上半部分显示星期英文缩写（Mon..Sun）")]
    public bool ShowWeekday { get; set; } = true;
    [Category("内容"), DisplayName("显示日期"), Description("在表盘下半部分显示日期（yyyy-MM-dd）")]
    public bool ShowDate { get; set; } = true;
    [Category("内容"), DisplayName("显示时间"), Description("在日期下方显示当前时间（HH:mm:ss）")]
    public bool ShowTime { get; set; } = true;

    /// <summary>当前应显示的时刻（设计/运行时共用）。</summary>
    public DateTime GetNow() => UseUtc ? DateTime.UtcNow : DateTime.Now;
}

// ---- 图表类 (M2) ----

public sealed class RealtimeTrendWidget : Widget
{
    [Category("数据"), DisplayName("变量列表"), Description("绑定的PLC变量名列表")]
    public List<string> TagNames { get; set; } = new();
    [Category("数据"), DisplayName("时间窗口"), Description("时间窗口（秒）"),
     WidgetEditor("Numeric", Min = 5, Max = 3600)]
    public int TimeWindowSec { get; set; } = 60;
    [Category("行为"), DisplayName("自动滚动"), Description("是否自动滚动")]
    public bool AutoScroll { get; set; } = true;
    [Category("数据"), DisplayName("Y轴最小"), Description("Y轴最小值"), WidgetEditor("Numeric")]
    public double YMin { get; set; } = double.NaN;
    [Category("数据"), DisplayName("Y轴最大"), Description("Y轴最大值"), WidgetEditor("Numeric")]
    public double YMax { get; set; } = double.NaN;
}

/// <summary>
/// 历史趋势控件：按**固定的起止时刻**从落盘的历史采样里取数绘制，适合班次回看与事件回放。
/// </summary>
/// <remarks>
/// 数据来自运行端的采样落盘（每 5 秒一批），所以它只能看到"运行端当时采集过"的那段时间；
/// 时间范围由属性面板的起止时间决定，运行时不会自动滚动（需要滚动请看实时曲线控件）。
/// </remarks>
public sealed class HistoricalTrendWidget : Widget
{
    [Category("数据"), DisplayName("变量列表"), Description("绑定的PLC变量名列表（写法与其它控件一致，通常是「分组.变量名」）")]
    public List<string> TagNames { get; set; } = new();

    [Category("数据"), DisplayName("起始时间"), Description("历史时间段起点（本地时间，精确到秒）"), WidgetEditor("DateTime")]
    public DateTime From { get; set; } = DateTime.Today;

    [Category("数据"), DisplayName("结束时间"), Description("历史时间段终点（必须晚于起始时间）"), WidgetEditor("DateTime")]
    public DateTime To { get; set; } = DateTime.Today.AddDays(1);

    [Category("行为"), DisplayName("自动缩放"), Description("Y轴按数据自动适应；关闭时固定到下面填写的上下限（未填则 0~100）")]
    public bool AutoScale { get; set; } = true;

    [Category("数据"), DisplayName("Y轴最小"), Description("Y轴下限；留空(NaN)表示按数据自适应"), WidgetEditor("Numeric")]
    public double YMin { get; set; } = double.NaN;

    [Category("数据"), DisplayName("Y轴最大"), Description("Y轴上限；留空(NaN)表示按数据自适应"), WidgetEditor("Numeric")]
    public double YMax { get; set; } = double.NaN;
}

// ---- 数据显示扩展 ----

/// <summary>
/// LED 数字控件：七段数码管风格数值显示，绑定 PLC 变量，可配置段亮/灭颜色。
/// 参照 HZH_Controls LED 控件设计思路独立实现。
/// </summary>
public sealed class LedWidget : DataBoundWidget
{
    public LedWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（数值）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;

    [Category("外观"), DisplayName("位数"), Description("显示位数（整数部分）"), WidgetEditor("Numeric", Min = 1, Max = 12)]
    public int Digits { get; set; } = 4;
    [Category("外观"), DisplayName("小数位"), Description("小数位数（0=仅整数）"), WidgetEditor("Numeric", Min = 0, Max = 6)]
    public int Decimals { get; set; } = 0;
    [Category("外观"), DisplayName("亮段色"), Description("点亮段的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OnColor { get; set; } = new(255, 255, 60, 40);
    [Category("外观"), DisplayName("灭段色"), Description("熄灭段的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OffColor { get; set; } = new(255, 40, 40, 40);
    [Category("外观"), DisplayName("背景色"), Description("数码管背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb BackgroundColor { get; set; } = new(255, 20, 20, 20);
    [Category("外观"), DisplayName("段宽比例"), Description("段宽度占笔画长度的比例（0~1）"), WidgetEditor("Numeric", Min = 0.05, Max = 0.4)]
    public double SegmentRatio { get; set; } = 0.16;
}

/// <summary>
/// 波形图控件：滚动波形曲线，绑定数值变量实时绘制。
/// 参照 HZH_Controls Wave 控件设计思路独立实现。
/// </summary>
public sealed class WaveWidget : DataBoundWidget
{
    public WaveWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（波形数值）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("数据"), DisplayName("最小值"), Description("波形Y轴最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("波形Y轴最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("采样点数"), Description("波形缓存的采样点数量"), WidgetEditor("Numeric", Min = 10, Max = 500)]
    public int SampleCount { get; set; } = 100;
    [Category("数据"), DisplayName("设计期采样"), Description("设计期预览的波形形态"), WidgetEditor("ComboBox", Options = new[] { "Sine:正弦", "Triangle:三角", "Flat:水平" })]
    public string PreviewShape { get; set; } = "Sine";

    [Category("外观"), DisplayName("线条色"), Description("波形曲线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb LineColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("线宽"), Description("波形曲线粗细"), WidgetEditor("Numeric", Min = 0.5, Max = 10, Step = 0.5)]
    public double Thickness { get; set; } = 2;
    [Category("外观"), DisplayName("网格色"), Description("背景网格线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb GridColor { get; set; } = new(255, 230, 230, 230);
    [Category("外观"), DisplayName("显示网格"), Description("是否显示背景网格")]
    public bool ShowGrid { get; set; } = true;
}
