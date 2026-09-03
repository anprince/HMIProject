---
name: M1-phase-completion-plan
overview: 根据M1阶段代码审查结果，按依赖关系分6个Phase补全M1全部7个子任务（M1-1~M1-7），达到门禁G1：Studio可拖控件/绑变量/存工程；Runtime可连接PLC/刷新变量/画面正常。
todos:
  - id: phase1-engine
    content: Phase 1 Engine补全：新增BatchUpdate数据类、TagCache加INotifyPropertyChanged+Set()+Scale/Offset变换、DeviceManager加GetOrCreate工厂+重连状态机(指数退避)、PollEngine加标签分组算法+Channel发布管线、AlarmEvaluator/TrendBuffer改为订阅Channel、补充EngineTests(6个新测试)
    status: completed
  - id: phase2-hsl
    content: Phase 2 Hsl小修：HslDeviceDriver.ReadAsync补全Int64/Byte/String/UInt64/Raw分支、WriteBatchAsync去阻塞改为await
    status: completed
    dependencies:
      - phase1-engine
  - id: phase3-controls-schema
    content: Phase 3 WidgetSchema：新增WidgetSchema类(PropertyDef属性定义+DisplayName/Category/EditorType+RendererFactory)、WidgetRegistry扩展关联Schema和渲染器工厂
    status: completed
    dependencies:
      - phase1-engine
  - id: phase4-studio-mvvm
    content: Phase 4 Studio MVVM重构：新建Shell.xaml+DockPanelSuite+Region停靠面板、CanvasViewModel(缩放/网格/吸附)、ToolboxViewModel(分组拖拽)、PropertyPanelViewModel(WidgetSchema驱动动态可编辑属性面板)、BindingPanelViewModel、ProjectTreeViewModel、Command模式撤销重做(5种Command)、变量表/设备配置/画面管理三个Dialog、引入CommunityToolkit.Mvvm
    status: completed
    dependencies:
      - phase3-controls-schema
  - id: phase5-runtime
    content: Phase 5 Runtime对接：DI容器注入IScreenRenderer/PollEngine/DeviceManager、从命令行参数加载真实工程(.hproj)、触摸事件(TouchDown/Manipulation)、软键盘集成(ScreenKeyboard弹出)、画面跳转(NavigateTo)、修复DeviceManager双重实例
    status: completed
    dependencies:
      - phase4-studio-mvvm
      - phase2-hsl
  - id: phase6-e2e
    content: Phase 6 端到端联调：Studio建工程→加设备→建变量→拖控件→绑定变量→保存、Runtime加载工程→连接SimDriver→启动PollEngine→刷新画面变量→写变量验证、新增M1_EndToEndTests集成测试、验证门禁G1
    status: completed
    dependencies:
      - phase5-runtime
---

## 用户需求

根据《执行计划_M0-M4.md》和《技术方案_HMI监控软件.md》，完成M1阶段全部7个子任务（M1-1到M1-7），达到门禁G1。

## 门禁 G1 验收标准

- Studio 可拖控件到画布、可绑定变量、可保存/加载工程
- Runtime 可连接真实或模拟PLC、刷新变量、画面正常显示

## M1 阶段 7 个子任务内容

| 任务 | 内容 |
| --- | --- |
| M1-1 | Engine: ScanGroup/TagCache/Channel/重连状态机 |
| M1-2 | Hsl: HmiPlcFactory + HslDeviceDriver + 5种网口PLC 补齐 |
| M1-3 | Controls: IScreenRenderer + WidgetSchema + MVP控件20种 |
| M1-4 | Studio: 画布/拖拽/属性面板/绑定面板/撤销重做 |
| M1-5 | Runtime: 加载/全屏/触摸/软键盘/跳转 |
| M1-6 | 变量表/设备配置/画面管理对话框 |
| M1-7 | 端到端联调1台PLC |


## 技术栈

- .NET 8 LTS（Core/Engine/Storage/Drivers: net8.0；Controls/Studio/Runtime/Drivers.Hsl: net8.0-windows）
- WPF + Prism.Wpf + Prism.DryIoc（UI框架与MVVM基础设施）
- CommunityToolkit.Mvvm（ViewModel源码生成器）
- HslCommunication v12.9.1（PLC通信）
- DockPanelSuite v3.1.1（Studio停靠面板）
- NLog v6.1.3（日志）
- xUnit（测试）

## 实现方案

### 总体策略

按依赖关系分6个Phase顺序推进，每个Phase产出一个可编译的增量版本。Engine补全先行（Phase 1），Controls Schema次之（Phase 2），随后Hsl小修与Studio重构并行（Phase 3-4），Runtime对接（Phase 5），最后联调（Phase 6）。

### Phase 1: Engine 核心补全（M1-1）

**1.1 新增 BatchUpdate 数据类**
在 `Hmi.Engine/` 新增 `BatchUpdate.cs`，定义轮询结果管道数据载体：

- 字段：DeviceId (string)、Values (TagValue[])、Timestamp (DateTime)
- 技术方案 §7.2 要求通过 `Channel<BatchUpdate>` 解耦轮询与报警/趋势消费

