namespace Hmi.Core;

/// <summary>
/// HMI 画面布局模式库 —— 为 AI Agent 提供工业 HMI 设计知识。
/// 所有方法返回 Markdown 格式的静态字符串，供 PromptBuilder 嵌入 System Prompt。
/// Hmi.Core 零依赖，Hmi.Agent 可直接引用。
/// </summary>
public static class HmiLayoutPatterns
{
    /// <summary>根据画面分辨率返回分区布局指导（Markdown）</summary>
    public static string GetLayoutGuidelines(double width, double height)
    {
        var headerH = 60;
        var footerH = 40;
        var mainTop = headerH;
        var mainH = height - headerH - footerH;

        return $@"
### 分区布局参考（{width}×{height}）

将画面划分为以下逻辑分区，确保信息层次清晰：

| 分区 | 位置 | 尺寸 | 用途 |
|------|------|------|------|
| 标题栏 | 顶部 | {width}×{headerH}px | 画面标题、日期时间、公司Logo |
| 主显示区 | 上方主体 | {width}×{mainH * 0.6:F0}px | 关键参数显示、设备状态概览、趋势图 |
| 操作区 | 下方 | {width}×{mainH * 0.4:F0}px | 按钮、输入框、参数设置 |
| 状态栏 | 底部 | {width}×{footerH}px | 报警滚动条、系统状态、用户信息 |

**分区布局原则：**
- 标题栏固定顶部 60px 高度，深色背景 + 白色文字
- 左侧 65% 宽度放主显示内容（仪表、趋势图、关键数值），右侧 35% 放操作面板
- 底部状态栏用于报警滚动条和用户信息
- 大画面（>1400px 宽）可进一步细分为左中右三栏

**控件摆放优先级：**
1. 最重要的信息放在左上区域（人眼阅读习惯）
2. 操作按钮放在相关显示控件的右侧或下方
3. 报警信息放在顶部或右侧醒目位置
4. 同类型控件水平或垂直对齐排列
";
    }

    /// <summary>获取指定控件的推荐尺寸</summary>
    public static string GetWidgetSizeHint(string widgetType)
    {
        return widgetType.ToLowerInvariant() switch
        {
            "button" => "100×40（操作按钮）/ 120×50（主功能按钮）/ 80×36（导航按钮）",
            "lamp" => "40×40（标准）/ 32×32（密集排列）/ 60×60（强调）",
            "textlabel" => "自适应文字长度 × 30，标题建议 200×36",
            "numeric" => "120×40（标准数值）/ 160×50（大号数值）/ 200×60（关键参数）",
            "textinput" => "160×40（短文本）/ 240×40（长文本）",
            "toggleswitch" => "60×30（标准）/ 80×36（大号）",
            "slider" => "200×40（水平）/ 40×200（垂直）",
            "bargraph" => "40×200（垂直柱状）/ 240×40（水平柱状）/ 60×160（紧凑垂直）",
            "gauge" => "160×160（标准仪表）/ 200×200（大型仪表）",
            "liquidlevel" => "60×200（标准液位）/ 80×240（大型液位）",
            "clock" => "200×60（时间显示）/ 160×40（紧凑）",
            "dropdownselect" => "160×36（标准）",
            "bitstateset" => "100×36（紧凑）/ 120×40（标准）",
            "screenjump" => "100×40（导航按钮）",
            "table" => "根据行列数自适应，最小 200×120",
            "image" => "48×48（小图标）/ 64×64（标准图标）/ 128×128（大图）",
            "dynamictext" => "160×40（标准）/ 200×50（大号）",
            "numstatelamp" => "60×60（标准多状态灯）",
            "scrolllabel" => "400×36（标准滚动标签条）/ 600×40（宽滚动标签条）",
            "stateimage" => "64×64（状态图标）/ 80×80（大号状态图标）",
            "line" => "水平线 100×2 / 垂直线 2×100",
            "rectangle" => "按需，装饰矩形 200×120",
            "ellipse" => "60×60（标准圆形）/ 100×100（大圆）",
            "polygon" => "80×80（多边形指示）",
            "arc" => "100×100（圆弧仪表背景）",
            "groupcontainer" => "包含子控件总和 + 20px 内边距",
            _ => "100×40（默认）",
        };
    }

