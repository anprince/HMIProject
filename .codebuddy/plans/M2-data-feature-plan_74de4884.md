---
name: M2-data-feature-plan
overview: 按完成度从高到低分4个Phase补全M2数据功能：数据记录集成（~90%→100%）、报警系统补全（~55%→100%）、趋势曲线+配方UI（~40-60%→100%）、控件补齐+E2E联调。
todos:
  - id: phase1-alarm-core
    content: Phase 1 报警核心完善：AlarmDef 加 DelayMs/Deadband 字段，AlarmEvaluator 重构延迟触发+回差清除逻辑，新增 IAlarmService 接口和 AlarmService 实现（Ack确认+声光调度+汇总统计），Runtime 对接 AlarmService
    status: completed
  - id: phase2a-data-record
    content: Phase 2a 数据记录集成：TrendBuffer 补全定时批量刷盘逻辑（PeriodicTimer 5秒写 SqlSugar），新增 QueryHistoryAsync 历史查询方法，分离 RecipeManager 到独立文件
    status: completed
    dependencies:
      - phase1-alarm-core
  - id: phase2b-recipe
    content: Phase 2b 配方管理：分离 RecipeManager 到独立文件，新增 IRecipeRepository+RecipeRepository（JSON 持久化），新增 RecipeDialog（Studio CRUD UI+下载/上传+值校验），补充下载前值范围校验
    status: completed
    dependencies:
      - phase1-alarm-core
  - id: phase3-trend-controls
    content: Phase 3 趋势+控件补齐：ScreenRenderer 加 HistoricalTrend 渲染（LiveCharts2 时间轴+游标），补全 8 种控件渲染（NumStateLamp/ScrollText/StateImage/ScreenKeyboard/BitStateSet/PieChart/EventDisplay/HistoricalTrend），补全 2 种 WidgetSchema 属性
    status: completed
    dependencies:
      - phase2a-data-record
  - id: phase4-e2e
    content: Phase 4 端到端联调：Studio 完整流程（定义报警→配置趋势→创建配方→保存）、Runtime 完整流程（加载→报警触发/确认/清除→趋势滚动/回放→配方下载/上传）、新增 M2 集成测试（Alarm/Recipe/Trend/E2E 4 组）、验证门禁 G2
    status: completed
    dependencies:
      - phase2b-recipe
      - phase3-trend-controls
---

## 用户需求

完成 M2 阶段全部 6 个子任务（M2-1~M2-6），达到门禁 G2：报警触发→写入历史→趋势可查→配方可下载。

## M2 各模块完成度总览

| 模块 | 当前 | 目标 | 关键缺口 |
| --- | --- | --- | --- |
| M2-1 报警 | 55% | 100% | IAlarmService 接口+实现、Delay/Deadband 字段与逻辑、确认 Ack、声光调度、汇总统计 |
| M2-2 数据记录 | 90% | 100% | TrendBuffer 定期批量刷盘到 SqlSugar |
| M2-3 趋势曲线 | 60% | 100% | HistoricalTrend 渲染(时间轴/游标)、TrendBuffer 历史查询 |
| M2-4 配方管理 | 40% | 100% | RecipeManager 分离+JSON 持久化、CRUD UI、值校验 |
| M2-5 联调 | 0% | 100% | 端到端验证+集成测试 |
| M2-6 控件补齐 | 75% | 100% | 8 种控件渲染补充（HistoricalTrend/NumStateLamp/ScrollText/StateImage/ScreenKeyboard/BitStateSet/PieChart/EventDisplay） |


## 核心功能

### 报警系统（M2-1）

- AlarmDef 模型补充 Delay（触发延时 ms）和 Deadband（回差防抖）字段
- AlarmEvaluator 重构：加入延迟触发和回差清除逻辑（技术方案 §25.5 要求满足条件持续 Delay 后才触发，条件不满足超 Deadband 才清除）
- 新增 IAlarmService 接口与 AlarmService 实现：统一 Ack 确认、声光调度、汇总统计
- 报警触发/清除/确认时通过 IDataRecordRepository 写入 SQLite 历史
- Runtime 端接入选中的 AlarmService，联动 AlarmBar 闪烁和 SoundPlayer

### 数据记录集成（M2-2）

- TrendBuffer 增加定时批量刷盘逻辑（每 5 秒批量 InsertSamplesAsync）
- 新增 FlushLoopAsync 后台任务，消费 Channel 数据并定期写入 SqlSugar

### 趋势曲线（M2-3）

