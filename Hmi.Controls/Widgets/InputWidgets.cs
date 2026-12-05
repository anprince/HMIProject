using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 输入类 ----

/// <summary>按钮写入模式。</summary>
public enum ButtonWriteMode
{
    /// <summary>点击写 true。</summary>
    SetTrue = 0,
    /// <summary>点击写 false。</summary>
    SetFalse = 1,
    /// <summary>点击读当前值翻转写。</summary>
    Toggle = 2,
    /// <summary>自复位：按下写 true，松开写 false。</summary>
    Momentary = 3,
}

public sealed class ButtonWidget : DataBoundWidget, IHasBorder, IHasInteraction
{
    public ButtonWidget()
    {
        BackgroundColor = null;
        // 默认给按钮一个可见边框，避免 WPF 系统 Button 主题与显式设置
        // 之间出现「有边框/无边框」的不一致。AI 生成与手动添加保持统一。
        BorderBrush = new ColorArgb(255, 150, 150, 150);
        BorderThickness = 1;
        BorderRadius = 0;
        IsEnabled = true;
    }

    // IHasBorder 实现。曾与 BackColor 并存两个"背景色"（RenderBtn 用 BackColor、ApplyCommonStyle
    // 用 BackgroundColor 覆盖），行为取决于设置顺序。现在渲染统一以 BackgroundColor ?? BackColor 为准，
    // 面板只暴露 BackColor 一套；本属性保留以兼容旧工程序列化（JSON 属性名不能变）。
    [Browsable(false)]
    [Category("外观"), Description("控件背景色（已并入按钮背景色，旧工程兼容保留）")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

    [Category("内容"), DisplayName("文本"), Description("按钮显示文本（文本Key 为空时使用）")]
    public string Text { get; set; } = "Button";
    [Category("多语言"), DisplayName("文本Key"), Description("多语言词条 Key，约定 画面名.控件名.用途（如 MainScreen.BtnStart.Text）；留空则直接显示文本"), WidgetEditor("LangKey")]
    public string? TextKey { get; set; }
    [Category("外观"), DisplayName("背景色"), Description("按钮背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BackColor { get; set; } = new(255, 224, 224, 224);
    [Category("外观"), DisplayName("按下色"), Description("按下时的背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb PressColor { get; set; } = new(255, 160, 160, 160);
    [Category("外观"), DisplayName("悬停色"), Description("鼠标悬停时的背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb HoverColor { get; set; } = new(255, 210, 210, 210);
    [Category("外观"), DisplayName("禁用色"), Description("禁用时的背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb DisabledColor { get; set; } = new(255, 240, 240, 240);
    [Category("外观"), DisplayName("渐变背景"), Description("启用垂直渐变背景（背景色→渐变终止色）")]
    public bool UseGradient { get; set; } = false;
    [Category("外观"), DisplayName("渐变终止色"), Description("渐变背景终止颜色（需启用渐变背景）"), WidgetEditor("ColorPicker")]
    public ColorArgb GradientEndColor { get; set; } = ColorArgb.White;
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
    [Category("行为"), DisplayName("写入模式"), Description("按钮点击时的写入方式：写true/写false/切换/自复位")]
    public ButtonWriteMode WriteMode { get; set; } = ButtonWriteMode.SetTrue;
}

public sealed class TextInputWidget : DataBoundWidget, IHasBorder, IHasFont, IHasInteraction
{
    public TextInputWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
        IsEnabled = true;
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
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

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
    [Category("行为"), DisplayName("最大长度"), Description("最大输入字符数"),
     WidgetEditor("Numeric", Min = 1, Max = 1024)]
    public int MaxLength { get; set; } = 32;
    [Category("内容"), DisplayName("默认文本"), Description("设计时显示的初始文本")]
    public string DefaultText { get; set; } = "";
}

public sealed class ToggleSwitchWidget : DataBoundWidget, IHasBorder, IHasInteraction
{
    public ToggleSwitchWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 10;
        IsEnabled = true;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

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
    [Category("内容"), DisplayName("开文字"), Description("打开状态显示文本（开文字Key 为空时使用）")]
    public string OnText { get; set; } = "ON";
    [Category("内容"), DisplayName("关文字"), Description("关闭状态显示文本（关文字Key 为空时使用）")]
    public string OffText { get; set; } = "OFF";
    [Category("多语言"), DisplayName("开文字Key"), Description("打开状态的多语言词条 Key；留空则直接显示开文字"), WidgetEditor("LangKey")]
    public string? OnTextKey { get; set; }
    [Category("多语言"), DisplayName("关文字Key"), Description("关闭状态的多语言词条 Key；留空则直接显示关文字"), WidgetEditor("LangKey")]
    public string? OffTextKey { get; set; }
    [Category("外观"), DisplayName("开背景色"), Description("打开状态的轨道背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb OnColor { get; set; } = new(255, 76, 175, 80);
    [Category("外观"), DisplayName("关背景色"), Description("关闭状态的轨道背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb OffColor { get; set; } = new(255, 189, 189, 189);
    [Category("外观"), DisplayName("滑钮色"), Description("滑动圆钮颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ThumbColor { get; set; } = ColorArgb.White;
}

public sealed class DropdownSelectWidget : DataBoundWidget, IHasBorder, IHasInteraction
{
    public DropdownSelectWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        IsEnabled = true;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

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
    [Category("内容"), DisplayName("下拉选项"), Description("下拉选项列表")]
    public List<string> Options { get; set; } = new();
}

public sealed class SliderWidget : DataBoundWidget, IHasBorder, IHasInteraction
{
    public SliderWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        IsEnabled = true;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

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
    [Category("行为"), DisplayName("步进"), Description("步进值"), WidgetEditor("Numeric")]
    public double Step { get; set; } = 1;
    [Category("外观"), DisplayName("轨道色"), Description("滑动轨道颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TrackColor { get; set; } = new(255, 210, 210, 210);
    [Category("外观"), DisplayName("填充色"), Description("已滑过的填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FillColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("滑钮色"), Description("滑动圆钮颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ThumbColor { get; set; } = ColorArgb.White;
}

public sealed class ScreenKeyboardWidget : Widget, IHasInteraction
{
    public ScreenKeyboardWidget()
    {
        IsEnabled = true;
    }

    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

    [Category("内容"), DisplayName("数字键盘"), Description("是否为纯数字键盘")]
    public bool IsNumeric { get; set; } = true;

    [Category("内容"), DisplayName("默认大写"), Description("全键盘字母默认大写（Shift 切换小写）")]
    public bool UpperCaseDefault { get; set; } = true;
}

public sealed class BitStateSetWidget : DataBoundWidget, IHasBorder, IHasInteraction
{
    public BitStateSetWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        IsEnabled = true;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), Description("圆角半径")]
    public double BorderRadius { get; set; }
    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }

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
    [Category("数据"), DisplayName("目标位"), Description("目标位（0~15）"),
     WidgetEditor("Numeric", Min = 0, Max = 15)]
    public int Bit { get; set; }
    [Category("行为"), DisplayName("写入值"), Description("写入值（0或1）")]
    public object Value { get; set; } = 1;
    [Category("内容"), DisplayName("按钮标签"), Description("按钮显示标签（标签Key 为空时使用）")]
    public string Label { get; set; } = "";
    [Category("多语言"), DisplayName("标签Key"), Description("按钮标签的多语言词条 Key；留空则直接显示标签"), WidgetEditor("LangKey")]
    public string? LabelKey { get; set; }
}
