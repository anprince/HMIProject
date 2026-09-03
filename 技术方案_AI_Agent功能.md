# AI Agent 功能设计方案

> **版本**：v2.0　**日期**：2026-09-02　**状态**：**按当日代码现状重写**（v1.0 / 2026-07-13「待评审」版已废弃）
>
> 本文数据均来自 2026-09-02 实读核验。v1.0 中的「白名单 13 种」「Phase 3：42 种控件全稳定后删除白名单」等描述已与代码不符。
> 关联文档：整体架构见 `技术方案_HMI监控软件.md` §12；控件清单与插件扩展见 `插件控件开发指南.md`。

---

## 1. 概述

AI Agent 让用户用自然语言描述画面需求，自动生成控件并落到当前画面（**可撤销**）。实现为 OpenAI 兼容 Chat Completions 调用，不绑定特定厂商。

**当前状态：已实现并接入 Studio**（`AgentPanelView` 面板），非"待评审"。

| 维度 | 现状 |
|---|---|
| 分层 | `Hmi.Core`（配置与会话模型）+ `Hmi.Agent`（提示词/调用/解析，**零 WPF 依赖**）+ `Hmi.Studio`（UI 与撤销落地） |
| 可生成控件 | 白名单内 **27 种**（共 51 种控件） |
| 调用方式 | 非流式 Chat Completions，一次性返回 |
| 多轮对话 | UI 有消息列表，**但未把历史发给 LLM**（见 §10） |
| 自动化测试 | **无**（`Hmi.Tests` 不含 Agent 用例，全靠手工验证） |

---

## 2. 分层与依赖

```
Hmi.Core      AgentSettings / ChatSession / ChatHistoryEntry / StreamChunk / HmiLayoutPatterns
                 ↑ 纯数据，零依赖
Hmi.Agent     Services: IAgentService / LlmAgentService / PromptBuilder / WidgetSchemaExporter
              Models:   AgentRequest / AgentResponse / WidgetSpec
              CommandGenerator（WidgetSpec → Widget 实例）
                 ↑ 依赖 Core，但**不依赖 Hmi.Controls（WPF）**
Hmi.Studio    Services/StudioAgentService（桥接：注入 Hmi.Controls 的控件类型）
              ViewModels/AgentPanelViewModel + Views/AgentPanelView
```

**关键约束**：`Hmi.Agent` 目标框架 `net8.0` 且零 NuGet 依赖。控件 Schema **不通过 `WidgetRegistry` 反射获取**（那会引入 WPF），而是 `WidgetSchemaExporter` 内置的静态回退表；控件 CLR 类型由 Studio 侧注入 `CommandGenerator`。

---

## 3. 配置（Core: `AgentSettings`）

存放位置：`Project.Runtime.AgentSettings`（即 `RuntimeSettings.AgentSettings`，随工程持久化）；UI 入口为 Studio「系统设置 → AI Agent 设置」。

| 字段 | 默认值 | 说明 |
|---|---|---|
| `Endpoint` | `https://token.sensenova.cn/v1` | OpenAI 兼容端点；也支持 `http://localhost:11434` 等本地服务 |
| `ApiKey` | `""` | Bearer Token；Ollama 本地可留空 |
| `Model` | `sensenova-6.7-flash-lite` | 当前默认模型 |
| `AvailableModels` | `sensenova-6.7-flash-lite,deepseek-v4-flash` | 逗号分隔，供 UI 下拉；`GetAvailableModelList()` 解析 |
| `ApiPath` | `/chat/completions` | 相对 `Endpoint` 的路径；留空回退 `/v1/chat/completions` |
| `Temperature` | `0.7` | 0.0~2.0 |
| `MaxTokens` | `4096` | 0 = 用模型默认 |
| `MaxHistoryRounds` | `10` | 保留轮数（**当前 UI 未接线**，见 §10） |
| `UseStrictJsonMode` | `false` | 是否发送 `response_format: {type:"json_object"}`；**SenseNova 等轻量模型不支持，开启会 400** |
| `Enabled` | `true` | 总开关 |