- ScreenRenderer 新增 RenderHistoricalTrend 方法：使用 LiveCharts2 CartesianChart + 时间轴 + 游标读数
- TrendBuffer 新增 QueryAsync(tagName, from, to) → 从 SqlSugarRecordRepository 读取历史区间数据
- HistoricalTrendWidget 运行时绑定历史数据集

### 配方管理（M2-4）

- 从 TrendBuffer.cs 分离 RecipeManager 到独立文件 Hmi.Engine/RecipeManager.cs
- 新增 IRecipeRepository + RecipeRepository（JSON 文件存储，与工程持久化模式一致）
- 新增 RecipeDialog（Studio 端 CRUD UI：组选择+配方列表+字段编辑表格+下载/上传/保存/删除按钮）
- 下载前值范围校验（Min/Max 检查）

### 联调数据闭环（M2-5）

- Studio 完整流程：定义报警→关联变量→配置趋势→创建配方→保存工程
- Runtime 完整流程：加载工程→启动 PollEngine→报警触发→写入历史→趋势回放→配方下载
- 补充 E2E 集成测试覆盖报警/趋势/配方链路

### 控件补齐（M2-6）

- 补全 8 种控件渲染：HistoricalTrend, NumStateLamp, ScrollText, StateImage, ScreenKeyboard, BitStateSet, PieChart, EventDisplay
- 为缺失 WidgetSchema 的 2 种控件补充默认属性定义

## 技术栈

- .NET 8 LTS（Core/Engine/Storage: net8.0；Controls/Studio/Runtime: net8.0-windows）
- WPF + Prism.Wpf + Prism.DryIoc + CommunityToolkit.Mvvm
- SqlSugarCore v5.1.4 + Microsoft.Data.Sqlite（数据记录存储）
- LiveChartsCore.SkiaSharpView.WPF v2.0.5（趋势曲线）
- NLog v6.1.3（日志）
- xUnit v2.5.3（测试）
- System.Text.Json（配方 JSON 持久化，与现有一致）

## 实现方案

### 总体策略

按依赖关系分 5 个 Phase 推进。Core 模型补充先行（Phase 1），数据记录与配方独立（Phase 2a/2b 可并行），趋势+控件渲染次之（Phase 3），最后联调（Phase 4）。

### Phase 1: Core 模型补充 + 报警服务（M2-1）

**1.1 AlarmDef 补充 Delay/Deadband 字段**

- 在 `Hmi.Core/Model/AlarmDef.cs` 添加：`int DelayMs`（默认 0，即时触发）、`double Deadband`（默认 0，无回差）
- 不影响现有序列化（新字段有默认值）

**1.2 新增 IAlarmService 接口**

- 放在 `Hmi.Core/`（Core 零依赖，仅定义契约）
- 方法：`Ack(alarmId, user)`、属性：`ActiveAlarms`（实时队列）、事件：`AlarmRaised`/`AlarmCleared`/`AlarmAcknowledged`
- 汇总统计：`GetSummary()` → 各等级未确认数、今日总数

**1.3 AlarmEvaluator 重构加 Delay/Deadband**

- `_activeStates` 从 `ConcurrentDictionary<string, bool>` 改为 `ConcurrentDictionary<string, PendingState>`（含触发时间戳、触发值）
- 触发判定：满足条件后在 `_pendingTriggers` 中记录时间戳，持续 Delay 后正式触发 `AlarmRaised`
- 清除判定：不满足条件后记录清除时间戳，持续 Deadband 后正式 `AlarmCleared`
- 新增 ProcessLoopAsync 中按 tick 检查超时触发/清除的定时器逻辑

**1.4 新增 AlarmService**

- 放在 `Hmi.Engine/AlarmService.cs`
- 持有 AlarmEvaluator 引用 + IDataRecordRepository 引用
- Ack 方法：更新 AlarmEvent 状态 + 写入 AlarmRecord(含操作人/确认时间)
- 声光调度：维护 `bool _soundPlaying`，避免重复；按优先级决定声光行为
- 通过事件总线通知 Runtime UI 层更新报警显示

**1.5 Runtime 对接 AlarmService**

- App.xaml.cs RegisterAlarmService 注册单例
- MainWindow.xaml.cs 订阅 AlarmService 事件：`OnAlarmRaised` → 报警条红色闪烁、状态灯变红

### Phase 2a: 数据记录集成（M2-2）

**2a.1 TrendBuffer 补全刷盘逻辑**

- 注入 `IDataRecordRepository`（通过构造函数可选）
- 新增 `_flushTimer`（PeriodicTimer，5 秒间隔），后台 `FlushLoopAsync` 批量写入
- 每次从环形缓冲取最近未写入的数据点，构造 `SampleRecord` 列表，调用 `InsertSamplesAsync`
- 维护 `_lastFlushPos` 记录上次刷盘位置，增量写入

