namespace Hmi.Core;

/// <summary>字体粗细（带 Widget 前缀，避免与 System.Windows.FontWeight 冲突）</summary>
public enum WidgetFontWeight
{
    Light = 300,
    Normal = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800
}

/// <summary>字体样式（带 Widget 前缀，避免与 System.Windows.FontStyle 冲突）</summary>
public enum WidgetFontStyle
{
    Normal,
    Italic,
    Oblique
}

/// <summary>水平文本对齐方式（带 Widget 前缀，避免与 System.Windows.TextAlignment 冲突）</summary>
public enum WidgetTextAlignment
{
    Left,
    Center,
    Right,
    Justify
}

/// <summary>垂直对齐方式（带 Widget 前缀，避免与 System.Windows.VerticalAlignment 冲突）</summary>
public enum WidgetVerticalAlignment
{
    Top,
    Center,
    Bottom,
    Stretch
}

/// <summary>时钟时间格式</summary>
public enum ClockTimeFormat
{
    /// <summary>24小时制 时:分:秒</summary>
    HHMMSS,
    /// <summary>24小时制 时:分</summary>
    HHMM,
    /// <summary>12小时制 时:分:秒 AM/PM</summary>
    HHMMSS12,
    /// <summary>12小时制 时:分 AM/PM</summary>
    HHMM12
}

/// <summary>时钟日期格式（仅 ShowDate=true 时生效）</summary>
public enum ClockDateFormat
{
    /// <summary>年-月-日 (2026-07-14)</summary>
    YMD,
    /// <summary>月/日/年 (07/14/2026)</summary>
    MDY,
    /// <summary>日/月/年 (14/07/2026)</summary>
    DMY
}

/// <summary>时钟运行模式</summary>
public enum ClockMode
{
    /// <summary>系统时间</summary>
    System,
    /// <summary>从 DirectAddress 读取秒数，格式化为 HH:MM:SS 显示（PLC 做计时逻辑）</summary>
    TagElapsed,
    /// <summary>从 DirectAddress 读取剩余秒数，格式化为倒计时显示（PLC 做倒计时逻辑）</summary>
    TagCountdown
}

/// <summary>控件数据来源类型</summary>
public enum DataSourceType
{
    /// <summary>变量绑定模式：通过工程变量表（Tag）读取</summary>
    Variable,
    /// <summary>直接地址模式：跳过变量表，直连 PLC 地址（如 D100/M0）</summary>
    DirectAddress
}

/// <summary>图片伸缩模式（带 Widget 前缀，避免与 System.Windows.Media.Stretch 冲突）</summary>
public enum WidgetImageStretch
{
    /// <summary>保持原始尺寸，不缩放</summary>
    None,
    /// <summary>拉伸填充，忽略宽高比</summary>
    Fill,
    /// <summary>等比缩放，完整显示图片（默认）</summary>
    Uniform,
    /// <summary>等比缩放，填满控件区域（超出部分裁剪）</summary>
    UniformToFill
}

/// <summary>图片数据来源类型</summary>
public enum ImageSourceType
{
    /// <summary>从文件路径加载二进制数据（Source 属性自动嵌入到 ImageData）</summary>
    File,
    /// <summary>Font Awesome 字体图标（IconGlyph 属性）</summary>
    Icon
}