    /// <summary>获取工业 HMI 标准调色板（ISA-101 兼容）</summary>
    public static string GetColorPalette()
    {
        return @"
### 工业 HMI 标准调色板（#RRGGBB 格式）

**状态颜色（ISA-101 标准）：**

| 颜色 | 色值 | 语义 | 用途 |
|------|------|------|------|
| 绿色 | #4CAF50 | 运行/开机/正常/已确认 | 运行指示灯、正常状态背景 |
| 红色 | #F44336 | 停止/故障/报警/紧急 | 停止指示灯、报警闪烁 |
| 黄色 | #FF9800 | 警告/待机/手动模式 | 警告指示灯、待机状态 |
| 蓝色 | #2196F3 | 信息/提示/运行中 | 信息提示、数值显示文字 |
| 青色 | #00BCD4 | 过渡状态/正在启动 | 启动中状态 |

**背景与边框颜色：**

| 颜色 | 色值 | 语义 | 用途 |
|------|------|------|------|
| 深灰背景 | #2D2D2D | 主背景色（暗色主题） | 画面默认背景 |
| 浅灰背景 | #F5F5F5 | 主背景色（亮色主题） | 画面默认背景 |
| 面板灰 | #3A3A3A | 面板/分组背景 | 分区面板 |
| 边框灰 | #555555 | 面板边框 | 矩形边框 |
| 中灰 | #E0E0E0 | 禁用/默认背景 | 默认按钮背景 |
| 深灰文字 | #444444 | 关闭/熄灭状态 | 指示灯灭、非活跃文字 |
| 白色 | #FFFFFF | 高亮文字/表头文字 | 深色背景上的文字 |

**常用控件颜色：**

| 控件 | 推荐颜色 |
|------|----------|
| Button 背景 | #E0E0E0（普通）/ #4CAF50（确认）/ #F44336（取消/停止） |
| Lamp 亮色 | #4CAF50（运行）/ #F44336（停止）/ #FF9800（警告） |
| Lamp 灭色 | #444444 |
| BarGraph 填充 | #2196F3（蓝色）/ #4CAF50（绿色）/ #FF9800（黄色） |
| Gauge 指针 | #F44336（红色，醒目） |
| LiquidLevel 填充 | #2196F3（蓝色，液体感） |
| 文字默认色 | #2D82D2（钢蓝色，工业风格）或 #333333（深灰，中性） |
";
    }

    /// <summary>获取控件组合模式描述（常见工业画面中的控件搭配）</summary>
    public static string GetCombinationPatterns()
    {
        return @"
### 控件组合模式

以下是工业 HMI 画面中常见的控件组合模式，请根据用户需求选择合适的组合：

#### 1. 启停控制组（电机/泵/阀门控制）
组合：**Button(启动,绿色) + Button(停止,红色) + Lamp(运行指示,绿色) + Lamp(停止指示,红色) + TextLabel(设备名称)**
布局：TextLabel 在上方，Lamp 在右侧，Button 在下方水平排列
典型尺寸：整体 200×120px 区域

#### 2. 参数监控组（温度/压力/流量显示）
组合：**TextLabel(参数名) + Numeric(当前值,AllowInput=false) + BarGraph(可视化) + TextLabel(单位)**
布局：TextLabel 在上，Numeric 居中，BarGraph 在下方或右侧
典型尺寸：整体 160×200px 区域（垂直柱状）

#### 3. 模拟量调节组（PID参数/速度调节）
组合：**TextLabel(参数名) + Numeric(当前值,AllowInput=false) + Slider(调节滑块) + Numeric(目标值,AllowInput=true)**
布局：水平排列：标签 → 数值显示 → Slider → 数值输入
典型尺寸：整体 500×40px 一行

#### 4. 设备状态面板（产线设备概览）
组合：**Rectangle(面板背景) + TextLabel(区域标题) + [Lamp×N(设备状态) + TextLabel×N(设备名)] × 多行**
布局：顶部标题 + 网格排列（每行一个设备：图标+Lamp+名称）
典型尺寸：整体 300×200px 面板

#### 5. 趋势监控组
组合：**TextLabel(标题) + Clock(时间) + Numeric×N(关键参数,AllowInput=false) + BarGraph×N(参数可视化)**
布局：标题+时间在上方，参数网格排列在下方
典型尺寸：整体占主显示区

#### 6. 导航面板组
组合：**ScreenJump×N(画面跳转按钮) + TextLabel(当前画面指示)**
布局：水平排列或垂直侧边栏
典型尺寸：每个按钮 100×40
";
    }
}
