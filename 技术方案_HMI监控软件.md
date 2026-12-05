# 技术方案：HMI 监控软件（HmiStudio / HmiRuntime）

> **版本**：v3.1　**日期**：2026-12-05　**状态**：**按当日代码现状重写**
>
> 本文取代 v3.0（2026-09-02）版。v3.0 中「11 个项目」「51 种控件」「486 用例」等内容已随代码演进失效，故重写。
> 本文所有数据均来自 2026-12-05 的实读核验（`dotnet build -m:1` → 0 错误 / 0 警告；`dotnet test` → **1364 通过 / 0 失败**）。
>
> **相关文档**：排期与遗留问题见 `TODO.md`；控件扩展/插件开发见 `插件控件开发指南.md`；AI 功能设计见 `技术方案_AI_Agent功能.md`。

---

## 1. 定位与范围

Windows 触摸屏 PC 上运行的类 EasyBuilder Pro HMI 软件，含两个共享数据模型与渲染器的应用：

| 应用 | 职责 |
|------|------|
| **HmiStudio** | 画面编辑器：拖拽控件、配置属性、绑定变量/地址、管理设备/变量/报警/配方/脚本/多语言、离线模拟 |
| **HmiRuntime** | 运行时：全屏 Kiosk 加载工程，实时读写 PLC、刷新画面、报警、趋势、配方、权限 |

| 属于本项目 | 不属于本项目 |
|---|---|
| 编辑器、运行时、数据模型、控件库、HMI 功能 | PLC 协议实现（基于 HslCommunication 库，本软件自维护 `HmiPlcFactory` 适配器） |
| 工程文件格式与持久化（双模式 + 版本迁移） | 具体 PLC 品牌协议细节 |
| Kiosk 部署、触摸适配、离线模拟 | 跨平台（不做 Avalonia/Linux）|
| C# 脚本、AI 辅助生成控件 | 远程 Web 发布 / 移动端（见 TODO F01/F02） |

---

## 2. 设计原则（不可违背）

1. **Core 零依赖**：`Hmi.Core` 不引用 WPF / HslCommunication / 任何第三方包，仅用 BCL（`Hmi.Core.csproj` 无任何 `PackageReference`）。保证领域逻辑与 UI 解耦、可无头单元测试。
2. **Widget 是数据，不是控件**：`Widget` 是纯 C# 数据对象，可视化全部由 `Hmi.Controls` 的 `IScreenRenderer` 生成。Studio 与 Runtime **共用同一套渲染代码**，仅差"是否带选择框/手柄"——WYSIWYG 由架构保证，只有一条渲染代码路径。
3. **故障隔离**：任一变量通信失败不得波及其他变量或冻结 UI。每次读取都返回带 `Quality` 的 `TagValue`，**绝不用异常表达通信失败**。
4. **离线优先**：无 PLC 时用 `SimDriver`（含 SHModbusPro 本机内存区）即可完整开发、演示、测试全部功能。

补充约束（后期演进形成，同样不可违背）：

- **插件控件不得持有 WPF 绘制**：渲染工厂在 `Hmi.Controls` 或插件程序集，控件类只放数据。
- **宿主必须显式注入 `WidgetRegistry`**：`new ScreenRenderer(registry, resolveText)`；组容器 `RenderGroup` 的子渲染器必须传同一实例，否则插件控件"编译通过但画不出来"。
- **新增带数值的控件必须补 Runtime 刷新分支**：内置控件在 `MainWindow.UpdateWidgetValue` 的 switch 加 case；插件控件通过 `WidgetSchema.ValueUpdater` 扩展点。

---

## 3. 解决方案结构（17 个项目，另有 1 个工具不在解决方案内）

根文件：`Hmi.slnx`（`.slnx` 新格式）。