**1.2 TagCache 补全**

- 实现 `INotifyPropertyChanged` 接口，每次 `UpdateBatch` 或 `Set` 后触发 `PropertyChanged`
- 添加 `Set(string tagId, object value)` 单点写入方法，支持控件写回值更新缓存
- 在 `UpdateBatch` 中应用工程量变换：`Value = Raw * Tag.Scale + Tag.Offset`（需传入 Tag 集合或在 Cache 内维护 Tag 元数据映射）
- 新增 `TagMeta` 内部记录（Scale/Offset），在 Configure 时注册

**1.3 DeviceManager 补全**

- 添加 `GetOrCreate(DeviceConfig config)` 工厂方法：先查缓存，未命中则根据 PlcType 创建对应驱动并缓存
- 添加重连状态机：枚举 `ConnectionState { Disconnected, Connecting, Connected, Failed }`
- 实现指数退避重连：1s→2s→4s→8s→16s（最大30s），连接成功重置
- 添加 `ReconnectAsync(string deviceId)` 后台任务

**1.4 PollEngine 补全**

- 添加 `Configure(Project project)` 方法：遍历 `project.Tags`，按 `(DeviceId, ScanClass)` 分组生成 `ScanGroup` 列表
- 添加 `Channel<BatchUpdate>` 生产者写入：每个扫描周期结果写入 Channel
- 保持现有 PeriodicTimer 分组循环架构

**1.5 AlarmEvaluator / TrendBuffer 对接 Channel**

- AlarmEvaluator 改为订阅 Channel.Reader 后台消费模式（替代手动 Evaluate 调用）
- TrendBuffer 改为订阅 Channel.Reader 后台消费模式（替代手动 Add 调用）
- 新增 `IPipelineConsumer` 接口统一订阅模式

**1.6 补充 EngineTests**

- 新增 TestBatchUpdate：验证 BatchUpdate 序列化和数据完整性
- 新增 TestTagCacheNotify：验证 INotifyPropertyChanged 触发
- 新增 TestTagCacheTransform：验证 Scale+Offset 工程量变换
- 新增 TestDeviceManagerFactory：验证 GetOrCreate 工厂和重连状态机
- 新增 TestPollEngineGrouping：验证标签分组算法
- 新增 TestChannelPipeline：验证 Channel P-C 管线

### Phase 2: Hsl 小修（M1-2）

**2.1 ReadAsync 补全 DataType 分支**
在 `HslDeviceDriver.ReadAsync` switch 中补全：

- Int64 → ReadInt64Async，UInt64 → ReadUInt64Async
- Byte → ReadByteAsync，String → ReadStringAsync
- Raw → 通过 ReadAsync(address, ushort length) 读取原始字节

**2.2 WriteBatchAsync 去阻塞**
将 `WriteAsync(...).Result` 改为 `await WriteAsync(...)`，方法签名改为 `async Task<int>`。

### Phase 3: Controls WidgetSchema（M1-3）

**3.1 新增 WidgetSchema 类**
在 `Hmi.Controls/` 新增 `WidgetSchema.cs`：

- 属性：WidgetType (string)、DisplayName (string)、Category (string)、DefaultWidth/DefaultHeight
- `PropertyDef` 列表：PropertyName、DisplayName、Category、EditorType (TextBox/ComboBox/CheckBox/ColorPicker/NumericUpDown)、DefaultValue、IsBindable、BindingTarget
- `RendererFactory`：`Func<Widget, FrameworkElement>` 委托

**3.2 WidgetRegistry 扩展**

- 注册时同时关联 WidgetSchema，替代当前仅类型映射
- 添加 `GetSchema(string widgetType)` 方法供 Studio 属性面板查询
- 从现有 `ScreenRenderer` 的 switch 中提取各 Widget 的渲染逻辑到对应 `RendererFactory` 委托

### Phase 4: Studio MVVM 重构（M1-4 + M1-6）

**4.1 Shell.xaml 搭建**

- 新建 `Views/Shell.xaml` 和 `ViewModels/ShellViewModel.cs`
- 使用 DockPanelSuite 实现可停靠布局（左工具栏、中画布、右属性面板、底输出）
- 定义 Prism Region：「ToolboxRegion」「CanvasRegion」「PropertyRegion」「ProjectTreeRegion」「OutputRegion」
- 将原 MainWindow 内容迁移到 CanvasRegion 内的 UserControl
- App.xaml.cs CreateShell 改为返回 Shell

**4.2 CanvasViewModel**

- 新建 `ViewModels/CanvasViewModel.cs`，继承 `BindableBase`
- 属性：`Screen`（当前编辑的画面）、`SelectedWidget`、`ZoomLevel`、`ShowGrid`、`SnapEnabled`
- 命令：`AddWidgetCommand`、`DeleteSelectedCommand`、`ZoomInCommand`、`ZoomOutCommand`
- 画布缩放：`LayoutTransform` + `ScaleTransform`，滚轮缩放
- 网格/吸附：绘制背景网格线，拖拽时 Snap 到网格点

**4.3 ToolboxViewModel**

