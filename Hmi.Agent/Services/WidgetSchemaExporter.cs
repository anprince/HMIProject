using System.Text;
using Hmi.Core;

namespace Hmi.Agent.Services;

/// <summary>Prompt 所需的控件知识导出器（白名单模式，纯静态回退确保零 WPF 依赖）</summary>
/// <remarks>
/// Hmi.Agent 不依赖 Hmi.Controls（WPF 项目）。
/// WidgetSchema 始终通过 BuildStaticFallback() 提供，与 StableWidgetTypes 白名单保持一致。
/// 属性配置以实际 Widget 类定义为准，包含所有 public 属性及其真实默认值。
/// </remarks>
public sealed class WidgetSchemaExporter
{
    /// <summary>
    /// 稳定控件类型白名单（大小写不敏感）。
    /// 只有经过测试、渲染完整的控件才会导出给 LLM。
    /// </summary>
    private static readonly HashSet<string> StableWidgetTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── 基础图元 (9) ──
        "Line", "Rectangle", "Ellipse", "Image",
        "Polyline", "Polygon", "Arc",
        "Table", "GroupContainer",
        // ── 指示类 (7) ──
        "TextLabel", "Lamp", "NumStateLamp", "DynamicText",
        "ScrollLabel", "StateImage",
        // ── 输入类 (7) ──
        "Button", "Numeric", "TextInput", "ToggleSwitch",
        "Slider", "DropdownSelect", "BitStateSet",
        // ── 数据显示 (2) ──
        "BarGraph", "Clock", "Gauge",
        // ── 液位 (1) ──
        "LiquidLevel",
        // ── 系统 (1) ──
        "ScreenJump",
        // ── 图表 (3) ──（实时趋势 / 历史趋势 / 饼图均已落地）
        "RealtimeTrend", "HistoricalTrend", "PieChart",