| 项目 | TFM | 主要依赖 | 职责 |
|---|---|---|---|
| **Hmi.Core** | `net8.0` | **无** | 领域模型、契约、几何原语、枚举、序列化、i18n、地址解析、`RawValue` |
| **Hmi.Controls** | `net8.0-windows10.0.19041` | —（图表为纯 WPF 自绘，无图形库依赖） | 53 种控件数据类 + `IScreenRenderer`/`ScreenRenderer` + `WidgetRegistry` + 属性面板 |
| **Hmi.Drivers** | `net8.0-windows` | HslCommunication 12.9.2、NLog 6.1.3 | `SimDriver`、`HmiPlcFactory`、`HslDeviceDriver`、`ModbusProDriver`、SHModbusPro（数据池 + TCP Server + Client） |
| **Hmi.Engine** | `net8.0-windows` | NLog 6.1.3 | `PollEngine`/`ScanGroup`/`TagCache`/`DeviceManager`/`AlarmEvaluator`/`AlarmService`/`TrendBuffer`/`RecipeManager`/`AuthService`/`LocalizationService`/`KioskLockService`/`SimSceneManager`/`PerformanceMonitor`/`ProjectChecker`/`NLogConfig` |
| **Hmi.Storage** | `net8.0` | SqlSugarCore 5.1.4.216、Microsoft.Data.Sqlite 10.0.9 | `ProjectService`（双模式持久化 + schemaVersion 迁移）、`SqlSugarRecordRepository`、`RecipeRepository`、`RecentProjectRepository`、`ExcelExportService` |
| **Hmi.Scripting** | `net8.0-windows10.0.19041` | Microsoft.CodeAnalysis.CSharp.Scripting 4.11.0（+Features/Workspaces）、AvalonEdit 6.3.0.90、System.Reactive 6.0.1 | C# 脚本编译/执行/调度、脚本编辑器控件 |
| **Hmi.Agent** | `net8.0` | **无** | AI 自然语言生成控件：`PromptBuilder` + `WidgetSchemaExporter` + `LlmAgentService`（OpenAI 兼容 Chat Completions） |
| **Hmi.Studio** | `net8.0-windows10.0.19041` | Prism.Wpf/Prism.DryIoc 9.0.537、CommunityToolkit.Mvvm 8.4.0、Dirkster.AvalonDock 4.72.1(+Themes.VS2013)、AvalonEdit、NLog | 设计器应用（WinExe） |
| **Hmi.Runtime** | `net8.0-windows10.0.19041` | Prism.Wpf/Prism.DryIoc 9.0.537、NLog | 运行时应用（WinExe） |
| **Hmi.Plugins.Sample** | `net8.0-windows10.0.19041` | Prism.Wpf、CommunityToolkit.Mvvm | 示例插件：演示第三方控件注册（`OutputCounterWidget`） |
| **Hmi.Tests** | `net8.0-windows10.0.19041` | xunit 2.5.3、Microsoft.NET.Test.Sdk 17.8.0、coverlet.collector 6.0.0、Microsoft.Windows.Compatibility 10.0.9 | xUnit 测试（132 个测试文件，1364 用例） |
| **Hmi.ProjectGeneration** | `net8.0-windows10.0.19041` | Hmi.Controls、Hmi.Storage | PLC CSV → 工程生成管线（CLI 与 Studio MCP 共用，无第二套实现） |
| **Hmi.Automation** | `net8.0-windows10.0.19041` | ModelContextProtocol.AspNetCore 2.2.0、Microsoft.Extensions.Hosting 10.0.10、NLog 6.1.3 | 自动化工具实现（离线/联机共用）：`StudioReadTools`、`ScreenImageRenderer`、`LayoutAnalyzer` |
| **Hmi.Mcp** | `net8.0-windows10.0.19041` | ModelContextProtocol 2.2.0、Microsoft.Extensions.Hosting 10.0.10 | MCP 服务端入口（`--offline` 离线只读 / `--http-bridge` 联机桥接） |
| **Hmi.PlcBench** | `net8.0-windows` | Hmi.Core/Drivers/Engine、System.IO.Ports 7.0.0；可选本机 `ShLib.dll` | 真机压测与可靠性验证工具（probe/matrix/reliability/write-latency） |
| **tools/Hmi.Cli**（`hmi.exe`） | `net8.0-windows10.0.19041` | Hmi.Automation、Hmi.Storage | 命令行：`info`/`check`/`layout`/`render`/`studio`/`runtime`/`status` |
| **tools/Hmi.ProjectDoctor** | `net8.0-windows10.0.19041` | Hmi.Storage | 旧格式诊断与确定性升级（`inspect`/`fix`/`prompt`），承载全部旧格式映射知识 |

> `tools/Hmi.ProjectImporter`（PLC 表导入 CLI）是第 18 个 `.csproj`，**不在 `Hmi.slnx`** 中，需单独 `dotnet build`。

依赖方向（Core 不被任何人反向引用；Studio/Runtime 不直接引用 Drivers，驱动经 DI 按设备配置注入）：

```
Hmi.Core ← Controls / Drivers / Engine / Storage / Scripting / Agent / ProjectGeneration / PlcBench / Tests
Hmi.Controls ← Runtime / Studio / Plugins.Sample / ProjectGeneration / tools/Hmi.ProjectDoctor
Hmi.Engine + Hmi.Storage + Hmi.Scripting + Hmi.Drivers ← Runtime
Hmi.Agent + Hmi.Storage + Hmi.Scripting + Hmi.ProjectGeneration ← Studio
Hmi.Automation ← Hmi.Mcp / tools/Hmi.Cli / Studio / Runtime（自动化端点）
```

---

## 4. 领域模型（Hmi.Core）

### 4.1 工程聚合根 `Project`