> ⚠️ 模型可用性坑（已记在代码注释）：`sensenova-6.8-flash-lite` 是 2026-08-11 上线的预览版，Token Plan 公测 API 暂未提供，使用会返回 `NOT_FOUND`。

---

## 4. 数据契约

```csharp
AgentRequest   { UserMessage, ScreenWidth(1024), ScreenHeight(768),
                 AvailableTags, AvailableDevices, Settings, History }
AgentResponse  { widgets[], explanation, suggested_tags[] }
WidgetSpec     { type, name, x, y, width(100), height(40), properties{} }
TagSuggestion  { name, data_type("Bool"), description }
```

JSON 反序列化用 `PropertyNameCaseInsensitive = true`，兼容 LLM 输出的大小写漂移。`AgentResponse.SuggestedTags` 已定义但**当前 UI 未消费**（不会自动建变量）。

---

## 5. 提示词工程（`PromptBuilder`）

`BuildSystemPrompt()` 依次拼装 14 个章节：

1. 角色设定（工业 HMI/SCADA 组态专家，ISA-101）
2. 当前画面信息（分辨率 + 左上角原点坐标系）
3. 工程已有变量（`FormatTagList`，最多列 50 个，其余计总数）
4. HMI 设计原则（信息层次 / 颜色语义 / 操作安全：起停按钮间距 ≥30px、重要按钮 ≥100×40）
5. 分区布局指导 → `HmiLayoutPatterns.GetLayoutGuidelines(w,h)`
6. 控件组合模式 → `HmiLayoutPatterns.GetCombinationPatterns()`
7. 工业调色板（ISA-101 兼容）→ `HmiLayoutPatterns.GetColorPalette()`
8. 常见画面模板（A 设备监控 / B 产线总览 / C 报警管理 / D 参数设置 / E 趋势分析）
9. 控件推荐尺寸参照（内联表格）
10. 网格对齐规则（**8px 基准网格**，间距 16~40px，边缘留白 ≥16px）
11. 可用控件 Schema → `WidgetSchemaExporter.BuildWidgetSchemaSection()`
12. Few-Shot 示例（3 例：电机控制 1024×768 / 温度 PID 1280×800 / 产线总览 1920×1080）
13. 输出格式（JSON 对象，禁止代码块包裹）
14. 重要提示（x/y/width/height 必填、颜色 `#RRGGBB`、枚举用字符串、不得越界）

`BuildUserPrompt()` = `"请在 {W}×{H} 的画面上生成以下内容：\n{UserMessage}"`。

> ⚠️ **重复知识源**：第 9 节尺寸表是 `PromptBuilder` 内联的，而 `HmiLayoutPatterns.GetWidgetSizeHint(widgetType)` 也提供同样信息但**未被调用**。改尺寸规范时两处都要改。

---

## 6. 控件知识导出（`WidgetSchemaExporter`）

**为什么用静态表**：`Hmi.Agent` 不能引用 `Hmi.Controls`（WPF），因此 `BuildWidgetSchemaSection()` 始终走 `BuildStaticFallback()`，与白名单手工保持一致。

**白名单 `StableWidgetTypes`（27 种，大小写不敏感）**：

| 分组 | 控件 |
|---|---|
| 基础图元 9 | Line、Rectangle、Ellipse、Image、Polyline、Polygon、Arc、Table、GroupContainer |
| 指示类 6 | TextLabel、Lamp、NumStateLamp、DynamicText、ScrollLabel、StateImage |
| 输入类 7 | Button、Numeric、TextInput、ToggleSwitch、Slider、DropdownSelect、BitStateSet |
| 数据显示 3 | BarGraph、Clock、Gauge |
| 图表 1 | LiquidLevel |
| 系统 1 | ScreenJump |