- 新建 `ViewModels/ToolboxViewModel.cs`
- 控件箱分组（图元/指示/输入/数据显示/功能），使用 CategorizedDataTemplate
- 拖拽时显示预览（半透明控件跟随鼠标）

**4.4 PropertyPanelViewModel**

- 新建 `ViewModels/PropertyPanelViewModel.cs`
- 选中 Widget 时，从 `WidgetRegistry.GetSchema()` 获取属性定义列表
- 动态生成编辑控件：TextBox（文本/数字）、ComboBox（枚举/下拉）、CheckBox（布尔）、ColorPicker（颜色）
- 使用 `[ObservableProperty]` 双向绑定，修改即时应用并 PushUndo

**4.5 BindingPanelViewModel**

- 新建 `ViewModels/BindingPanelViewModel.cs`
- 读取 `Project.Tags` 列表供下拉选择
- 显示当前选中 Widget 的可绑定属性列表（从 WidgetSchema.PropertyDef.IsBindable 获取）
- 选择 Tag + 选择属性 → 创建 TagBinding 关联

**4.6 ProjectTreeViewModel**

- 新建 `ViewModels/ProjectTreeViewModel.cs`
- TreeView 分组：画面、变量表、设备配置、报警、配方、用户
- 双击/右键菜单打开对应管理对话框

**4.7 Command 模式撤销重做**

- 新建 `Commands/` 目录，实现 IUndoCommand 接口
- AddWidgetCommand / DeleteWidgetCommand / MoveWidgetCommand / ResizeWidgetCommand / PropertyChangeCommand
- UndoManager 维护操作栈（50步限制），替换现有全量快照方式

**4.8 对话框（M1-6）**

- `Views/Dialogs/VariablesDialog.xaml` — DataGrid 增删改变量列表
- `Views/Dialogs/DeviceDialog.xaml` — PlcType下拉+Host+Port+超时+连接测试按钮
- `Views/Dialogs/ScreensDialog.xaml` — 画面列表+新建/删除/重命名/设置启动画面

**4.9 CommunityToolkit.Mvvm 引入**

- 在 Hmi.Studio.csproj 中添加 `CommunityToolkit.Mvvm` NuGet 引用
- 所有 ViewModel 使用 `[ObservableProperty]` 和 `[RelayCommand]` 源码生成器

### Phase 5: Runtime 对接（M1-5）

**5.1 DI 集成**

- 在 `RegisterTypes` 中注册 `IScreenRenderer → ScreenRenderer`、`PollEngine`（Transient）
- 从 DI 容器获取所有服务，替代 MainWindow 中手动 new
- 删除 MainWindow 中的本地 `DeviceManager` 实例，改用 DI 注入的单例

**5.2 加载真实工程**

- MainWindow 构造函数中调用 `IProjectService.LoadAsync(projectPath)` 替代 `BuildDemoScreen()`
- 项目路径通过命令行参数 `args[0]` 传入，默认使用 Demo 内置工程
- 根据 `Project.StartScreenId` 渲染起始画面

**5.3 触摸事件**

- 在 MainWindow 上启用 `IsManipulationEnabled="True"`
- 处理 `TouchDown`、`TouchMove`、`TouchUp` 事件映射到控件交互
- 禁用 `Stylus.IsPressAndHoldEnabled` 和 `Stylus.IsFlicksEnabled`
- 空闲检测改为同时监听 `TouchDown` + `StylusDown` + `MouseMove`

**5.4 软键盘集成**

- 在 ScreenRenderer 中添加 `ScreenKeyboardWidget` 的 case，渲染可点击键盘 UI
- Runtime 中检测 TextBox/NumericUpDown 获焦时弹出软键盘面板
- 支持数字键盘和全键盘两种模式（通过 IsNumeric 属性切换）

**5.5 画面跳转**

- 在 Runtime 中维护 `Dictionary<string, Screen>` 画面字典
- `ScreenJumpWidget` 的 Button 添加 Click 事件：`NavigateTo(TargetScreenId)`
- NavigateTo 实现：切换当前渲染的 Screen，重新调用 Renderer.Render

### Phase 6: 端到端联调（M1-7）

**6.1 Studio 完整流程**

- 新建工程 → 添加设备(SimDriver) → 新建变量(Temperature/Motor_Run) → 拖控件到画布 → 属性面板编辑 → 绑定变量 → 保存

**6.2 Runtime 完整流程**

- 加载工程 → 连接 SimDriver → 启动 PollEngine → 刷新画面数值 → 点击按钮写变量 → 确认变量更新回显

**6.3 补充端到端集成测试**

- 在 Hmi.Tests 新增 `M1_EndToEndTests.cs`，覆盖 Studio 构建工程→Runtime 加载运行→验证变量闭合回路

## 实施注意事项

1. 每完成一个 Phase 立即 `dotnet build` 验证编译，有错即修
2. 每完成一个 Phase 立即 `dotnet test` 确认回归通过
3. 修改 IDeviceDriver 等接口时需要同步更新所有实现类（SimDriver/HslDeviceDriver）和测试
4. 新增 CastleDynamicProxy 拦截器记录属性变更日志（可选，使用 NLog）
5. 所有新增/修改文件需在 .csproj 中确认已注册