| 字段 | 类型 | 说明 |
|---|---|---|
| `SchemaVersion` | int | 默认 1，迁移管道依据 |
| `BaseResolution` | `SizeD` | 默认 **1024×768**（单画面 `Screen` 默认同值，可逐画面覆盖） |
| `Devices` / `TagGroups` / `Screens` | List | 设备、变量分组、画面 |
| `AlarmGroups` | `List<AlarmGroup>` | 报警分组（原扁平 `Alarms` 列表已废弃） |
| `SampleGroups` / `Recipes` / `Users` / `Scripts` | List | 采样组、配方组、用户、脚本 |
| `Languages` | `Dictionary<string,string>` | 语言码 → 显示名 |
| `ScriptReferences` | `List<string>` | 脚本引用的第三方 DLL 路径 |
| `Runtime` | `RuntimeSettings` | 运行态参数 |

便捷视图：`AllTags`（跨分组展平）、`AllAlarms`（跨分组展平）、`FindScreen(id)`、`FillTagGroupNames()`（加载后反填 `Tag.GroupName`，使 `FullName` 可用，幂等）。

### 4.2 变量分组与变量

- **变量分组 `TagGroup`**：组名全局唯一，变量名组内唯一；运行时全局 Key = `Tag.FullName` = `分组.变量`。
- **`Tag`**：`Name / DeviceId / Address / DataType / Access / Scan / Scale / Offset / Unit / Comment / InitialValue`，外加 `[JsonIgnore]` 的 `GroupName` 与 `FullName`。
- **虚拟 Tag**：直接地址模式在运行时合成，命名与绑定 key 必须对齐（见 §5.5）。

### 4.3 画面 `Screen`

`Id / Name / ScreenNumber / Width / Height / BackgroundColor / Widgets / MinSecurityLevel / Transition / TransitionMs`。

**分层窗口引用**（所有窗口平等，靠引用决定运行时层级）：`BottomScreenId`、`MiddleScreenId`、`TopScreenId`、`ShowOverlay`、`OverlayColor`。层序：主背景 → Bottom → Middle → 主控件 → 遮罩 → Top（底色永远最下，底层画面压在其上）。引用**只认画面自身**（无工程级默认兜底，见 `ScreenLayerResolver`）。

工具方法 `Screen.GetAllReferencedTagNames(screens)`：收集全部控件引用的变量名/地址（按 `DataSource` 路由，含多值 `TagNames`、`Slices`、`Bindings`，并递归 `GroupContainer` 子控件）——按需轮询的输入。

### 4.4 控件基类 `Widget`

通用 `Id/Name/Visible/Locked/TooltipText/LayerId/TooltipKey`，布局 `X/Y/Width(100)/Height(40)/Rotation/ZIndex`，外观 `Opacity(1)`，安全 `MinSecurityLevel`，行为 `ScriptTriggers`、`Bindings`（`TagBinding`: Property/TagName/Mode）。实现 `INotifyPropertyChanged` 与 `IRotatable`，提供反射式 `DeepClone()`（`byte[]` 深拷贝，如图片 `ImageData`）。

**外观/数据接口**（`Hmi.Core/Model/WidgetInterfaces.cs`）：

| 接口 | 属性 |
|---|---|
| `IHasBorder` | `BackgroundColor` / `BorderBrush` / `BorderThickness` / `BorderRadius` |
| `IHasFont` | `FontFamily` / `FontWeight` / `FontStyle` / `TextAlignment` / `VerticalAlignment` |
| `IHasDataBinding` | `DataSource` / `TagName` / `DirectAddress` / `DirectDataType` / `DirectDeviceId` / `DirectAddressOffset` / `DirectAddressOffsetTag` + 默认方法 `GetBindingKey()` / `EffectiveDirectAddress` / `SetResolvedDirectAddress()` |
| `IHasInteraction` | `IsEnabled` |

`DataBoundWidget`（`Hmi.Controls`）= `Widget + IHasDataBinding` 的中间基类，**运行时按需轮询只扫描 `IHasDataBinding`**，需要 PLC 数据的控件必须继承它。

**直接地址偏移**（数组/多工位复用）：`DirectAddressOffset`（固定元素偏移）+ `DirectAddressOffsetTag`（索引变量）只对 `DataSource=DirectAddress` 生效，最终地址 = 基地址按「偏移 + 索引值」个元素宽度移动，读写/轮询统一走 `EffectiveDirectAddress`。元素宽度换算在 `Hmi.Core/PlcAddressOffset`：位区（X/Y/M/B/S）1 位、Int16/UInt16/Byte/Bool/String/Raw 1 字、Int32/UInt32/Float 2 字、Int64/UInt64/Double 4 字；`X`/`Y` 按八进制进位；西门子 S7 地址数字是字节偏移（字类 ×2，`Byte` ×1）；点位地址（`M0.0`/`D100.5`）与无尾随数字的地址明确报错不偏移。运行时 `Hmi.Engine/AddressOffsetResolver` 每 200ms 解析一次，索引质量非 Good 时沿用上次有效值，地址集合真的变化才重建扫描组（≥300ms 节流）。

### 4.5 报警

