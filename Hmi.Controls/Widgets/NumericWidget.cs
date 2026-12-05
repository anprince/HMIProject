using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 数值控件（融合显示 + 输入，参考威纶通 EBPro"数值显示 + 输入开关"设计）----

/// <summary>
/// 统一数值控件：默认仅显示（AllowInput=false），开启"允许输入"后可点击弹出数字小键盘写回 PLC。
/// 融合原 NumDisplayWidget（Decimals/Unit/FontColor）与 NumInputWidget（Min/Max/Step/DefaultValue）全部属性。
/// </summary>
public sealed class NumericWidget : DataBoundWidget, IHasBorder, IHasFont, IHasInteraction
{
    public NumericWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Center;
        VerticalAlignment = WidgetVerticalAlignment.Center;
        BackgroundColor = new(255, 255, 255, 255);
        BorderBrush = new(255, 200, 200, 200);
        BorderThickness = 1;
        BorderRadius = 0;
        IsEnabled = true;
        AllowInput = false;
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
    [Category("外观"), Description("字体色，默认钢蓝色 #2D82D2"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 45, 130, 210);

    [Category("通用"), Description("是否启用交互")]
    public bool IsEnabled { get; set; }
    [Category("行为"), DisplayName("允许输入"), Description("允许输入：点击弹出数字小键盘写回PLC；关闭则仅只读显示"), WidgetEditor("Boolean")]
    public bool AllowInput { get; set; }

    [Category("行为"), DisplayName("自定义键盘"), Description("键盘画面 Id；留空使用工程默认键盘，工程默认也为空时使用系统小键盘"),
     WidgetEditor("ScreenSelector")]
    public string KeypadScreenId { get; set; } = "";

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

    [Category("数据"), DisplayName("小数位"), Description("显示小数位数"),
     WidgetEditor("Numeric", Min = 0, Max = 10)]
    public int Decimals { get; set; } = 1;
    [Category("数据"), DisplayName("单位"), Description("显示单位（如℃、mm）（单位Key 为空时使用）")]
    public string Unit { get; set; } = "";
    [Category("多语言"), DisplayName("单位Key"), Description("单位的多语言词条 Key；留空则直接显示单位"), WidgetEditor("LangKey")]
    public string? UnitKey { get; set; }

    [Category("数据"), DisplayName("最小值"), Description("最小值限制"), WidgetEditor("Numeric")]
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("最大值限制"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("行为"), DisplayName("步进"), Description("步进值"), WidgetEditor("Numeric")]
    public double Step { get; set; } = 1;
    [Category("内容"), DisplayName("默认值"), Description("设计时显示的初始数值"), WidgetEditor("Numeric")]
    public double DefaultValue { get; set; } = 0;
}