**2a.2 TrendBuffer 补全历史查询**

- 新增 `QueryHistoryAsync(tagName, from, to)` 方法：委托 `IDataRecordRepository.QuerySamplesAsync`

### Phase 2b: 配方管理（M2-4）

**2b.1 分离 RecipeManager**

- 从 `Hmi.Engine/TrendBuffer.cs` 末尾移出 RecipeManager 到独立文件 `Hmi.Engine/RecipeManager.cs`
- 补充值范围校验：下载前检查每个 Field.Value 是否在 RecipeField.Min ~ RecipeField.Max 内

**2b.2 新增 IRecipeRepository + RecipeRepository**

- 放在 `Hmi.Storage/`，接口 `IRecipeRepository` 定义 CRUD：`LoadGroupsAsync`/`SaveGroupsAsync`
- 实现 `RecipeRepository`：读写 `Recipes/<group>.json`（与现有 JSON 持久化一致）
- RecipeGroup 模型补充：`string FilePath` 自适应路径

**2b.3 新增 RecipeDialog（Studio UI）**

- `Hmi.Studio/Views/Dialogs/RecipeDialog.xaml/.cs`
- 布局：左侧 ListBox 组列表 + 右侧配方 ComboBox + DataGrid 字段编辑 + 底部操作按钮(载入PLC/上传PLC/保存/删除)
- 通过 MainWindowViewModel 菜单项打开

### Phase 3: 趋势曲线 + 控件补齐（M2-3 + M2-6）

**3.1 HistoricalTrend 渲染**

- `ScreenRenderer.cs` 新增 `RenderHistoricalTrend(HistoricalTrendWidget w)` case
- 使用 LiveCharts2 CartesianChart + DateTime X 轴 + 游标 Tooltip
- 数据绑定：通过 TrendBuffer 查询历史区间

**3.2 补全 8 种控件渲染**

- NumStateLampWidget → 根据当前值匹配 Thresholds 区间，着色 Ellipse
- ScrollTextWidget → `TextBlock` + `TranslateTransform` 动画（`DoubleAnimation` 滚动）
- StateImageWidget → 根据绑定值切换 `Image.Source`
- ScreenKeyboardWidget → 数字/全键盘 `Grid` 布局按钮（复用 Runtime 已有键盘逻辑）
- BitStateSetWidget → `Button` 点击写特定位值
- PieChartWidget → `Path` 多段 `ArcSegment` 按 Slices 比例绘制扇形
- EventDisplayWidget → `ListBox` 绑定事件日志

**3.3 补全 2 种 WidgetSchema 属性**

- ScreenKeyboardWidget 补充 `IsNumeric` 默认属性定义
- EventDisplayWidget 补充 `LevelFilter` 默认属性定义

### Phase 4: E2E 联调（M2-5）

**4.1 Studio 完整流程验证**

- 新建工程 → 添加设备(SimDriver) → 新建变量 → 定义报警(含阈值/延迟/回差) → 配置趋势采样组 → 创建配方 → 配色方案添加报警/趋势控件 → 保存

**4.2 Runtime 完整流程验证**

- 加载工程 → 连接 SimDriver → 启动 PollEngine → 观察报警触发/确认/清除 → 趋势实时滚动 → 历史趋势回放 → 配方下载/上传

**4.3 补充集成测试**

- `M2_AlarmTests.cs`：延迟触发、回差清除、确认、存储写入
- `M2_RecipeTests.cs`：下载/上传/持久化往返
- `M2_TrendTests.cs`：实时缓冲写入、刷盘、历史查询
- `M2_EndToEndTests.cs`：Project→Engine→Alarm→Storage 全链路

## 实施注意事项

1. 每完成一个 Phase 立即 `dotnet build` + `dotnet test` 验证
2. Core 层修改（AlarmDef 加字段）需确认序列化兼容性
3. RecipeManager 从 TrendBuffer.cs 分离后需更新所有引用
4. SqlSugarRecordRepository 需在 Runtime 启动时 `InitializeAsync`
5. 所有新增文件需在 .csproj 中确认已注册

## Agent Extensions

### SubAgent

- **code-explorer**
- Purpose: 在实现报警评估器重构时探索 AlarmEvaluator.cs 和 AlarmDef.cs 的精确 API 引用关系；在配方对话框开发时探索 Studio 现有 Dialog 模式
- Expected outcome: 准确了解现有代码的调用链和依赖关系，避免引入不兼容的 API 改动