`AlarmGroup` 分组承载 `AlarmDef`。`AlarmDef` 支持**变量与直接地址两种数据源**，`GetBindingKey()` 与控件语义一致。条件 `CompareOp`：`Greater / Less / GreaterEqual / LessEqual / Equal / BitOn / BitOff / RateOfChange`。此外支持 `Threshold`、`BitIndex`（位报警）、`Priority`(1–10)、`Message`、`RequiresAck`、`SoundFile`、`Enabled`、`DelayMs`（触发延迟）、`Deadband`（回差防抖）、`DisplayColor`。

### 4.6 其他模型

| 模型 | 要点 |
|---|---|
| `SampleGroup` | 趋势/记录采样组：`TagNames`、`PeriodMs`(1000)、`BufferSize`(3600 环形)、`Store`、`StoreTarget`("SQLite"/"CSV")、`RetentionDays`(30) |
| `RecipeGroup` | 配方组（仓储 `IRecipeRepository`） |
| `User` | PBKDF2+Salt `PasswordHash`；`SecurityLevel`（0 匿名 / 1 操作员 / 5 工程师 / 10 管理员）；`Permission` 位标志：`ViewScreen/EditScreen/WriteTag/AckAlarm/ManageRecipe/SystemConfig/ExitKiosk` |
| `ScriptDef` | 脚本定义（触发类型见 §9） |
| `DeviceConfig` | `PlcType / Host / Port / TimeoutMs / Options / SiemensSeries / InovanceProtocol / InovanceSeries`（`TimeoutMs` 同时作为连接/接收超时，也是断线发现延迟的主要项；原 `RetryCount` 已移除——从未被驱动读取；汇川协议显式选择，选哪个就创建哪个驱动，不静默回退） |
| `RuntimeSettings` | Kiosk/自启/密码退出/隐藏光标/屏保/会话超时/日志与数据目录；**`ShowTitleBar`**（false = 无边框全屏，Ctrl+Alt+F12 呼出系统设置）；分层窗口降级值；**`AddressMergeGap`(5)**、**`WriteSuppressWindowMs`(300)**、**`SampleRetentionDays`(30)**、`ModbusPro`、`AgentSettings` |
| `ModbusProSettings` | 本机 Modbus 内存区：`Enabled`（仅控制是否监听端口供外部主站访问，内存区恒启用）、`Port`(502)、`Station`(1) |
| `AgentSettings` | `Endpoint`(默认 `https://token.sensenova.cn/v1`)、`ApiKey`、`Model`(默认 `sensenova-6.7-flash-lite`)、`AvailableModels`(`sensenova-6.7-flash-lite,deepseek-v4-flash`)、`ApiPath`(`/chat/completions`)、`Temperature`(0.7)、`MaxTokens`(4096)、`MaxHistoryRounds`(10)、`UseStrictJsonMode`(false) |

### 4.7 枚举速查

| 枚举 | 取值 |
|---|---|
| `DataType` | Bool / Byte / Int16 / UInt16 / Int32 / UInt32 / Int64 / UInt64 / Float / Double / String / Raw |
| `ScanClass` | Fast=100ms / Normal=200ms / Slow=500ms / Event=0 |
| `Quality` | Good / Bad / Uncertain / CommError / OutOfService |
| `AccessMode` | ReadWrite / ReadOnly / WriteOnly |
| `PlcType` | XinJE / Inovance / MelsecFx3u / MelsecFx5u / Panasonic / Siemens / ModbusTcp（**7 种**） |
| `DataSourceType` | Variable / DirectAddress |
| `BindingMode` | Read / Write / ReadWrite |
| `ScriptTriggerType` | OnTagChange / OnTimer / OnScreenLoad / OnScreenUnload / OnButtonClick / OnProjectLoad / OnProjectUnload |

---

## 5. 通信层

### 5.1 契约 `IDeviceDriver`（`Hmi.Core/Contracts/IDeviceDriver.cs`）

`DriverId`、`ConnectAsync`、`DisconnectAsync`、`IsConnected`、`LastError`、`Capabilities`、`ReadAsync`、`ReadBatchAsync`、`WriteAsync`、`WriteBatchAsync`，继承 `IAsyncDisposable`。

配套值类型：

```csharp
readonly record struct TagValue(string TagId, DataType DataType, object? Raw, Quality Quality, DateTime Timestamp);
readonly record struct TagRef(string TagId, string Address, DataType DataType, int Length = 1);
readonly record struct DriverCapabilities(bool SupportsBatchRead = true, int MaxBatchSize = 256,
                                          bool SupportsBlockRead = false, bool SupportsSubscription = false);
```

`TagValue.TagId` 即变量全局 Key（分组.变量名；虚拟 Tag 为复合 key）。

### 5.2 SimDriver（离线模拟）

内部值仓库 + 5 种可配置行为：`FixedBehavior`、`RandomWalkBehavior(min,max,step)`、`IncrementBehavior(step,max)`、`ToggleBehavior(periodTicks)`、`SineBehavior(amplitude,period,offset)`；支持**跨变量联动求值**（`Targets`: 目标变量 → 固定值），用于开发/演示/测试，无需 PLC。

