using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>自定义数字键盘上的功能键动作。</summary>
public enum FunctionKeyAction
{
    /// <summary>数字键：取 <see cref="FunctionKeyWidget.Value"/>（"0"-"9"）。</summary>
    Digit = 0,
    Dot = 1,
    Sign = 2,
    Backspace = 3,
    Clear = 4,
    CaretLeft = 5,
    CaretRight = 6,
    Commit = 7,
    Cancel = 8,
}

/// <summary>
/// 自定义数字键盘的按键元件（纯数据）。运行时由 <c>ScreenKeypadSurface</c> 接 Click，
/// 映射为 <c>KeypadCommand</c> 交给当前小键盘会话；不写 PLC、不执行脚本。
/// </summary>
public sealed class FunctionKeyWidget : Widget, IHasBorder, IHasInteraction
{
    public FunctionKeyWidget()
    {
        BackgroundColor = new ColorArgb(255, 224, 224, 224);
        BorderBrush = new ColorArgb(255, 150, 150, 150);
        BorderThickness = 1;
        BorderRadius = 0;
        FontSize = 22;
        FontColor = new ColorArgb(255, 45, 45, 45);
        IsEnabled = true;
        Label = "Key";
        Value = "0";
    }

    [Category("内容"), DisplayName("按键动作"), Description("点击后执行的键盘动作；数字键取“数字值”")]
    public FunctionKeyAction Action { get; set; }

    [Category("内容"), DisplayName("数字值"), Description("Action=Digit 时输入的数字（0-9）")]
    public string Value { get; set; } = "0";

    [Category("内容"), DisplayName("按键文字"), Description("按键显示文字（文字Key 为空时使用）")]
    public string Label { get; set; } = "Key";

    [Category("多语言"), DisplayName("按键文字Key"), Description("按键文字的多语言词条 Key；留空直接显示文字"),
     WidgetEditor("LangKey")]
    public string? LabelKey { get; set; }

    [Category("外观"), DisplayName("字号"), Description("按键文字字号"),
     WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 22;

    [Category("外观"), DisplayName("字体色"), Description("按键文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 45, 45, 45);

    [Category("外观"), DisplayName("背景色"), Description("按键背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), DisplayName("边框色"), Description("按键边框色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; }

    [Category("外观"), DisplayName("边框宽度"), Description("按键边框宽度")]
    public double BorderThickness { get; set; }

    [Category("外观"), DisplayName("圆角半径"), Description("按键圆角半径")]
    public double BorderRadius { get; set; }

    [Category("通用"), DisplayName("启用"), Description("禁用后点击不生效")]
    public bool IsEnabled { get; set; }
}

/// <summary>
/// 自定义数字键盘的输入显示元件（纯数据）。运行时由 <c>ScreenKeypadSurface</c>
/// 把当前输入缓冲写入渲染出的 TextBlock；设计态显示 <see cref="Placeholder"/>。
/// </summary>
public sealed class KeypadDisplayWidget : Widget, IHasBorder, IHasFont
{
    public KeypadDisplayWidget()
    {
        Placeholder = "0";
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Right;
        VerticalAlignment = WidgetVerticalAlignment.Center;
        FontSize = 26;
        FontColor = new ColorArgb(255, 255, 255, 255);
        BackgroundColor = new ColorArgb(255, 51, 51, 51);
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 4;
    }

    [Category("内容"), DisplayName("占位文本"), Description("设计态显示的示例文本")]
    public string Placeholder { get; set; } = "0";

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

    [Category("外观"), DisplayName("字号"), Description("输入文本字号"),
     WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double FontSize { get; set; } = 26;

    [Category("外观"), DisplayName("字体色"), Description("输入文本颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 255, 255, 255);

    [Category("外观"), DisplayName("背景色"), Description("显示区背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), DisplayName("边框色"), Description("显示区边框色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; }

    [Category("外观"), DisplayName("边框宽度"), Description("显示区边框宽度")]
    public double BorderThickness { get; set; }

    [Category("外观"), DisplayName("圆角半径"), Description("显示区圆角半径")]
    public double BorderRadius { get; set; }
}
