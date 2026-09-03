---
name: M0-phase-completion-plan
overview: 审阅M0阶段任务与现有代码，整理未完成功能，制定完成计划。重点：Prism容器注册补全、Runtime Prism对接、驱动契约对齐、测试补充。
todos:
  - id: prism-runtime-app
    content: 将Hmi.Runtime/App.xaml.cs基类从Application切换为PrismApplication，实现CreateShell和RegisterTypes方法，注册Engine/Storage/Drivers核心服务
    status: completed
  - id: prism-studio-register
    content: 填充Hmi.Studio/App.xaml.cs的RegisterTypes方法体，以Singleton注册IProjectService→ProjectService、DeviceManager、TagCache等服务
    status: completed
  - id: driver-capabilities-align
    content: 对齐DriverCapabilities record struct：添加MaxBatchSize/SupportsBlockRead/SupportsSubscription字段，同步更新所有构造处
    status: completed
  - id: driver-interface-align
    content: 对齐IDeviceDriver契约：修改属性名DriverId、ConnectAsync签名、ReadBatchAsync返回类型、添加IAsyncDisposable，同步更新SimDriver/HslDeviceDriver/DeviceManager/PollEngine/Demo及全部测试
    status: completed
    dependencies:
      - driver-capabilities-align
  - id: nlog-config-class
    content: 在Hmi.Core新增Logging/NLogConfig.cs，封装程序化NLog初始化、日志级别动态切换、日志路径设置方法
    status: completed
  - id: test-coverage-gap
    content: 补充测试：CoreModelTests增加模型JSON序列化往返和工程量变换测试，新增SimDriverTests覆盖SimLink联动和Tick自动更新，扩写StorageTests对象图完整性比较
    status: completed
    dependencies:
      - driver-interface-align
---

## 用户需求

根据《执行计划_M0-M4.md》和《技术方案_HMI监控软件.md》，对M0阶段（地基）任务进行全面审阅，对比现有代码实现，识别未完成或未实现的功能，并制定详细的完成计划以确保M0门禁全部达标。

## 当前状态摘要

- **构建状态**：dotnet build 0错误通过
- **测试状态**：24/24测试全部通过
- **已完成**：M0a-1（解决方案）、M0a-2（核心模型/契约/枚举）、M0a-4（核心单元测试）、M0b（存储层双模式序列化+迁移）、M0c（SimDriver+Demo+集成测试）
- **未完成**：M0a-3（Prism容器注册扩展、NLog配置类）、IDeviceDriver契约与技术方案未对齐

## 核心待完成功能

1. **Prism DI容器注册**：Hmi.Studio的RegisterTypes方法体为空，Hmi.Runtime未使用PrismApplication，缺少ModuleCatalog/EventAggregator/IDialogService集成
2. **IDeviceDriver契约对齐**：当前代码与《技术方案》§4.1存在5处签名差异，影响SimDriver/HslDeviceDriver/DeviceManager/PollEngine及全部测试
3. **NLog配置封装类**：缺少程序化NLog配置管理类，无法运行时动态调整日志级别和路径
4. **测试覆盖补充**：缺少模型JSON序列化往返测试、工程量变换测试、SimLink联动专项测试

## 技术方案

### 1. Prism DI容器注册（最高优先级）

**策略**：在Hmi.Studio和Hmi.Runtime中完善Prism容器的类型注册，并在Hmi.Runtime中将App基类切换为PrismApplication。

**Hmi.Studio/App.xaml.cs 改造**：

- 在`RegisterTypes`中注册核心服务：`IProjectService→ProjectService`、`IDeviceManager→DeviceManager`、`ITagCache→TagCache`（以Singleton生命周期注册）
- 注册`IModule`（当前先注册空的内置模块，为M1控件模块预留扩展点）
- 通过`ConfigureModuleCatalog`定义Module依赖

**Hmi.Runtime/App.xaml.cs 改造**：

- 将基类从`Application`切换为`PrismApplication`
- 实现`CreateShell()`返回`MainWindow`
- 实现`RegisterTypes()`注册运行时所需服务（Engine/Storage/Drivers）
- 由于技术方案§3.1明确Runtime不依赖Prism Region/Navigation，仅使用容器和事件总线