### 5.3 真实 PLC：`HmiPlcFactory` + `HslDeviceDriver`

- `HmiPlcFactory.Create(PlcType, DeviceConfig)` 返回 HslCommunication 的 `IReadWriteNet`；**新增品牌只需加枚举 + 一个 `switch` case**，引擎与 UI 层零改动。
- `HslDeviceDriver` 把 `IReadWriteNet` 适配为 `IDeviceDriver`：按 `DataType` 分派到强类型读写，每次读写 try/catch，失败置质量位而非抛异常（单个坏点不影响同批其他点）。

### 5.4 SHModbusPro（本机内存区 + Modbus TCP）

`Hmi.Drivers/ShModbusPro/`：`ShModbusProDataPool`（内存池，X/Y 位区各 1M、M 位区与 D 字区 24 位满量程，X/Y 八进制）、`ShModbusProServer`（监听 502，供 PLC/上位机访问）、`ShModbusProClient`。
**数据池与 Server 生命周期解耦**：Server 启动失败（端口占用）只降级，绝不影响内存池与本机读写。Runtime 的本机变量（`LocalMemory.DeviceId`，恒注册）经此通道读写，因此无需 PLC 也能跑通"写入→读回→刷新"闭环。

### 5.5 两项关键通信优化

| 参数 | 默认 | 作用 |
|---|---|---|
| `AddressMergeGap` | 5 words | 同设备同寄存器类型、地址间隔 ≤ 此值的 `TagRef` 自动合并为块读（对齐威纶通 EBPro 的"PLC 地址整段间隔"），0 = 禁用。**取值须 ≥ 实际地址跳距**，否则开了合并等于没开（2026-09-22 真机实测：跳距 4 字的变量集在 gap=1 下完全不合并；连续 1000 变量、gap≥1 时每轮读取 165 ms → 3.8 ms） |
| `WriteSuppressWindowMs` | 300 ms | 写入后在此窗口内抑制轮询读回值写入缓存，避免 PLC 未处理完时旧值回冲 UI；`TagCache.SetWithSuppress` |

### 5.6 历史采样与降采样（历史趋势的数据底座）

| 项 | 取值 | 说明 |
|---|---|---|
| 落盘周期 | 5 s / 批 | `TrendBuffer.FlushLoopAsync` 差量批量写 `SampleRecord`（失败整批重试，游标只在成功后推进） |
| 保留期 | `RuntimeSettings.SampleRetentionDays` = 30（≤0 = 不清理） | 运行端**启动时**执行一次 `DeleteSamplesBeforeAsync`，只删采样表，不动报警历史与事件日志 |
| 降采样 | SQL 侧按时间桶取 min/max（`QuerySamplesDownsampledAsync`） | 桶数 = `maxPoints/2`，每桶最多回 2 点；`maxPoints` 由控件宽度推导（120..2000），保证返回行数受控且保住毛刺形态 |
| 时间口径 | 采样表存 Unix 秒、控件属性用本地 `DateTime` | 换算统一走 `Hmi.Core.UnixTime`（`Unspecified` 按本地解释），曲线整体偏一个时区差的缺陷由单测钉住 |
| 刷新节奏 | 窗口 ≤1 h 每秒复查、更长每 5 s；纯历史区间（结束时间在过去）查一次即停 | 运行端 tick 内只套用缓存样本，查库在 `Task.Run` 里跑（Microsoft.Data.Sqlite 的异步 API 实际同步执行，不能在 UI 线程上等） |

**实测（2026-09-23，MCPAuto 工程 / SQLite 无 `(Tag,Ts)` 索引）**：单变量、1 小时窗口（约 1000 行）**22 ms**；
12 天窗口（**28.8 万行**）**约 0.5 s**，返回点数 670（`maxPoints=800`）与 170（`maxPoints=200`）——
**耗时由"匹配行数"决定，与返回点数无关**（返回行数始终受 `maxPoints` 约束）。
保留期清理在 28.9 万行表上启动时约 290 ms（`DELETE ... WHERE Ts < cutoff` 为全表扫描）。
需要更快的长跨度查询时再加 `(Tag, Ts)` 复合索引或改成按天分表；当前口径下 12 天/0.5 s 仍在可接受范围。


---

## 6. 运行时引擎（Hmi.Engine）

**数据流**：

```
PLC/硬件 → HslDeviceDriver.ReadBatchAsync(TagRef[])
  → TagValue[]（各自带 Quality）
    → DeviceManager（连接生命周期 + 重连状态机，按 DeviceConfig 缓存驱动实例）
      → TagCache.Update(key, TagValue)   // INotifyPropertyChanged，WPF 绑定自动刷新
        → Channel<BatchUpdate> 发布
          ├→ AlarmEvaluator（条件评估 → 触发/清除 → AlarmService → SqlSugar 持久化）
          └→ TrendBuffer（环形缓冲 → 纯 WPF 自绘实时曲线 / 每 5 秒批量落盘，供历史趋势回看）
```

