# HMIProject 长期记忆

## 项目定位
开发一款类 EasyBuilder Pro 的 PC 端触摸屏 HMI 监控软件，用于监控/操作 PLC。

## 关键技术决策（用户确认）
- 技术栈：**C# / .NET 8**，**仅适配 WPF**（用户明确：暂不考虑其他技术栈/Avalonia 跨平台）。
- **MVVM 与 UI 基础设施决策**：**从项目一开始就引入 Prism**（`Prism.Wpf` + 容器 `Prism.DryIoc`），统一承担 Region/EventAggregator/IDialogService/IModule(ModuleCatalog)/容器；VM 编写仍用 `CommunityToolkit.Mvvm` 的 `[ObservableProperty]`/`[RelayCommand]` 源码生成器辅助。**理由：避免 MVP 之后再更换 MVVM 框架导致的返工**。约束：仅 Studio 停靠面板外壳用 Region；自定义 Canvas 与 Runtime 渲染器不依赖 Prism Region/Navigation（用其所需、不硬套）。详见 §3.1。
- **日志（v2.2）**：统一采用 **NLog**（文件按日/级别滚动 + 可选数据库目标），替代此前 `Microsoft.Extensions.Logging`+Serilog 两套；通信错误/报警/操作审计/异常统一经 NLog 落盘。
- **数据记录存储（v2.2）**：采用 **SQLite + SqlSugar ORM**（替代此前 `Microsoft.Data.Sqlite` 直写）。报警历史、趋势采样、事件/审计日志等结构化数据经 SqlSugar 以实体类读写；后期若需升级 SQL Server/MySQL，**仅改 SqlSugar 的 ConnectionConfig（Provider+连接串），业务实体与仓储代码零改动**。工程文件仍 JSON+ZIP，不入库。详见 §25.6/§42、§26 评审表、§20.2.9 组合根。
- **图表/趋势控件**：采用 **LiveCharts2**（`LiveChartsCore.SkiaSharpView.Wpf`，MIT 开源），用于实时趋势/历史趋势/XY 图，替换自研 WriteableBitmap 曲线绘制；缩放、平移、游标、降采样等交互内置成熟。
- **协议驱动层基于 `HslCommunication` 库**（用户 `ShLib` 同样基于此库封装），**但本软件不复用 `ShLib.PLC.PLCFactory`，改为在 `Hmi.Drivers.Hsl` 自行维护 `HmiPlcFactory`**（直接 `new` 各品牌 HSL 设备类）。覆盖哪些 PLC 完全由我们决定。
  - 自有 `PlcType` 枚举：`XinJE`/`Inovance`/`MelsecFx3u`/`MelsecFx5u`/`Panasonic`/`Siemens`/`ModbusTcp` + 后续串口变体。
  - 入口 `HmiPlcFactory.Create(PlcType, ConnectionConfig)` 返回 `HslCommunication.Core.IReadWriteNet`。
  - 连接/断开在基类 `HslCommunication.Core.Net.NetworkDoubleBase`：`ConnectServer()` / `ConnectClose()`（具体类均继承）。
  - 适配方案：写 `HslDeviceDriver : IDeviceDriver` 包 `IReadWriteNet`，DataType→HSL 类型化异步读（`ReadInt16Async`等）/写（`WriteAsync(addr, short/bool/...)`），批量读用 `ReadBatchAsync` 并发；逐标签质量位。
  - HSL 设备类对应关系：XinJE→`XinJEInternalNet`、Inovance→`InovanceTcpNet`（继承 ModbusTcpNet）、FX3U→`MelsecA1ENet`、FX5U→`MelsecMcNet`、Panasonic→`PanasonicMewtocolOverTcp`、Siemens→`SiemensS7Net`、Modbus→`ModbusTcpNet`。
  - 扩展原则：新增 PLC = 枚举加一项 + `HmiPlcFactory` 的 switch 加一个 `new` 分支，上层零改动。
  - `Hmi.Drivers.Hsl` 目标 `net8.0-windows`，**直接引用 HslCommunication，不依赖 ShLib 封装**。
- 工程文件格式：JSON + ZIP 打包（`.hproj`），便于版本管理与分发。
- **设计基准分辨率**：默认 **1920×1080**（可配置 1024×768 / 1280×800 / 自定义）。
- **Prism DI 容器**：**DryIoc**（已确认，非 Unity）。
- **HslCommunication 引用**：**NuGet 包引用**（`dotnet add package HslCommunication`），非本地 DLL。

## 架构要点
- Designer（编辑器）与 Runtime（运行时）复用同一套 Screen/Widget/Tag 对象模型（WYSIWYG）。
- 数据模型：Tag 变量表（Name/Device/Address/Type/Scale/Offset）作为 PLC 地址与控件的桥梁。
- 性能核心：按设备+周期分组的批量轮询引擎 + 变更推送（INotifyPropertyChanged）。

## 交付物
- 2026-07-08：已产出详细技术方案文档 `技术方案_HMI监控软件.md`（含架构、契约、里程碑 M0~M4）。