> 代码注释里写的「28 种」以及分节注释 `指示类 (7)` / `数据显示 (2)` **均不准确**，以 HashSet 实际条目数 **27** 为准。

**尚未解锁（代码内 TODO，共 12 种）**：ScreenKeyboard、PieChart、RealtimeTrend、HistoricalTrend、AlarmDisplay、AlarmBar、EventDisplay、SoundPlayer、VideoPlayer、WebBrowser、UserLogin、RecipeCall。

公共 API：`BuildWidgetSchemaSection()`、`StableWidgetCount`、`IsStableType(string)`。

> ⚠️ **编辑铁律**：Schema 描述文本是 C# **verbatim 字符串**（`@"..."`），说明文字里**禁止出现半角双引号 `"`**（会提前终止字符串，报出误导性的 CS1003/CS1010「常量中有换行符」）。要引述请用全角引号。

---

## 7. LLM 调用（`LlmAgentService`）

```
GenerateWidgetsAsync(request)
  → EnsureConfigured(settings)        // 按 endpoint|apiKey|model 缓存，变更才重建 HttpClient
  → PromptBuilder 构造 system + user
  → POST {BaseAddress}{ApiPath}       // 超时 60s
  → 非 2xx：读响应体抛 HttpRequestException（附端点/模型/响应前 500 字符 + "请关闭严格 JSON 模式"提示）
  → StripCodeFences(content)          // 正则剥离 ```json ... ```
  → JsonSerializer.Deserialize<AgentResponse>（CaseInsensitive）
  → 若 widgets 与 explanation 皆空：附加原始响应前 300 字符作为诊断
```

**两个必知坑（已在代码注释中固化）**：

1. **`BaseAddress` 必须以 `/` 结尾**：`Endpoint.TrimEnd('/') + "/"`。否则 .NET 按 RFC 3986 把绝对 `ApiPath` 当作 BaseAddress 末段替换，`https://host/v1` + `/chat/completions` 会被解析成 `https://host/chat/completions`（`/v1` 被吞）→ 404。配合地，`ApiPath` 在调用前去掉前导 `/` 变相对路径。
2. **严格 JSON 模式默认关闭**：`response_format` 仅在 `UseStrictJsonMode=true` 时发送；非 OpenAI 原生端点（SenseNova 轻量模型等）收到此参数会 400。

其他：`TestConnectionAsync` 发 `ping` + `max_tokens=5` 判连通性；`CurrentModel` 暴露当前模型；LLM 原始响应通过 `Debug.WriteLine` 输出到 VS 输出窗口供排查。

---

## 8. 响应转换与落地

```
AgentResponse
  → CommandGenerator.GenerateWidgets()       // 逐条 CreateWidget，异常收集为 errors 不中断
      ├ 类型映射：类名去 "Widget" 后缀 → CLR Type（OrdinalIgnoreCase；上层程序集可覆盖同名）
      ├ 基类属性：Name / X / Y / Width(<=0→100) / Height(<=0→40)
      └ 反射设置子类属性：IgnoreCase 找 public 可写属性，类型不匹配则静默跳过
                          （JsonElement → string/int/double/bool/ColorArgb；#RRGGBB → ColorArgb）
  → StudioAgentService.GenerateAndBuildCommandAsync()
      widgets → AddWidgetCommand[] → GroupUndoCommand("AI 生成 N 个控件")
  → AgentPanelViewModel：
      UndoRedo.Execute(command) → RefreshCanvas() → ProjectTree.SyncScreenWidgets()
```

因此 AI 生成是**一次可整体撤销的操作**。`CommandGenerator` 的控件类型由 Studio 注入（`typeof(WidgetRegistry).Assembly.GetTypes()`），保持 `Hmi.Agent` 零 WPF 依赖。

---

## 9. Studio UI