- **`PollEngine`**：按「设备 + 扫描类」分组成 `ScanGroup`，每组独立 `PeriodicTimer` 循环，组间互不阻塞。
- **`TagCache`**：会话内唯一真相源，`SetWithSuppress` 实现写入抑制。
- **`AlarmEvaluator` / `AlarmService`**：支持触发延迟、回差、位报警、优先级着色、确认与历史入库；冷启动期由 Runtime 的 UI timer（200ms）周期性兜底刷新报警条/列表，避免"报警已存在但 UI 不显示"。
- **`TrendBuffer`**：内存环形缓冲，供实时曲线；历史回放走 Storage。
- **`RecipeManager`**：配方下载/上传，写入后变量值更新。
- **`AuthService`**：PBKDF2 校验 + `Permission` 位判定（含画面级 `MinSecurityLevel`）。
- **`LocalizationService`**：JSON 键值多语言，运行时切换。
- **`KioskLockService`**：锁键、防退出（需权限 `ExitKiosk`）、屏保。
- **`SimSceneManager`**：离线模拟场景配置与启停（Studio 侧 `SimSceneDialog` 编辑）。
- **`ProjectChecker`**：工程合法性检查（Studio 的 `CheckReportDialog` 展示）。
- **`PerformanceMonitor`**：运行期性能计数（Runtime 的 `PerfPanel` 展示）。

---

## 7. 渲染与控件体系（Hmi.Controls）

### 7.1 单一渲染路径

`IScreenRenderer.Render(Widget, bool designMode) → FrameworkElement`。`ScreenRenderer` 内部**按注册表查表分派**：

```csharp
var schema = _registry.GetSchema(widget);          // string discriminator 查表
if (schema?.RenderFactory is null) throw new InvalidOperationException(...);  // 不再静默画灰块
return schema.RenderFactory(this, widget, designMode);
```

`RenderFactory` 签名 = `Func<ScreenRenderer, Widget, bool, FrameworkElement>`（渲染器实例入参，复用其实例本地化 `T()` 与 `SafeDesign`）。`Render(Screen)` / `RenderLayer` 跳过 `Widgets` 中的 null 元素（未知 `$type` 反序列化返回 null）。

公共外观由 `ApplyCommon` + `EnsureBorderRadius` 统一应用（`IHasBorder` 控件只声明数据）。

### 7.2 注册表 `WidgetRegistry`

- 主键是 **string discriminator**（非封闭枚举）；`WidgetType` 枚举降级为内置控件常量别名（`nameof(WidgetType.X)` 生成 discriminator，旧工程 `$type` 逐字不变）。
- API：`Register/RegisterSchema/RegisterWidget<T>`（一步完成 JSON 多态 + Schema + 渲染工厂 + 可选 `ValueUpdater`）、`Get/GetDiscriminator/GetSchema(string|Type|Widget)/GetSchemaByFullName/GetAllSchemas/GetCategories`；静态懒加载 `WidgetRegistry.Default` 兜底。
- `SchemasChanged` 事件：注册表变化驱动 UI 重建（**Prism 顺序是 `RegisterTypes → CreateShell → InitializeModules`，在构造函数里快照控件列表的 UI 必须订阅本事件，否则插件控件永不显示**）。
- `WidgetSchema.ValueUpdater`（`Action<FrameworkElement, Widget, string? bindingKey, IReadOnlyDictionary<string, TagValue>>`）：Runtime `UpdateWidgetValue` 的 switch `default` 分支回退查表调用，插件控件无需改 Runtime 主体即可参与 200ms 刷新。
- 序列化口径：`$type` 恒为 `WidgetJsonConverter.ComputeDiscriminator(Type)`（类名去 `Widget` 后缀）；`RegisterWidget<T>` 同时登记该名与自定义名，避免"保存成功、重载丢控件"。

### 7.3 内置控件清单（53 种，9 大类）

| 分类 | 数量 | 控件 |
|---|---|---|
| 基础图元 | 9 | 直线、矩形、椭圆、图片、组容器、表格、折线、多边形、圆弧 |
| 系统 | 9 | 画面跳转、弹出窗口、位状态设置、报警列表、报警条、历史报警、事件列表、用户登录、配方调用 |
| 输入类 | 8 | 按钮、数值控件、文本输入、开关、下拉选择、滑动条、软键盘、功能键 |
| 指示类 | 7 | 文本标签、指示灯、多态灯、动态文本、滚动标签、状态图片、键盘显示 |
| 数据显示 | 5 | 柱状图、时钟、表盘时钟、LED 数字、波形图 |
| 图表 | 5 | 实时曲线、历史曲线、仪表盘、液位图、饼图 |
| 工业设备 | 5 | 鼓风机、传送带、瓶子/液罐、温度计、切换开关 |
| 样式美化 | 3 | 进度条、步骤条、圆角面板 |
| 多媒体 | 2 | 音频播放（已落地）、视频播放（占位，见 F04 多路视频） |