**设计依据**：技术方案§3.1明确要求M0就建立"Bootstrapper/PrismApplication，注册IContainerRegistry（VM/Service/驱动）"，且"所有新功能模块按IModule注册（哪怕仅内置模块）"。

### 2. IDeviceDriver契约对齐

**策略**：逐步将当前实现对齐到技术方案§4.1的定义，每次修改后跑测试确保不引入回归。

**需对齐的5处差异**：

| 差异项 | 当前代码 | 技术方案 | 影响范围 |
| --- | --- | --- | --- |
| 属性名 | `string Id` | `string DriverId` | IDeviceDriver + 4个实现类 |
| ConnectAsync签名 | `(CancellationToken ct)` | `(ConnectionConfig cfg, CancellationToken ct)` | IDeviceDriver + SimDriver + HslDeviceDriver |
| IAsyncDisposable | 未继承 | `IDeviceDriver : IAsyncDisposable` | 接口 + HslDeviceDriver（已有_disposed字段） |
| ReadBatchAsync返回 | `Task<TagValue[]>` | `Task<IReadOnlyDictionary<string, TagValue>>` | 接口 + SimDriver + HslDeviceDriver + PollEngine |
| DriverCapabilities | SupportsBatchRead/Write/BitAccess(3个字段) | SupportsBatchRead/MaxBatchSize/SupportsBlockRead/SupportsSubscription(4个字段) | TagValue.cs + 所有构造处 |


**变更顺序**：先改DriverCapabilities（影响最小）→ 再改属性名 → 再改ConnectAsync签名 → 再改ReadBatchAsync返回类型 → 最后加IAsyncDisposable。每步一个commit，跑完整测试。

### 3. NLog配置封装类

**策略**：在Hmi.Core新增`Logging/NLogConfig.cs`，提供静态工具类封装NLog的初始化、运行时日志级别切换、日志路径设置。遵循Core零依赖原则，该类仅使用NLog公共API，不引入额外依赖。

**实现要点**：

- `NLogConfig.Initialize(string logDirectory)`：程序化设置NLog规则和目标
- `NLogConfig.SetLogLevel(LogLevel level)`：运行时动态调整日志级别
- 当前nlog.config保留为默认配置，程序化配置作为补充/覆盖
- 技术方案§20.2.9要求日志与数据记录"在M0即确定接入点"

### 4. 测试补充

**策略**：在Hmi.Tests中新增测试覆盖当前缺失的场景。

**新增测试**：

- **CoreModelTests**：补充JSON序列化往返测试（Widget→序列化→反序列化→属性一致性断言）、工程量变换测试`Real=Raw*Scale+Offset`
- **SimDriverTests**（新文件）：SimLink联动求值测试（Motor_Run=1→Motor_Speed=1500、Flow_Rate=50）、SimDriver Tick自动更新测试、5种行为各自验证
- **StorageTests**：补充对象图完整性比较测试（建完整工程含Widget/Screen→save folder→save hproj→reload→深度比较）

## 架构影响分析

修改IDeviceDriver契约的波及文件清单：

- `Hmi.Core/Contracts/IDeviceDriver.cs` — 接口定义
- `Hmi.Core/Contracts/TagValue.cs` — DriverCapabilities record struct
- `Hmi.Drivers/SimDriver.cs` — 实现类
- `Hmi.Drivers.Hsl/HslDeviceDriver.cs` — 实现类
- `Hmi.Engine/DeviceManager.cs` — 调用IDeviceDriver
- `Hmi.Engine/PollEngine.cs` — 调用IDeviceDriver
- `Hmi.Tests/EngineTests.cs` — 使用SimDriver
- `Hmi.Tests/AlarmTests.cs` — 使用SimDriver
- `Hmi.Tests/M1_IntegrationTests.cs` — 使用SimDriver
- `Hmi.Tests/CoreModelTests.cs` — 使用TagValue/DriverCapabilities
- `Hmi.Demo/Program.cs` — 使用SimDriver

**风险控制**：每改一项差异后立即`dotnet build && dotnet test`，确保不引入编译错误或测试失败。