using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 样式美化类 ----

/// <summary>
/// 进度条控件：支持水平/垂直条形与圆环两种形态，绑定 PLC 数值按 Min/Max 归一化显示填充比例。
/// 参照 HZH_Controls Process 控件设计思路独立实现。
/// </summary>
public sealed class ProgressWidget : DataBoundWidget, IHasBorder, IHasFont
{
    public ProgressWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Center;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    [Category("外观"), DisplayName("背景色"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), DisplayName("边框颜色"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), DisplayName("边框宽度"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("外观"), DisplayName("字体"), Description("字体名称，留空=系统默认")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("数据"), DisplayName("最小值"), Description("进度最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("进度最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;

    [Category("外观"), DisplayName("形态"), Description("Bar=条形 | Ring=圆环")]
    public ProgressShape Shape { get; set; } = ProgressShape.Bar;
    [Category("外观"), DisplayName("垂直"), Description("条形形态下是否垂直（底部向上填充）")]
    public bool Vertical { get; set; } = false;
    [Category("外观"), DisplayName("填充色"), Description("进度填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FillColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("轨道色"), Description("进度轨道（背景槽）颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TrackColor { get; set; } = new(255, 224, 224, 224);
    [Category("外观"), DisplayName("显示数值"), Description("是否在进度上叠加显示百分比数值")]
    public bool ShowText { get; set; } = false;
    [Category("外观"), DisplayName("字号"), Description("百分比文本字号（0=默认14）"), WidgetEditor("Numeric", Min = 8, Max = 128)]
    public double FontSize { get; set; }
    [Category("外观"), DisplayName("字体颜色"), Description("百分比文本颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ForegroundColor { get; set; } = ColorArgb.White;
    [Category("外观"), DisplayName("小数位"), Description("百分比文本小数位数"), WidgetEditor("Numeric", Min = 0, Max = 6)]
    public int Decimals { get; set; } = 0;
}

/// <summary>进度条形态</summary>
public enum ProgressShape { Bar, Ring }

/// <summary>
/// 步骤条控件：工控流程工序展示，按 StepCount 生成序号圆点，CurrentStep 高亮当前工序。
/// 参照 HZH_Controls Step 控件设计思路独立实现。
/// </summary>
public sealed class StepWidget : Widget, IHasBorder, IHasFont
{
    public StepWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Center;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    [Category("外观"), DisplayName("背景色"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), DisplayName("边框颜色"), Description("边框颜色")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), DisplayName("边框宽度"), Description("边框宽度")]
    public double BorderThickness { get; set; }
    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径")]
    public double BorderRadius { get; set; }

    [Category("外观"), DisplayName("字体"), Description("字体名称")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("内容"), DisplayName("步骤数量"), Description("步骤总数"), WidgetEditor("Numeric", Min = 2, Max = 20)]
    public int StepCount { get; set; } = 4;
    [Category("内容"), DisplayName("当前步骤"), Description("当前激活步骤（1~StepCount）"), WidgetEditor("Numeric", Min = 0, Max = 20)]
    public int CurrentStep { get; set; } = 1;
    [Category("内容"), DisplayName("步骤标签"), Description("各步骤显示文本，用 | 分隔，数量不足则显示序号")]
    public string Labels { get; set; } = "";

    [Category("外观"), DisplayName("完成色"), Description("已完成的步骤颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ActiveColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("未完成色"), Description("未完成的步骤颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb InactiveColor { get; set; } = new(255, 200, 200, 200);
    [Category("外观"), DisplayName("字号"), Description("步骤标签字号（0=默认12）"), WidgetEditor("Numeric", Min = 8, Max = 64)]
    public double FontSize { get; set; }
    [Category("外观"), DisplayName("字体颜色"), Description("步骤标签颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ForegroundColor { get; set; } = new(255, 60, 60, 60);
}

/// <summary>
/// 圆角面板/卡片容器：带可选标题栏、圆角、背景渐变的容器，用于组织工控画面区块。
/// 参照 HZH_Controls Panel/UC 卡片设计思路独立实现。
/// </summary>
public sealed class PanelWidget : Widget, IHasBorder, IHasFont
{
    public PanelWidget()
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
    }

    [Category("外观"), DisplayName("背景色"), Description("面板背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }
    [Category("外观"), DisplayName("边框颜色"), Description("边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; }
    [Category("外观"), DisplayName("边框宽度"), Description("边框宽度"), WidgetEditor("Numeric", Min = 0, Max = 20)]
    public double BorderThickness { get; set; }
    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径"), WidgetEditor("Numeric", Min = 0, Max = 100)]
    public double BorderRadius { get; set; }

    [Category("外观"), DisplayName("字体"), Description("标题字体名称")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("标题水平对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("标题垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("内容"), DisplayName("标题"), Description("面板标题文本（标题Key 为空时使用；留空则不显示标题栏）")]
    public string Title { get; set; } = "";
    [Category("多语言"), DisplayName("标题Key"), Description("标题的多语言词条 Key；留空则直接显示标题"), WidgetEditor("LangKey")]
    public string? TitleKey { get; set; }
    [Category("外观"), DisplayName("标题高度"), Description("标题栏高度（0=默认28）"), WidgetEditor("Numeric", Min = 0, Max = 100)]
    public double TitleHeight { get; set; }
    [Category("外观"), DisplayName("标题背景色"), Description("标题栏背景色（留空则用背景色）"), WidgetEditor("ColorPicker")]
    public ColorArgb? TitleBackground { get; set; }
    [Category("外观"), DisplayName("标题字号"), Description("标题字号（0=默认14）"), WidgetEditor("Numeric", Min = 8, Max = 64)]
    public double FontSize { get; set; }
    [Category("外观"), DisplayName("标题颜色"), Description("标题文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ForegroundColor { get; set; } = new(255, 40, 40, 40);
    [Category("外观"), DisplayName("渐变背景"), Description("启用垂直渐变背景（从背景色渐变到渐变终止色）")]
    public bool UseGradient { get; set; } = false;
    [Category("外观"), DisplayName("渐变终止色"), Description("渐变背景的终止颜色（需启用渐变背景）"), WidgetEditor("ColorPicker")]
    public ColorArgb GradientEndColor { get; set; } = ColorArgb.White;
    [Category("外观"), DisplayName("阴影"), Description("是否绘制面板阴影")]
    public bool ShowShadow { get; set; } = false;
}