> 说明：JSON 多态侧共 **53** 条注册，**无别名**（旧名 `ScrollText` 已不再注册，由 `Hmi.ProjectDoctor` 改名升级到 `ScrollLabel`）。控件数据类集中在 `Hmi.Controls/Widgets/`（按分类分文件 + `NumericWidget.cs`、`NumericKeypadEditor.cs`、`ScreenKeyboardLogic.cs`）。

### 7.4 属性面板

`WidgetSchema` 声明属性定义，面板反射生成（`PropertyDef` + `WidgetEditorAttribute`），无需为每种控件写专用编辑器。基类属性（X/Y/Width/Height…）由 `widgetBasePropNames` 统一剔除后走通用分组。

### 7.5 扩展新控件

内置控件：加控件数据类 → 在 `WidgetTypes.cs` 注册 → 在 `WidgetRegistry.CreateDefault()` 注册 Schema/RenderFactory → 若带数值则在 Runtime `UpdateWidgetValue` 加 case → 补测试。
插件控件（不改本仓库主体）：见 `插件控件开发指南.md` 第五节「插件作者速查」5 步。

---

## 8. HmiStudio（设计器）

**框架**：Prism.Wpf + Prism.DryIoc（Region / EventAggregator / IDialogService / IModule）+ CommunityToolkit.Mvvm 源生成器 + AvalonDock 停靠。

**主界面面板**：工具箱、属性面板、工程树、绑定面板、脚本编辑器（AvalonEdit）、AI 助手面板（`AgentPanelView`）、输出窗口、设计画布（`Views/DesignCanvas/`，自绘 Canvas，**不走 Prism Region**）。

**对话框（20 个）**：变量管理、设备管理、画面管理、画面属性、报警配置、配方管理、脚本管理、翻译管理、系统设置、ModbusPro 设置、自动化服务(MCP) 设置、离线模拟场景、Tag 选择器、新建工程、检查报告、方案/工程列表、输入对话框、用户管理、工程格式诊断、帮助（F1）。

**其他机制**：
- Undo/Redo：`IUndoableCommand` + `UndoRedoManager`，批量操作用 `GroupUndoCommand`。
- 保存前校验：直接地址控件未选目标设备、地址偏移配置问题（变量模式误配 / 索引变量不在变量表 / 基地址不可偏移）时日志 + 状态栏警告（穿透 `GroupContainer` 深遍历），不阻断。
- 占位控件：2 种"功能开发中"控件被 `DevWipTypes` 拦截并提示（视频播放器 / 配方调用）；音频播放器已落地，网页浏览器已按决策整体移除。

---

## 9. 脚本系统（Hmi.Scripting）

- 引擎：`CSharpScriptEngine`（Roslyn `Microsoft.CodeAnalysis.CSharp.Scripting`）+ `ScriptReferenceResolver`（第三方 DLL 引用）+ `TagWrapperGenerator`（生成强类型变量包装）+ `ScriptExecutor` + `ScriptScheduler`。
- 触发类型（`ScriptTriggerType`）：变量变化 / 定时 / 画面加载 / 画面卸载 / 按钮点击 / 工程加载 / 工程卸载；控件侧通过 `Widget.ScriptTriggers` 绑定脚本 ID。
- 编辑器：AvalonEdit（`Hmi.Scripting/Editor/`），编译错误输出到输出窗口（可点击跳转尚未实现，见 TODO §3）。
- 脚本编辑器多标签页、代码模板片段系统尚未实现（TODO §1、§2）。

---

## 10. HmiRuntime（运行时）

**启动**：`App.xaml.cs`（Prism）→ DI 注册（含 `WidgetRegistry`、`ConfigureModuleCatalog` 挂载插件模块）→ `StartupWindow` 选工程 → 加载 → 连接驱动 → 启动 `PollEngine` → 渲染起始画面。

**关键能力**：

| 能力 | 实现要点 |
|---|---|
| 分层画面 | 底层/中层/顶层 + 半透明遮罩，`RenderLayered()`：背景 Rectangle(`IsHitTestVisible=false`) + 控件 Canvas(`Background=null`) |
| 自适应缩放 | 画面按设计尺寸渲染，外层 `Viewbox`（`Stretch=Uniform`、`StretchDirection=Both`）等比铺进窗口；`ScreenHost`/`DesignRoot` 仍是设计尺寸（截图与 MCP 坐标口径不变），弹窗在同一 `DesignRoot` 内随画面缩放，浮动数字键盘固定 1:1；比例不一致时留主题背景色边、不出滚动条 |
| 画面导航 | 控件级跳转（**不用 Prism Navigation**）；`ScreenHost.Children.Clear()` 前必须先 `CloseNumericInput()` |
| 数值输入 | 浮动小键盘（300×388，跟随触发控件：下方优先→上方翻转→边界夹取，标题栏可拖动）+ 面板 ←→ 软键 + **外接键鼠直通**（`Window_PreviewKeyDown` → 就地编辑，实时校验标红、Enter 提交、Esc 放弃）。编辑状态机在 `NumericKeypadEditor`（纯逻辑，可单测） |
| 文本输入 | `KeyboardOverlay`（底部停靠软键盘） |
| 报警 | 报警条 + 报警列表，200ms UI timer 兜底刷新，避免冷启动漏显 |
| 断线重连 | 半透明"通信中断"覆盖层 + 后台自动重连 |
| 运维面板 | `LogViewer`、`PerfPanel`、`SimValuePanel`、`SystemConsoleWindow`、`LanguageSelector` |
| Kiosk | `KioskLockService` 锁键、密码退出、隐藏光标、屏保 |