| 组成 | 说明 |
|---|---|
| `Views/AgentPanelView.xaml(.cs)` | AvalonDock 停靠面板：消息列表 + 输入框 + 模型下拉 + 发送/清空 |
| `ViewModels/AgentPanelViewModel.cs` | `ObservableObject`；状态 `UserInput / IsBusy / StatusText / Messages / SelectedModel / AvailableModels`；命令 `SendMessageCommand`、`ClearChatCommand` |
| `ChatMessage` | `Role`（user/assistant/system）、`Content`、`IsError`、`Timestamp` |

**发送前校验**（按顺序）：输入非空且非忙 → 已打开工程 → 已选中画面 → 已配置 `Endpoint` + `ApiKey` 且 `Enabled`（否则插入 system 错误消息提示去系统设置）。

**模型决策**（刻意为之的逻辑，勿"简化"掉）：
- 实际发送的模型 **优先取下拉框 `SelectedModel`**，为空才用工程配置 `agentSettings.Model`。
- `AvailableModels` **不做校验拦截**——工程里可能保存了已下线的模型 ID（如 `sensenova-6.8-flash-lite`），仍应尊重用户选择，而不是默默回退。
- `RefreshModelList()` 只同步列表、**绝不强行覆盖** `SelectedModel`；仅当 `SelectedModel` 为空或不在新列表中时才对齐；工程里保存但不在列表中的模型会被 `Insert(0, ...)` 保留为可选项。
- 用**克隆**的 `AgentSettings` 发请求，不修改工程原始配置。
- 决策过程（下拉框 / 工程配置 / 实际发送 / 可用列表）会打到 `Debug.WriteLine`。

生成结果：`Messages` 追加 assistant 说明，`StatusText` 显示 `AI 生成完成 (描述)`，并写入输出窗口日志；异常时插入 `IsError=true` 的系统消息。

---

## 10. 已知限制与设计/实现差异

| 项 | 状态 |
|---|---|
| **多轮对话历史未接线** | `AgentRequest.History` 已定义，但 `AgentPanelViewModel` 构造请求时**未填充** → 每轮都是独立请求，`MaxHistoryRounds` 实际无效 |
| **流式输出未实现** | `StreamChunk` 模型已定义但**无任何引用**；`LlmAgentService` 用非流式 `PostAsJsonAsync`，UI 无打字机效果 |
| **会话持久化未接线** | `ChatSession` / `ChatMessageRecord` / `ChatHistoryEntry` 仅有定义，无消费方；面板消息不随工程保存 |
| `suggested_tags` 未使用 | LLM 建议的新变量不会自动创建（UI 未消费） |
| 控件覆盖有限 | 白名单 27 / 51；趋势、报警显示、多媒体、用户登录、配方调用等不可生成 |
| 无自动化测试 | `Hmi.Tests` 无 Agent 用例，Prompt 变更无回归保护 |
| 依赖外网 | 默认端点需 API Key；未配置时面板提示不可用，不阻断其他功能 |

---

## 11. 扩展指引

**解锁一个新控件类型**（以白名单外控件为例）：

1. 确认该控件渲染与属性已稳定（参考 `插件控件开发指南.md` 的验证清单）。
2. 在 `WidgetSchemaExporter.StableWidgetTypes` 中加入类型名（= 类名去 `Widget` 后缀，与 `CommandGenerator` 的映射口径一致）。
3. 在 `BuildStaticFallback()` 的 verbatim 字符串中补该控件的属性说明（**注意：禁用半角双引号**）。
4. （可选）在 `PromptBuilder` 的模板/尺寸表/Few-Shot 中体现其典型用法。
5. 手工冒烟：用一句需求触发该控件，检查生成的属性名是否与控件真实属性一致（反射静默跳过不匹配属性，不会报错）。

**更换 LLM 供应商**：只需改 `AgentSettings` 的 `Endpoint / ApiKey / Model / ApiPath`；若端点完全兼容 OpenAI 可开 `UseStrictJsonMode`。注意 `Endpoint` 是否自带 `/v1` 决定 `ApiPath` 取值（见 §7 坑 1）。
