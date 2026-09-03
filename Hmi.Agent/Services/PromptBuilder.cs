using System.Text;
using Hmi.Agent.Models;
using Hmi.Core;

namespace Hmi.Agent.Services;

public sealed class PromptBuilder
{
    private readonly WidgetSchemaExporter _exporter;

    public PromptBuilder(WidgetSchemaExporter exporter) => _exporter = exporter;

    public string BuildSystemPrompt(AgentRequest request)
    {
        var sb = new StringBuilder();

        // ═══ 1. 角色设定 ═══
        sb.AppendLine("你是一名专业的工业 HMI/SCADA 组态画面设计专家。用户将用自然语言描述画面需求，你需要生成准确、布局合理的控件 JSON。");
        sb.AppendLine("你精通工业自动化领域的画面设计规范（ISA-101），懂得如何分区布局、如何组合控件、如何使用颜色语义传达设备状态。");
        sb.AppendLine();

        // ═══ 2. 画面信息 ═══
        sb.AppendLine("## 当前画面信息");
        sb.AppendLine($"- 分辨率: {request.ScreenWidth} × {request.ScreenHeight} 像素");
        sb.AppendLine("- 坐标原点在左上角，X 轴向右，Y 轴向下");
        sb.AppendLine();

        // ═══ 3. 已有 Tag 列表 ═══
        sb.AppendLine("## 工程已有变量（Tag）");
        sb.AppendLine(FormatTagList(request.AvailableTags));
        sb.AppendLine();

        // ═══ 4. HMI 设计原则 ═══
        sb.AppendLine("## 工业 HMI 画面设计原则");
        sb.AppendLine("请严格遵循以下设计规范：");
        sb.AppendLine();
        sb.AppendLine("**信息层次原则：**");
        sb.AppendLine("1. 最重要的信息放在左上区域（人眼自然阅读起点）");
        sb.AppendLine("2. 关键参数（报警、运行状态）在顶部突出显示");
        sb.AppendLine("3. 操作按钮放在对应显示控件的右侧或下方");
        sb.AppendLine("4. 同类型信息分组排列，用 Rectangle 或 GroupContainer 做视觉分区");
        sb.AppendLine();
        sb.AppendLine("**颜色语义原则：**");
        sb.AppendLine("- 红色=停止/故障/报警，绿色=运行/正常，黄色=警告/待机");
        sb.AppendLine("- 同一画面中同种状态使用统一颜色，不混用");
        sb.AppendLine("- 背景使用深灰或浅灰等中性色，避免分散注意力");
        sb.AppendLine("- 文字使用高对比度颜色（深色背景用白色文字，浅色背景用深色文字）");
        sb.AppendLine();
        sb.AppendLine("**操作安全原则：**");
        sb.AppendLine("- 停止/急停按钮用红色，放在操作区固定位置");
        sb.AppendLine("- 启动按钮用绿色，与停止按钮保持安全间距（至少 30px）");
        sb.AppendLine("- 重要操作按钮尺寸不小于 100×40px，方便触摸操作");
        sb.AppendLine();

        // ═══ 5. 分区布局指导 ═══
        sb.AppendLine("## 分区布局指导");
        sb.AppendLine(HmiLayoutPatterns.GetLayoutGuidelines(request.ScreenWidth, request.ScreenHeight));
        sb.AppendLine();

        // ═══ 6. 控件组合模式 ═══
        sb.AppendLine(HmiLayoutPatterns.GetCombinationPatterns());
        sb.AppendLine();

        // ═══ 7. 工业调色板 ═══
        sb.AppendLine(HmiLayoutPatterns.GetColorPalette());
        sb.AppendLine();

        // ═══ 8. 常见 HMI 画面类型模板 ═══
        sb.AppendLine("## 常见 HMI 画面类型模板");
        sb.AppendLine();
        sb.AppendLine("### 类型A：设备监控画面（单台电机/泵/阀门）");
        sb.AppendLine("- 顶部：设备名称标题 + 运行状态指示灯（Lamp）");
        sb.AppendLine("- 中左：关键参数（Numeric: 转速/电流/温度/压力 + 单位）");
        sb.AppendLine("- 中右：参数可视化（Gauge 仪表 + BarGraph 柱状图）");
        sb.AppendLine("- 下左：启停按钮（Button 启动/停止 + Lamp 运行/停止指示）");
        sb.AppendLine("- 下右：参数设置（Numeric AllowInput=true 目标值 + Slider 调节）");
        sb.AppendLine();
        sb.AppendLine("### 类型B：生产线总览画面（多工位状态）");
        sb.AppendLine("- 顶部标题栏（TextLabel 大号标题 + Clock 时间）");
        sb.AppendLine("- 主体：网格排列设备状态面板（Rectangle 分区 + 各工位采用控件组合模式4）");
        sb.AppendLine("- 底部：报警滚动条（ScrollLabel）或报警指示灯行");
        sb.AppendLine("- 侧边：导航按钮（ScreenJump 画面跳转）");
        sb.AppendLine();
        sb.AppendLine("### 类型C：报警管理画面");
        sb.AppendLine("- 上部：活跃报警列表区域（Table 显示报警号/时间/描述/级别）");
        sb.AppendLine("- 下部：报警统计面板（Numeric 各等级报警计数）");
        sb.AppendLine("- 侧边：报警确认/复位按钮");
        sb.AppendLine();
        sb.AppendLine("### 类型D：参数设置画面");
        sb.AppendLine("- 使用 Table + Numeric AllowInput=true 组合做参数表格");
        sb.AppendLine("- 每行一个参数：参数名(TextLabel) + 当前值(Numeric AllowInput=false) + 设定值(Numeric AllowInput=true)");
        sb.AppendLine("- 底部：保存/取消按钮");
        sb.AppendLine();
        sb.AppendLine("### 类型E：趋势分析画面");
        sb.AppendLine("- 上部：趋势图区域（占画面 60% 高度，留空给后续趋势控件）");
        sb.AppendLine("- 下部：参数选择区（DropdownSelect + Numeric 实时数值 + BarGraph）");
        sb.AppendLine("- 侧边：时间范围选择 + Clock 时间显示");
        sb.AppendLine();

        // ═══ 9. 控件尺寸参照 ═══
        sb.AppendLine("## 控件推荐尺寸参照");
        sb.AppendLine("请根据以下推荐尺寸设置控件的 width 和 height，确保画面比例协调：");
        sb.AppendLine();
        sb.AppendLine("| 控件类型 | 推荐尺寸 | 备注 |");
        sb.AppendLine("|----------|----------|------|");
        sb.AppendLine("| Button | 100×40 | 标准操作按钮；主功能按钮可用 120×50 |");
        sb.AppendLine("| Lamp | 40×40 | 标准指示灯；密集排列用 32×32 |");
        sb.AppendLine("| TextLabel | 自适应×30 | 标题用 200×36，标签用 120×24 |");
        sb.AppendLine("| Numeric | 120×40 | 数值控件（显示/输入通用）；关键参数用 160×50 |");
        sb.AppendLine("| ToggleSwitch | 60×30 | 标准拨动开关 |");
        sb.AppendLine("| Slider | 200×40 | 水平滑块 |");
        sb.AppendLine("| BarGraph | 40×200 | 垂直柱状图；水平用 240×40 |");
        sb.AppendLine("| Gauge | 160×160 | 标准指针仪表 |");
        sb.AppendLine("| LiquidLevel | 60×200 | 标准液位图 |");
        sb.AppendLine("| Clock | 200×60 | 时间显示 |");
        sb.AppendLine("| ScreenJump | 100×40 | 导航按钮 |");
        sb.AppendLine("| Table | 自适应 | 最小 200×120，按行列数扩展 |");
        sb.AppendLine("| Rectangle | 按需 | 装饰/面板背景，根据内容区域设定 |");
        sb.AppendLine("| GroupContainer | 内容+20 | 内边距 20px |");
        sb.AppendLine();

        // ═══ 10. 网格对齐规则 ═══
        sb.AppendLine("## 网格对齐规则");
        sb.AppendLine("- **基准网格：8px** —— 所有控件的 X/Y/Width/Height 应尽量取 8 的倍数");
        sb.AppendLine("- 同列控件左对齐（X 坐标相同）");
        sb.AppendLine("- 同行控件上对齐（Y 坐标相同）");
        sb.AppendLine("- 同类控件尺寸统一（相同 width 和 height）");
        sb.AppendLine("- 控件间距保持在 16~40px 之间（优先取 24px 或 32px）");
        sb.AppendLine("- 画面边缘留白 ≥ 16px");
        sb.AppendLine();

        // ═══ 11. 可用控件 Schema ═══
        sb.AppendLine("## 可用控件类型及属性");
        sb.AppendLine("你只能生成以下控件类型。如果用户需求超出此范围，请在 explanation 中说明限制。");
        sb.AppendLine();
        sb.Append(_exporter.BuildWidgetSchemaSection());
        sb.AppendLine();

        // ═══ 12. Few-Shot 示例 ═══
        sb.AppendLine("## 参考示例");
        sb.AppendLine("以下是标准输入-输出示例，展示了正确的 JSON 格式和布局规范：");
        sb.AppendLine();
        sb.AppendLine(BuildFewShotExamples());
        sb.AppendLine();

        // ═══ 13. 输出格式 ═══
        sb.AppendLine("## 输出格式");
        sb.AppendLine("返回合法的 JSON 对象，不要包裹在 ```json 代码块中。格式如下：");
        sb.AppendLine("{");
        sb.AppendLine("  \"widgets\": [");
        sb.AppendLine("    {");
        sb.AppendLine("      \"type\": \"控件类型名（如 Button, Numeric, TextLabel）\",");
        sb.AppendLine("      \"name\": \"推荐控件名称（如 btnStart, lampRun, txtSpeed）\",");
        sb.AppendLine("      \"x\": 数字(像素),");
        sb.AppendLine("      \"y\": 数字(像素),");
        sb.AppendLine("      \"width\": 数字(像素),");
        sb.AppendLine("      \"height\": 数字(像素),");
        sb.AppendLine("      \"properties\": { \"属性名\": 属性值 }");
        sb.AppendLine("    }");
        sb.AppendLine("  ],");
        sb.AppendLine("  \"explanation\": \"简短说明（不超过 80 字）\"");
        sb.AppendLine("}");
        sb.AppendLine();

        // ═══ 14. 重要提示 ═══
        sb.AppendLine("## 重要提示");
        sb.AppendLine("- **x, y, width, height 都是必填字段**，务必为每个控件设置合理值");
        sb.AppendLine("- 如果用户提到的变量名不在已有 Tag 列表中，仍然可以使用（运行时自动创建虚拟 Tag）");
        sb.AppendLine("- 颜色值必须使用 #RRGGBB 格式的十六进制字符串（如 #4CAF50）");
        sb.AppendLine("- 布尔值使用 true/false（小写），数值直接使用数字类型");
        sb.AppendLine("- 枚举值使用字符串（如 \"HHMMSS\", \"Center\", \"Solid\"）");
        sb.AppendLine("- 确保所有控件不超出画面边界（x+width ≤ 画面宽度，y+height ≤ 画面高度）");
        sb.AppendLine("- 不要输出 null 属性值，不需要的属性不要包含在 properties 中");

        return sb.ToString();
    }