**运行时刷新铁律**：`UpdateWidgetValue` 的 switch 命中首个 case 即 break——**换实现必须整块替换旧 case**，重复 case 会让新逻辑成为永不执行的死代码。

---

## 11. 持久化（Hmi.Storage）

- **双模式**：开发期 = 文件夹多 JSON（Git 可 diff）；分发期 = `.hproj`（整体 `ZipFile` 打包，当前**无加密**；AES-256-GCM + PBKDF2 方案已评估，2026-09-22 决定不实施）。
- `schemaVersion` 迁移管道，保证新旧工程兼容。
- `SqlSugarRecordRepository`（SQLite）落库报警历史、采样记录、事件/审计日志；换 SQL Server/MySQL 仅改连接配置。
- `ExcelExportService`：变量表等导出。
- `RecentProjectRepository`：最近工程列表。

---

## 12. AI Agent（Hmi.Agent）

- OpenAI 兼容 Chat Completions；`PromptBuilder` + `WidgetSchemaExporter`（**白名单模式**，仅导出经过测试的稳定控件）构建提示词；`LlmAgentService` 负责流式请求与响应解析（`StripCodeFences` 剥离代码块，`UseStrictJsonMode` 默认关闭以兼容 SenseNova 轻量模型）。
- 配置存 `RuntimeSettings.AgentSettings`（见 §4.6）。
- Studio 侧 `AgentPanelView` / `AgentPanelViewModel` 提供对话式生成控件。
- 详细设计见 `技术方案_AI_Agent功能.md`。

---

## 13. 构建、测试与运行

```bash
dotnet build -m:1            # 必须 -m:1：并行会触发 WPF _wpftmp 竞态
dotnet test                  # xUnit，1364 用例
dotnet test --filter "FullyQualifiedName~CoreModelTests"   # 单测类/方法过滤
dotnet build Hmi.Studio/Hmi.Studio.csproj                  # 单项目构建
```

**基线（2026-12-05）**：0 错误 / 0 警告 / **1364 测试全通过**。

**测试约定**：
- 全部用 `SimDriver`，无需真实 PLC。
- **xUnit 默认 MTA**：创建 WPF 元素必须用 `RunInSta(Action)` 包裹（专用 STA 线程 + 异常回传），范例 `Hmi.Tests/FindTaggedChildTests.cs`。
- `Hmi.Tests` **已引用** Hmi.Studio / Hmi.Runtime：对话框、MCP 工程路径、CLI 集成等用例需要真实宿主类型；纯逻辑测试仍优先放在下层项目（如 `NumericKeypadEditor` 在 `Hmi.Controls`）。
- Runtime 输出路径指向 `..\Hmi.Studio\bin\$(Configuration)\`（VS 开 Studio 时可能文件锁）。

---

## 14. 已知限制与后续方向

统一登记在 `TODO.md`；其中架构路线图编号（F01–F27）为排期唯一权威。当前要点：

| 项 | 状态 |
|---|---|
| 控件渲染/注册插件化 | ✅ 已完成（`插件控件开发指南.md`） |
| 工程加密（AES-256-GCM + PBKDF2） | 已决定不做（2026-09-22）；工程文件按机密资料自行保管 |
| 性能压测（5000 变量基线） | ✅ 已完成（2026-09-22）：首轮填充 260 ms / 稳态 175.4 ms / 28,507 点·秒⁻¹（`Hmi.Tests/PerformanceBaselineTests`） |
| OPC UA / MQTT | 未做（F17） |
| CI 门禁（零警告 + 覆盖率门槛） | ✅ 已完成（2026-09-22，F12/F13/F14）：全解决方案告警 0，行覆盖率门槛 48% |
| 控件属性面板 Width/Height 默认值 | 硬编码 100/40，与各控件自定义初始尺寸不一致 |
| Image 控件 Icon 模式字体渲染 | ✅ 已修复（2026-09-23）：`FontAwesomeFonts` 统一加载入口 + 28 条回归用例 |
| SHModbusPro 端口被占用 | 仅降级无弹窗提示 |
