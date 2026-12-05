using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 指示类 ----

public sealed class TextLabelWidget : Widget, IHasFont, IHasMeasurableText
{
    public TextLabelWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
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

    [Category("内容"), DisplayName("文本"), Description("显示文本（文本Key 为空时使用）")]
    public string Text { get; set; } = "Label";
    [Category("多语言"), DisplayName("文本Key"), Description("多语言词条 Key，约定 画面名.控件名.用途（如 MainScreen.BtnStart.Text）；留空则直接显示文本"), WidgetEditor("LangKey")]
    public string? TextKey { get; set; }
    [Category("外观"), DisplayName("字体色"), Description("字体颜色，默认钢蓝色 #2D82D2"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 45, 130, 210);
    [Category("外观"), DisplayName("字号"), Description("字体大小"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 14;
}

public sealed class LampWidget : DataBoundWidget, IHasBorder
{
    public LampWidget()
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

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（位地址，如 M0）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量（从工程变量表读取）或直接地址（直连PLC）"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为\"直接地址\"时生效")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID（不填则使用工程首个设备）"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }
    [Category("外观"), DisplayName("亮色"), Description("点亮时颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OnColor { get; set; } = ColorArgb.Green;
    [Category("外观"), DisplayName("灭色"), Description("熄灭时颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OffColor { get; set; } = new(255, 68, 68, 68);
    [Category("行为"), DisplayName("闪烁"), Description("是否闪烁"), WidgetEditor("CheckBox")]
    public bool Blink { get; set; }
}

public sealed class NumStateLampWidget : DataBoundWidget
{
    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（数值变量，如 D100）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量（从工程变量表读取）或直接地址（直连PLC）"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为\"直接地址\"时生效")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Double）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID（不填则使用工程首个设备）"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }
    [Category("数据"), DisplayName("阈值映射"), Description("阈值-颜色映射列表")]
    public List<(double Min, double Max, ColorArgb Color)> Thresholds { get; set; } = new();
    [Category("外观"), DisplayName("默认色"), Description("默认颜色（未匹配阈值时）"), WidgetEditor("ColorPicker")]
    public ColorArgb DefaultColor { get; set; } = new(255, 204, 204, 204);
}

public sealed class DynamicTextWidget : DataBoundWidget, IHasFont, IHasBorder
{
    public DynamicTextWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
        BackgroundColor = new(255, 255, 255, 255);
        BorderBrush = new(255, 200, 200, 200);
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
    [Category("数据"), DisplayName("格式"), Description("数值格式化字符串（如F2）"),
     WidgetEditor("ComboBox", Options = new[] { "F0", "F1", "F2", "F3", "0.0%", "X" })]
    public string Format { get; set; } = "F1";
    [Category("外观"), DisplayName("字体色"), Description("字体颜色，默认钢蓝色 #2D82D2"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 45, 130, 210);
}