        // TODO: 后续修好后逐步解锁：
        // "ScreenKeyboard",
        // "AlarmDisplay", "AlarmBar", "EventDisplay",
        // "SoundPlayer", "VideoPlayer", "WebBrowser", "UserLogin", "RecipeCall"
    };

    /// <summary>构建"可用控件类型及其属性"章节（仅导出白名单内的稳定控件）</summary>
    public string BuildWidgetSchemaSection()
    {
        // 始终使用静态回退，确保 Hmi.Agent 不依赖 Hmi.Controls (WPF)
        return BuildStaticFallback();
    }

    /// <summary>获取白名单中稳定控件的数量</summary>
    public int StableWidgetCount => StableWidgetTypes.Count;

    /// <summary>检查控件类型是否在白名单中</summary>
    public bool IsStableType(string widgetType) => StableWidgetTypes.Contains(widgetType);

    /// <summary>静态回退：白名单内稳定控件的完整属性描述</summary>
    private static string BuildStaticFallback()
    {
        return @"
### 直线 (type=""Line"")
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Color | 线条颜色 | 颜色(#RRGGBB) | #000000 |
| Thickness | 线条粗细（像素） | double | 2 |

### 矩形 (type=""Rectangle"")
基础装饰控件，实现 IHasBorder 接口（支持边框和圆角）。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| BackgroundColor | 填充颜色 | 颜色(#RRGGBB) | #CCCCCC |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | #000000 |
| BorderThickness | 边框宽度（像素） | double | 1 |
| BorderRadius | 圆角半径（像素，0=直角） | double | 0 |

### 椭圆 (type=""Ellipse"")
继承自 Rectangle，属性完全相同。通常用于圆形指示灯背景。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| BackgroundColor | 填充颜色 | 颜色(#RRGGBB) | #CCCCCC |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | #000000 |
| BorderThickness | 边框宽度（像素） | double | 1 |
| BorderRadius | 圆角半径 | double | 0 |

### 图片 (type=""Image"")
支持文件图片和 Font Awesome 字体图标两种模式，实现 IHasBorder。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素，0=无边框） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |
| SourceType | 图片来源：File=文件路径 / Icon=字体图标 | enum | File |
| Source | 图片文件路径（SourceType=File时生效） | string | "" |
| Stretch | 伸缩模式：None/Fill/Uniform/UniformToFill | enum | Uniform |
| IconGlyph | FA图标名或Unicode码点，如""Play""或""\\uf04b""（SourceType=Icon时） | string | "" |
| IconColor | 图标前景色（SourceType=Icon时） | 颜色(#RRGGBB) | #333333 |
| IconFont | 图标字体样式：Solid/Regular/Brands（SourceType=Icon时） | enum | Solid |

### 文本标签 (type=""TextLabel"")
静态文本显示，实现 IHasFont 接口，用于标题、标签、说明文字。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Text | 显示文本 | string | Label |
| FontColor | 字体颜色 | 颜色(#RRGGBB) | #2D82D2 |
| FontSize | 字体大小 | double | 14 |
| FontFamily | 字体名称（留空=系统默认） | string | 系统默认 |
| FontWeight | 字体粗细：Normal/Bold | enum | Normal |
| FontStyle | 字体样式：Normal/Italic | enum | Normal |
| TextAlignment | 水平对齐：Left/Center/Right | enum | Left |
| VerticalAlignment | 垂直对齐：Top/Center/Bottom | enum | Center |

### 指示灯 (type=""Lamp"")
位状态指示灯，根据绑定的 Bool 变量显示亮/灭颜色，支持闪烁效果。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名（位地址，如 M0） | string | "" |
| DataSource | 数据来源：Variable=变量 / DirectAddress=直接地址 | enum | Variable |
| DirectAddress | 直接PLC地址（如 D100），DataSource=DirectAddress时生效 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| OnColor | 点亮时颜色 | 颜色(#RRGGBB) | #4CAF50 |
| OffColor | 熄灭时颜色 | 颜色(#RRGGBB) | #444444 |
| Blink | 是否闪烁 | bool | false |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 多状态灯 (type=""NumStateLamp"")
根据数值变量的范围显示不同颜色，用于多状态指示（如温度范围）。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名（数值变量，如 D100） | string | "" |
| DataSource | 数据来源：Variable=变量 / DirectAddress=直接地址 | enum | Variable |
| DirectAddress | 直接PLC地址（如 D100） | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Double |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Thresholds | 阈值-颜色映射列表 [{Min, Max, Color}] | array | [] |
| DefaultColor | 未匹配阈值时的默认颜色 | 颜色(#RRGGBB) | #CCCCCC |

### 动态文本 (type=""DynamicText"")
将 PLC 变量值按格式化为字符串显示，实现 IHasFont。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源：Variable=变量 / DirectAddress=直接地址 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Format | 数值格式化字符串（F0/F1/F2/F3/0.0%/X） | string | F1 |
| FontColor | 字体颜色 | 颜色(#RRGGBB) | #2D82D2 |
| FontFamily | 字体名称（留空=系统默认） | string | 系统默认 |
| FontWeight | 字体粗细：Normal/Bold | enum | Normal |
| FontStyle | 字体样式：Normal/Italic | enum | Normal |
| TextAlignment | 水平对齐：Left/Center/Right | enum | Left |
| VerticalAlignment | 垂直对齐：Top/Center/Bottom | enum | Center |

### 滚动标签 (type=""ScrollLabel"")
文本或 PLC 变量值的水平滚动显示，常用于底部报警条或通知栏。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Text | 滚动标签内容（静态文本或预留，运行时从变量更新） | string | "" |
| Speed | 滚动速度（1~10，越大越快） | int | 2 |
| FontColor | 字体颜色 | 颜色(#RRGGBB) | #2D82D2 |
| FontFamily | 字体名称 | string | 系统默认 |
| FontWeight | 字体粗细：Normal/Bold | enum | Normal |
| FontStyle | 字体样式：Normal/Italic | enum | Normal |
| TextAlignment | 水平对齐 | enum | Left |
| VerticalAlignment | 垂直对齐 | enum | Center |
| TagName | 绑定的PLC变量名（用于显示动态值） | string | "" |

### 状态图片 (type=""StateImage"")
继承 Image 全部属性，额外根据整数变量值切换显示不同图片。
**继承自 Image 的属性：** SourceType/Source/Stretch/IconGlyph/IconColor/IconFont/BackgroundColor/BorderBrush/BorderThickness/BorderRadius
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名（整数变量，如 D100） | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| States | 状态值-图片路径映射列表 [{Value, Image}] | array | [] |

### 按钮 (type=""Button"")
操作按钮，按下时写入指定值到 PLC 变量，实现 IHasBorder + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Text | 按钮显示文本 | string | Button |
| BackColor | 按钮背景颜色 | 颜色(#RRGGBB) | #E0E0E0 |
| PressColor | 按下时背景颜色 | 颜色(#RRGGBB) | #A0A0A0 |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | #969696 |
| BorderThickness | 边框宽度（像素） | double | 1 |
| BorderRadius | 圆角半径（像素） | double | 0 |
| IsEnabled | 是否启用交互 | bool | true |
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源：Variable=变量 / DirectAddress=直接地址 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| WriteMode | 按钮写入模式：SetTrue=写true / SetFalse=写false / Toggle=切换 / Momentary=自复位 | enum | SetTrue |

### 数值控件 (type=""Numeric"")
统一数值控件，默认只读显示，开启 AllowInput 后点击弹出数字小键盘写回 PLC（参考威纶通 EBPro）。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Decimals | 显示小数位数 | int | 1 |
| Unit | 显示单位（如 ℃、mm、rpm） | string | "" |
| FontColor | 字体颜色 | 颜色(#RRGGBB) | #2D82D2 |
| Min | 最小值限制 | double | 0 |
| Max | 最大值限制 | double | 100 |
| Step | 步进值 | double | 1 |
| DefaultValue | 设计时显示的初始数值 | double | 0 |
| AllowInput | 是否允许输入（开启后点击弹数字键盘） | bool | false |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |
| FontFamily | 字体名称 | string | 系统默认 |
| FontWeight | 字体粗细 | enum | Normal |
| FontStyle | 字体样式 | enum | Normal |
| TextAlignment | 水平对齐 | enum | Center |
| VerticalAlignment | 垂直对齐 | enum | Center |

### 文本输入 (type=""TextInput"")
字符串输入框，支持最大长度限制，实现 IHasBorder + IHasFont + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| MaxLength | 最大输入字符数 | int | 32 |
| DefaultText | 设计时显示的初始文本 | string | "" |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |
| FontFamily | 字体名称 | string | 系统默认 |
| FontWeight | 字体粗细 | enum | Normal |
| FontStyle | 字体样式 | enum | Normal |
| TextAlignment | 水平对齐 | enum | Left |
| VerticalAlignment | 垂直对齐 | enum | Center |

### 拨动开关 (type=""ToggleSwitch"")
ON/OFF 拨动开关，实现 IHasBorder + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| OnText | 打开状态显示文本 | string | ON |
| OffText | 关闭状态显示文本 | string | OFF |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 10 |

### 滑块 (type=""Slider"")
数值调节滑块，支持最小值/最大值/步进，实现 IHasBorder + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Min | 最小值 | double | 0 |
| Max | 最大值 | double | 100 |
| Step | 步进值 | double | 1 |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 下拉选择 (type=""DropdownSelect"")
下拉列表选择，将选中项的索引写入 PLC 变量，实现 IHasBorder + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Options | 下拉选项列表 | string[] | [] |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 位状态设置 (type=""BitStateSet"")
按位操作控件，设置/清除 PLC 字变量的特定位，实现 IHasBorder + IHasInteraction。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Bit | 目标位（0~15） | int | 0 |
| Value | 要写入的位值（0或1） | any | 1 |
| Label | 按钮显示标签 | string | "" |
| IsEnabled | 是否启用交互 | bool | true |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 柱状图 (type=""BarGraph"")
PLC 变量值的条形图可视化，支持水平/垂直方向，实现 IHasBorder。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Min | 最小值 | double | 0 |
| Max | 最大值 | double | 100 |
| FillColor | 填充颜色 | 颜色(#RRGGBB) | #2196F3 |
| Vertical | 是否垂直显示（true=垂直柱状/false=水平柱状） | bool | false |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 时钟 (type=""Clock"")
时间显示控件，支持系统时间和 PLC 变量计时/倒计时模式，实现 IHasFont。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Mode | 运行模式：System=系统时间 / TagElapsed=变量计时 / TagCountdown=变量倒计时 | enum | System |
| ShowDate | 是否同时显示日期（仅 System 模式） | bool | false |
| TimeFormat | 时间格式：HHMMSS=24h带秒 / HHMM=24h不带秒 / HHMMSS12=12h带秒 / HHMM12=12h不带秒 | enum | HHMMSS |
| DateFormat | 日期格式：YMD=年-月-日 / MDY=月/日/年 / DMY=日/月/年 | enum | YMD |
| FontSize | 字体大小 | double | 系统默认 |
| ForegroundColor | 文字颜色 | 颜色(#RRGGBB) | #2D82D2 |
| BlinkColon | 冒号每秒交替显示（电子钟效果） | bool | false |
| IsUtcTime | 使用 UTC 时间（仅 System 模式） | bool | false |
| FontFamily | 字体名称，推荐 Consolas 等宽字体 | string | 系统默认 |
| FontWeight | 字体粗细 | enum | Normal |
| FontStyle | 字体样式 | enum | Normal |
| TextAlignment | 水平对齐 | enum | Center |
| VerticalAlignment | 垂直对齐 | enum | Center |

### 指针仪表 (type=""Gauge"")
半圆/3-4圆指针仪表：刻度带 + 主次刻度与数字 + 指针 + 中央数值/单位/标题，从 PLC 读取数值并显示为指针角度，实现 IHasBorder。
两套报警机制相互独立、可叠加：Alarm 阈值让指针与中央数值变色，Warning 区段让刻度带上对应区间高亮。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Min | 量程最小值 | double | 0 |
| Max | 量程最大值 | double | 100 |
| Value | 设计期预览值（运行时由绑定变量覆盖） | double | 0 |
| ArcAngle | 表盘弧度 | enum(Half/ThreeQuarter) | Half |
| ScaleColor | 刻度线与刻度数字颜色 | 颜色(#RRGGBB) | #5A5A5A |
| ScaleFontSize | 刻度数字字号（0=自动） | double | 0 |
| ArcThickness | 外圈刻度带弧线粗细（0=自动） | double | 0 |
| NeedleColor | 指针颜色 | 颜色(#RRGGBB) | #DC2828 |
| ShowProgressArc | 是否绘制最小值到当前值的进度弧 | bool | false |
| ProgressColor | 进度弧颜色 | 颜色(#RRGGBB) | #2196F3 |
| ShowValue | 是否显示中央数值 | bool | true |
| Unit | 单位文本（如 km/h、℃、MPa） | string | "" |
| DecimalPlaces | 数值小数位数（0=仅整数） | int | 1 |
| ValueFontSize | 中央数值字号（0=自动） | double | 0 |
| ValueColor | 中央数值颜色 | 颜色(#RRGGBB) | #282828 |
| CenterTitle | 底部标题文本（留空不显示） | string | "" |
| TitleFontSize | 底部标题字号（0=自动） | double | 0 |
| TitleColor | 底部标题与单位颜色 | 颜色(#RRGGBB) | #6E6E6E |
| AlarmHigh | 高报警值（高于此值指针与数值变高报警色） | double? | null |
| AlarmLow | 低报警值（低于此值指针与数值变低报警色） | double? | null |
| AlarmHighColor | 高报警色 | 颜色(#RRGGBB) | #C80000 |
| AlarmLowColor | 低报警色 | 颜色(#RRGGBB) | #0078C8 |
| WarningStart | 刻度带报警区段起始值（与结束值同时设置才生效） | double? | null |
| WarningEnd | 刻度带报警区段结束值（与起始值同时设置才生效） | double? | null |
| WarningColor | 报警区段高亮色 | 颜色(#RRGGBB) | #DC0000 |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 液位图 (type=""LiquidLevel"")
液位/容器填充图，从 PLC 读取数值并显示为填充高度，实现 IHasBorder。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagName | 绑定的PLC变量名 | string | "" |
| DataSource | 数据来源 | enum | Variable |
| DirectAddress | 直接PLC地址 | string | null |
| DirectDataType | 直接地址模式下的数据类型 | enum | Int16 |
| DirectDeviceId | 直接地址模式下的目标设备ID | string | null |
| Min | 最小值 | double | 0 |
| Max | 最大值 | double | 100 |
| FillColor | 填充颜色 | 颜色(#RRGGBB) | #2196F3 |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 画面跳转 (type=""ScreenJump"")
点击跳转到指定画面的导航按钮，实现 IHasBorder。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Label | 按钮显示文本 | string | >> |
| TargetScreenId | 目标画面ID | string | "" |
| BackgroundColor | 控件背景色 | 颜色(#RRGGBB) | 透明 |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | 透明 |
| BorderThickness | 边框宽度（像素） | double | 0 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 折线 (type=""Polyline"")
多段折线图形。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Color | 线条颜色 | 颜色(#RRGGBB) | #000000 |
| Thickness | 线条粗细（像素） | double | 1 |
| Points | 顶点坐标列表 [{X, Y}] | PointD[] | W形4点 |
| SegmentCount | 自动生成N段等分折线的顶点数（0=手动模式） | int | 4 |

### 多边形 (type=""Polygon"")
闭合多边形图形，可用于绘制箭头、星形等。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| FillColor | 填充颜色 | 颜色(#RRGGBB) | #CCCCCC |
| BorderColor | 边框颜色 | 颜色(#RRGGBB) | #000000 |
| Thickness | 边框粗细（像素） | double | 1 |
| Points | 顶点坐标列表 [{X, Y}] | PointD[] | 五边形5点 |
| SegmentCount | 自动生成正N边形的顶点数（0=手动模式） | int | 5 |

### 圆弧 (type=""Arc"")
圆弧/扇形图形，可用于仪表盘背景或装饰。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Color | 线条颜色 | 颜色(#RRGGBB) | #000000 |
| Thickness | 线条粗细（像素） | double | 1 |
| StartAngle | 起始角度（度） | double | 0 |
| SweepAngle | 扫过角度（度） | double | 90 |

### 组容器 (type=""GroupContainer"")
将多个子控件组合为一个整体，方便整体移动和管理。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Children | 子控件列表（数组中每个元素都是完整的 widget 对象） | Widget[] | [] |

### 表格 (type=""Table"")
静态表格控件，用于显示结构化数据，实现 IHasBorder。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Rows | 表格行数（不含表头） | int | 3 |
| Columns | 表格列数 | int | 3 |
| ShowHeader | 是否显示表头行 | bool | true |
| HeaderBackground | 表头行背景颜色 | 颜色(#RRGGBB) | #4472C4 |
| HeaderForeground | 表头行文字颜色 | 颜色(#RRGGBB) | #FFFFFF |
| GridLineColor | 网格线颜色 | 颜色(#RRGGBB) | #C8C8C8 |
| GridLineThickness | 网格线粗细（像素） | double | 1 |
| AlternatingColor | 交替行背景色（斑马纹） | 颜色(#RRGGBB) | #F5F5FA |
| FontColor | 文字颜色 | 颜色(#RRGGBB) | #333333 |
| FontSize | 文字大小 | double | 14 |
| CellPadding | 单元格内边距（像素） | double | 4 |
| RowHeights | 每行高度列表（像素，0=自动等分） | double[] | [] |
| ColumnWidths | 每列宽度列表（像素，0=自动等分） | double[] | [] |
| DefaultRowHeight | 未指定行的默认高度（0=自动） | double | 0 |
| DefaultColumnWidth | 未指定列的默认宽度（0=自动） | double | 0 |
| HeaderHeight | 表头行高度（0=使用默认行高） | double | 0 |
| HeaderTexts | 表头各列标题文本 | string[] | [] |
| CellTexts | 单元格文本（行优先存储） | string[] | [] |
| BackgroundColor | 表格背景颜色 | 颜色(#RRGGBB) | #FFFFFF |
| BorderBrush | 边框颜色 | 颜色(#RRGGBB) | #C8C8C8 |
| BorderThickness | 边框宽度（像素） | double | 1 |
| BorderRadius | 圆角半径（像素） | double | 0 |

### 实时趋势 (type=""RealtimeTrend"")
实时曲线图：绑定一个或多个变量，运行时按时间窗口滚动显示（数据来自运行端趋势缓冲，每个变量最多 3600 点）。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagNames | 绑定的变量名列表（可多个，同屏多曲线）。写法必须与其它控件一致，通常是「分组.变量名」，如 数值.Speed | string[] | [] |
| TimeWindowSec | 时间窗口（秒，5-3600） | int | 60 |
| AutoScroll | 是否自动滚动（关闭后时间轴冻结，便于读数） | bool | true |
| YMin | Y轴最小值（不填=自动适应） | double | NaN |
| YMax | Y轴最大值（不填=自动适应） | double | NaN |

### 历史趋势 (type=""HistoricalTrend"")
按**固定起止时间**回看落盘的历史采样（运行端每 5 秒落一批），适合班次回看与事件回放；只读展示，不支持缩放/游标。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| TagNames | 绑定的变量名列表（可多个，同屏多曲线）。写法通常是「分组.变量名」 | string[] | [] |
| From | 起始时间（本地时间，格式 yyyy-MM-dd HH:mm:ss） | 时间 | 今天 00:00:00 |
| To | 结束时间（本地时间，必须晚于 From） | 时间 | 明天 00:00:00 |
| AutoScale | Y轴按数据自动适应；关闭时固定到 YMin/YMax（未填则 0~100） | bool | true |
| YMin | Y轴最小值（不填=自适应） | double | NaN |
| YMax | Y轴最大值（不填=自适应） | double | NaN |

### 饼图 (type=""PieChart"")
每个扇区可绑一个变量取当前值显示占比；不绑变量的扇区用静态值。可在属性面板编辑扇区列表（标签/变量/静态值/颜色）。
| 属性名 | 说明 | 类型 | 默认值 |
|--------|------|------|--------|
| Slices | 扇区列表，每项含 Label(标签) / TagName(变量，留空用静态值) / Value(静态值) / Color(颜色，留空用调色板) | 对象数组 | [] |
| ShowPercent | 扇区上标注占比与数值（图例同时显示数值） | bool | true |
| ShowLegend | 右侧显示「颜色 + 标签 + 数值」图例 | bool | true |
| SortByValue | 按数值从大到小排序扇区 | bool | true |
";
    }
}