    public string BuildUserPrompt(AgentRequest request)
    {
        return $"请在 {request.ScreenWidth}×{request.ScreenHeight} 的画面上生成以下内容：\n{request.UserMessage}";
    }

    // ═══════════════════════════════════════════
    //  Few-Shot 示例
    // ═══════════════════════════════════════════

    private static string BuildFewShotExamples()
    {
        return @"
### 示例1：简单电机控制画面（1024×768）
**用户需求：** ""做一个电机控制画面，有启动停止按钮、运行停止指示灯、转速显示""

**AI 输出：**
```json
{
  ""widgets"": [
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTitle"",
      ""x"": 32, ""y"": 24, ""width"": 280, ""height"": 40,
      ""properties"": { ""Text"": ""1# 电机控制"", ""FontColor"": ""#FFFFFF"", ""FontSize"": 24, ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectTitleBar"",
      ""x"": 16, ""y"": 16, ""width"": 992, ""height"": 56,
      ""properties"": { ""BackgroundColor"": ""#2D2D2D"", ""BorderRadius"": 8, ""BorderThickness"": 0 }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampRun"",
      ""x"": 80, ""y"": 120, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""MOTOR1_RUN"", ""OnColor"": ""#4CAF50"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblRun"",
      ""x"": 80, ""y"": 176, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""运行"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampStop"",
      ""x"": 160, ""y"": 120, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""MOTOR1_STOP"", ""OnColor"": ""#F44336"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblStop"",
      ""x"": 160, ""y"": 176, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""停止"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampFault"",
      ""x"": 240, ""y"": 120, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""MOTOR1_FAULT"", ""OnColor"": ""#FF9800"", ""OffColor"": ""#444444"", ""Blink"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblFault"",
      ""x"": 240, ""y"": 176, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""故障"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispSpeed"",
      ""x"": 400, ""y"": 120, ""width"": 160, ""height"": 56,
      ""properties"": { ""TagName"": ""MOTOR1_SPEED"", ""Decimals"": 0, ""Unit"": "" rpm"", ""FontSize"": 28, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblSpeed"",
      ""x"": 400, ""y"": 184, ""width"": 160, ""height"": 24,
      ""properties"": { ""Text"": ""当前转速"", ""FontSize"": 12, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Gauge"",
      ""name"": ""gaugeSpeed"",
      ""x"": 640, ""y"": 104, ""width"": 160, ""height"": 160,
      ""properties"": { ""TagName"": ""MOTOR1_SPEED"", ""Min"": 0, ""Max"": 1500, ""NeedleColor"": ""#F44336"" }
    },
    {
      ""type"": ""Button"",
      ""name"": ""btnStart"",
      ""x"": 400, ""y"": 280, ""width"": 120, ""height"": 48,
      ""properties"": { ""Text"": ""启动"", ""BackColor"": ""#4CAF50"", ""PressColor"": ""#388E3C"", ""TagName"": ""MOTOR1_CMD"", ""WriteMode"": ""SetTrue"", ""FontSize"": 16 }
    },
    {
      ""type"": ""Button"",
      ""name"": ""btnStop"",
      ""x"": 552, ""y"": 280, ""width"": 120, ""height"": 48,
      ""properties"": { ""Text"": ""停止"", ""BackColor"": ""#F44336"", ""PressColor"": ""#D32F2F"", ""TagName"": ""MOTOR1_CMD"", ""WriteMode"": ""SetFalse"", ""FontSize"": 16 }
    },
    {
      ""type"": ""BarGraph"",
      ""name"": ""barCurrent"",
      ""x"": 880, ""y"": 104, ""width"": 48, ""height"": 160,
      ""properties"": { ""TagName"": ""MOTOR1_CURRENT"", ""Min"": 0, ""Max"": 50, ""FillColor"": ""#2196F3"", ""Vertical"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblCurrent"",
      ""x"": 872, ""y"": 272, ""width"": 64, ""height"": 24,
      ""properties"": { ""Text"": ""电流 A"", ""FontSize"": 11, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    }
  ],
  ""explanation"": ""已生成1#电机的启停控制和状态监控画面，含指示灯、转速仪表和电流柱状图""
}
```

### 示例2：温度PID监控画面（1280×800）
**用户需求：** ""做温控画面，显示当前温度、设定温度、加热输出百分比，有温度仪表和柱状图，还有自动/手动切换开关""

**AI 输出：**
```json
{
  ""widgets"": [
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTitle"",
      ""x"": 32, ""y"": 24, ""width"": 400, ""height"": 40,
      ""properties"": { ""Text"": ""温度 PID 控制"", ""FontColor"": ""#FFFFFF"", ""FontSize"": 24, ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectTitle"",
      ""x"": 16, ""y"": 16, ""width"": 1248, ""height"": 56,
      ""properties"": { ""BackgroundColor"": ""#2D2D2D"", ""BorderRadius"": 8 }
    },
    {
      ""type"": ""Clock"",
      ""name"": ""clockTime"",
      ""x"": 1048, ""y"": 24, ""width"": 200, ""height"": 40,
      ""properties"": { ""ShowDate"": false, ""TimeFormat"": ""HHMMSS"", ""ForegroundColor"": ""#FFFFFF"", ""FontSize"": 20 }
    },
    {
      ""type"": ""Gauge"",
      ""name"": ""gaugeTemp"",
      ""x"": 80, ""y"": 120, ""width"": 240, ""height"": 240,
      ""properties"": { ""TagName"": ""TEMP_PV"", ""Min"": 0, ""Max"": 300, ""NeedleColor"": ""#F44336"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispPV"",
      ""x"": 120, ""y"": 360, ""width"": 160, ""height"": 56,
      ""properties"": { ""TagName"": ""TEMP_PV"", ""Decimals"": 1, ""Unit"": "" ℃"", ""FontSize"": 32, ""FontColor"": ""#F44336"", ""FontWeight"": ""Bold"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblPV"",
      ""x"": 120, ""y"": 416, ""width"": 160, ""height"": 24,
      ""properties"": { ""Text"": ""当前温度"", ""FontSize"": 14, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectSetPanel"",
      ""x"": 400, ""y"": 120, ""width"": 240, ""height"": 160,
      ""properties"": { ""BackgroundColor"": ""#3A3A3A"", ""BorderBrush"": ""#555555"", ""BorderThickness"": 1, ""BorderRadius"": 8 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblSetTitle"",
      ""x"": 416, ""y"": 136, ""width"": 208, ""height"": 32,
      ""properties"": { ""Text"": ""温度设定"", ""FontSize"": 16, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispSV"",
      ""x"": 416, ""y"": 176, ""width"": 96, ""height"": 48,
      ""properties"": { ""TagName"": ""TEMP_SV"", ""Decimals"": 1, ""Unit"": "" ℃"", ""FontSize"": 24, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": true,
      ""name"": ""inputSV"",
      ""x"": 528, ""y"": 184, ""width"": 96, ""height"": 40,
      ""properties"": { ""TagName"": ""TEMP_SV"", ""Min"": 0, ""Max"": 300, ""Step"": 0.5, ""DefaultValue"": 100, ""FontSize"": 18, ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""ToggleSwitch"",
      ""name"": ""swAuto"",
      ""x"": 416, ""y"": 248, ""width"": 64, ""height"": 32,
      ""properties"": { ""TagName"": ""PID_AUTO"", ""OnText"": ""AUTO"", ""OffText"": ""MAN"", ""BorderRadius"": 8 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblAuto"",
      ""x"": 488, ""y"": 248, ""width"": 72, ""height"": 32,
      ""properties"": { ""Text"": ""自动/手动"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""VerticalAlignment"": ""Center"" }
    },
    {
      ""type"": ""BarGraph"",
      ""name"": ""barOutput"",
      ""x"": 720, ""y"": 120, ""width"": 200, ""height"": 200,
      ""properties"": { ""TagName"": ""HEAT_OUTPUT"", ""Min"": 0, ""Max"": 100, ""FillColor"": ""#FF9800"", ""Vertical"": true }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispOutput"",
      ""x"": 720, ""y"": 328, ""width"": 200, ""height"": 48,
      ""properties"": { ""TagName"": ""HEAT_OUTPUT"", ""Decimals"": 1, ""Unit"": "" %"", ""FontSize"": 24, ""FontColor"": ""#FF9800"", ""FontWeight"": ""Bold"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblOutput"",
      ""x"": 720, ""y"": 376, ""width"": 200, ""height"": 24,
      ""properties"": { ""Text"": ""加热输出"", ""FontSize"": 14, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""NumStateLamp"",
      ""name"": ""lampTempState"",
      ""x"": 960, ""y"": 120, ""width"": 80, ""height"": 80,
      ""properties"": { ""TagName"": ""TEMP_PV"", ""DefaultColor"": ""#4CAF50"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTempState"",
      ""x"": 960, ""y"": 208, ""width"": 80, ""height"": 24,
      ""properties"": { ""Text"": ""温度状态"", ""FontSize"": 12, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Slider"",
      ""name"": ""sldOutput"",
      ""x"": 400, ""y"": 320, ""width"": 240, ""height"": 40,
      ""properties"": { ""TagName"": ""HEAT_OUTPUT"", ""Min"": 0, ""Max"": 100, ""Step"": 1 }
    }
  ],
  ""explanation"": ""已生成温度PID监控画面，含双显示仪表、设定值输入、输出柱状图和自动/手动切换""
}
```

### 示例3：产线总览画面（1920×1080）
**用户需求：** ""做产线总览画面，有3个工位的运行/停止/故障状态，还有产线总产量和节拍显示""

**AI 输出：**
```json
{
  ""widgets"": [
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTitle"",
      ""x"": 32, ""y"": 20, ""width"": 400, ""height"": 48,
      ""properties"": { ""Text"": ""生产线总览"", ""FontColor"": ""#FFFFFF"", ""FontSize"": 28, ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectTitle"",
      ""x"": 16, ""y"": 12, ""width"": 1888, ""height"": 64,
      ""properties"": { ""BackgroundColor"": ""#2D2D2D"", ""BorderRadius"": 8 }
    },
    {
      ""type"": ""Clock"",
      ""name"": ""clockTime"",
      ""x"": 1624, ""y"": 24, ""width"": 240, ""height"": 40,
      ""properties"": { ""ShowDate"": true, ""DateFormat"": ""YMD"", ""TimeFormat"": ""HHMMSS"", ""ForegroundColor"": ""#FFFFFF"", ""FontSize"": 18 }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectStation1"",
      ""x"": 48, ""y"": 120, ""width"": 560, ""height"": 400,
      ""properties"": { ""BackgroundColor"": ""#3A3A3A"", ""BorderBrush"": ""#555555"", ""BorderThickness"": 1, ""BorderRadius"": 12 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblStation1"",
      ""x"": 72, ""y"": 136, ""width"": 200, ""height"": 32,
      ""properties"": { ""Text"": ""工位 1：上料"", ""FontSize"": 18, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS1Run"",
      ""x"": 88, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST1_RUN"", ""OnColor"": ""#4CAF50"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS1Run"",
      ""x"": 88, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""运行"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS1Stop"",
      ""x"": 168, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST1_STOP"", ""OnColor"": ""#F44336"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS1Stop"",
      ""x"": 168, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""停止"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS1Fault"",
      ""x"": 248, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST1_FAULT"", ""OnColor"": ""#FF9800"", ""OffColor"": ""#444444"", ""Blink"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS1Fault"",
      ""x"": 248, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""故障"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispS1Count"",
      ""x"": 88, ""y"": 296, ""width"": 200, ""height"": 64,
      ""properties"": { ""TagName"": ""ST1_COUNT"", ""Decimals"": 0, ""Unit"": "" 件"", ""FontSize"": 36, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS1Count"",
      ""x"": 88, ""y"": 368, ""width"": 200, ""height"": 24,
      ""properties"": { ""Text"": ""工位产量"", ""FontSize"": 14, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""BarGraph"",
      ""name"": ""barS1Speed"",
      ""x"": 360, ""y"": 184, ""width"": 56, ""height"": 240,
      ""properties"": { ""TagName"": ""ST1_SPEED"", ""Min"": 0, ""Max"": 60, ""FillColor"": ""#4CAF50"", ""Vertical"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS1Speed"",
      ""x"": 344, ""y"": 432, ""width"": 88, ""height"": 24,
      ""properties"": { ""Text"": ""节拍"", ""FontSize"": 12, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectStation2"",
      ""x"": 656, ""y"": 120, ""width"": 560, ""height"": 400,
      ""properties"": { ""BackgroundColor"": ""#3A3A3A"", ""BorderBrush"": ""#555555"", ""BorderThickness"": 1, ""BorderRadius"": 12 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblStation2"",
      ""x"": 680, ""y"": 136, ""width"": 200, ""height"": 32,
      ""properties"": { ""Text"": ""工位 2：组装"", ""FontSize"": 18, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS2Run"",
      ""x"": 696, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST2_RUN"", ""OnColor"": ""#4CAF50"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS2Run"",
      ""x"": 696, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""运行"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS2Stop"",
      ""x"": 776, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST2_STOP"", ""OnColor"": ""#F44336"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS2Stop"",
      ""x"": 776, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""停止"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS2Fault"",
      ""x"": 856, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST2_FAULT"", ""OnColor"": ""#FF9800"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS2Fault"",
      ""x"": 856, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""故障"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispS2Count"",
      ""x"": 696, ""y"": 296, ""width"": 200, ""height"": 64,
      ""properties"": { ""TagName"": ""ST2_COUNT"", ""Decimals"": 0, ""Unit"": "" 件"", ""FontSize"": 36, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS2Count"",
      ""x"": 696, ""y"": 368, ""width"": 200, ""height"": 24,
      ""properties"": { ""Text"": ""工位产量"", ""FontSize"": 14, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""BarGraph"",
      ""name"": ""barS2Speed"",
      ""x"": 968, ""y"": 184, ""width"": 56, ""height"": 240,
      ""properties"": { ""TagName"": ""ST2_SPEED"", ""Min"": 0, ""Max"": 60, ""FillColor"": ""#4CAF50"", ""Vertical"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS2Speed"",
      ""x"": 952, ""y"": 432, ""width"": 88, ""height"": 24,
      ""properties"": { ""Text"": ""节拍"", ""FontSize"": 12, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectStation3"",
      ""x"": 1264, ""y"": 120, ""width"": 560, ""height"": 400,
      ""properties"": { ""BackgroundColor"": ""#3A3A3A"", ""BorderBrush"": ""#555555"", ""BorderThickness"": 1, ""BorderRadius"": 12 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblStation3"",
      ""x"": 1288, ""y"": 136, ""width"": 200, ""height"": 32,
      ""properties"": { ""Text"": ""工位 3：检测"", ""FontSize"": 18, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS3Run"",
      ""x"": 1304, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST3_RUN"", ""OnColor"": ""#4CAF50"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS3Run"",
      ""x"": 1304, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""运行"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS3Stop"",
      ""x"": 1384, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST3_STOP"", ""OnColor"": ""#F44336"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS3Stop"",
      ""x"": 1384, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""停止"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Lamp"",
      ""name"": ""lampS3Fault"",
      ""x"": 1464, ""y"": 184, ""width"": 48, ""height"": 48,
      ""properties"": { ""TagName"": ""ST3_FAULT"", ""OnColor"": ""#FF9800"", ""OffColor"": ""#444444"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS3Fault"",
      ""x"": 1464, ""y"": 240, ""width"": 48, ""height"": 24,
      ""properties"": { ""Text"": ""故障"", ""FontSize"": 12, ""FontColor"": ""#CCCCCC"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispS3Count"",
      ""x"": 1304, ""y"": 296, ""width"": 200, ""height"": 64,
      ""properties"": { ""TagName"": ""ST3_COUNT"", ""Decimals"": 0, ""Unit"": "" 件"", ""FontSize"": 36, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS3Count"",
      ""x"": 1304, ""y"": 368, ""width"": 200, ""height"": 24,
      ""properties"": { ""Text"": ""工位产量"", ""FontSize"": 14, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""BarGraph"",
      ""name"": ""barS3Speed"",
      ""x"": 1576, ""y"": 184, ""width"": 56, ""height"": 240,
      ""properties"": { ""TagName"": ""ST3_SPEED"", ""Min"": 0, ""Max"": 60, ""FillColor"": ""#4CAF50"", ""Vertical"": true }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblS3Speed"",
      ""x"": 1560, ""y"": 432, ""width"": 88, ""height"": 24,
      ""properties"": { ""Text"": ""节拍"", ""FontSize"": 12, ""FontColor"": ""#888888"", ""TextAlignment"": ""Center"" }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectSummary"",
      ""x"": 48, ""y"": 560, ""width"": 1776, ""height"": 104,
      ""properties"": { ""BackgroundColor"": ""#3A3A3A"", ""BorderBrush"": ""#555555"", ""BorderThickness"": 1, ""BorderRadius"": 8 }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTotal"",
      ""x"": 80, ""y"": 576, ""width"": 160, ""height"": 32,
      ""properties"": { ""Text"": ""总产量"", ""FontSize"": 16, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispTotalCount"",
      ""x"": 80, ""y"": 608, ""width"": 160, ""height"": 40,
      ""properties"": { ""TagName"": ""TOTAL_COUNT"", ""Decimals"": 0, ""Unit"": "" 件"", ""FontSize"": 28, ""FontColor"": ""#4CAF50"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""TextLabel"",
      ""name"": ""lblTakt"",
      ""x"": 320, ""y"": 576, ""width"": 160, ""height"": 32,
      ""properties"": { ""Text"": ""产线节拍"", ""FontSize"": 16, ""FontColor"": ""#FFFFFF"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""Numeric"", ""AllowInput"": false,
      ""name"": ""dispTakt"",
      ""x"": 320, ""y"": 608, ""width"": 160, ""height"": 40,
      ""properties"": { ""TagName"": ""LINE_TAKT"", ""Decimals"": 1, ""Unit"": "" s"", ""FontSize"": 28, ""FontColor"": ""#2196F3"", ""FontWeight"": ""Bold"" }
    },
    {
      ""type"": ""ScrollLabel"",
      ""name"": ""scrollAlarm"",
      ""x"": 48, ""y"": 696, ""width"": 1776, ""height"": 32,
      ""properties"": { ""Text"": ""产线运行正常 | 当前班次：白班 | 计划产量：5000 件"", ""Speed"": 2, ""FontColor"": ""#FFFFFF"", ""FontSize"": 14 }
    },
    {
      ""type"": ""Rectangle"",
      ""name"": ""rectStatusBar"",
      ""x"": 48, ""y"": 688, ""width"": 1776, ""height"": 48,
      ""properties"": { ""BackgroundColor"": ""#2D2D2D"", ""BorderRadius"": 4 }
    },
    {
      ""type"": ""ScreenJump"",
      ""name"": ""btnToDetail"",
      ""x"": 1640, ""y"": 760, ""width"": 120, ""height"": 48,
      ""properties"": { ""Label"": ""工位详情 >>"", ""TargetScreenId"": ""detail"", ""BackgroundColor"": ""#2196F3"", ""BorderRadius"": 8 }
    }
  ],
  ""explanation"": ""已生成3工位产线总览画面，各工位含状态灯、产量和节拍显示，底部汇总总产量和产线节拍""
}
```

以上示例展示了从简单到复杂的三种典型 HMI 画面布局。请参照这些示例的布局密度、控件间距和命名规范来生成新的画面。
";
    }

    // ═══════════════════════════════════════════
    //  工具方法
    // ═══════════════════════════════════════════

    private static string FormatTagList(List<string> tags)
    {
        if (tags.Count == 0)
            return "（暂无已定义的变量，AI 生成时使用的变量名将自动创建为虚拟 Tag）";
        return string.Join(", ", tags.Take(50)) +
               (tags.Count > 50 ? $" ... 共 {tags.Count} 个" : "");
    }
}
