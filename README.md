# HMIProject

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/UI-WPF-2EA043)](https://github.com/dotnet/wpf)
[![Release](https://img.shields.io/badge/release-v0.1.0--pre.1-orange)](../../releases)
[![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

基于 **.NET 8 / WPF** 的工业人机界面（HMI/SCADA）组态与运行平台，包含两个应用：

| 应用 | 说明 |
| --- | --- |
| **HmiStudio** | 组态设计器：画面编辑、变量管理、报警与配方、脚本、多语言、离线仿真 |
| **HmiRuntime** | 运行端：Kiosk 全屏（标题栏可隐藏）、等比自适应、软键盘、断线重连、历史报警 |

![自动操作画面](docs/images/demo-auto.png)

| 首页 | IO 监控 |
| --- | --- |
| ![首页](docs/images/demo-home.png) | ![IO 监控](docs/images/demo-io.png) |

| 轴参数 | 报警查询 |
| --- | --- |
| ![轴参数](docs/images/demo-param.png) | ![报警查询](docs/images/demo-alarm.png) |

> 以上截图由仓库自带的示例工程 `samples/demo-line.hproj` 离线渲染（`hmi render`，1024×600，设计态）。

## 这是什么 / 不是什么

- **是**：单机 Windows 桌面 HMI —— 一台触摸屏 PC 连 PLC，做画面、报警、趋势、配方与权限。
- **是**：离线优先 —— 内置 `SimDriver` 仿真驱动，没有 PLC 也能开发、演示、跑全部测试。
- **不是**：Web/云端 SCADA，没有浏览器端、没有多站点汇聚、没有时序数据库集群。

## 特性

- **7 种 PLC 协议**：信捷 XD/XDH/XDE、汇川 H3U/H5U（Modbus TCP）与 Easy（原生协议 12939）、三菱 FX3U（A1E）/FX5U（MC）、松下 MEWTOCOL、西门子 S7-1200/1500、Modbus TCP
- **53 种控件**（9 大类，见下表）：含工业设备图形、仪表盘、实时/历史趋势、多态灯、软键盘、历史报警表（过滤 + 分页 + CSV 导出）
- **分层画面**：每张画面可各自引用底层与上层画面（公共导航条、报警弹窗），设计预览、离线出图与运行端同一合成口径
- **数据链**：按需轮询 → 标签缓存 → 报警评估 / 趋势缓冲 → SQLite 落库；单点故障不影响其他变量（每个值都带 `Quality`）
- **块读取合并**：按协议分区与地址间隔合并请求（实测 1000 个连续 D 区变量：单周期 165 ms → 约 4 ms，请求数 1000 → 9）
- **脚本**：内嵌 Roslyn C# 脚本引擎 + AvalonEdit 编辑器，超时隔离与级联深度保护
- **权限与多语言**：PBKDF2 口令散列、细粒度权限位、JSON 语言包（内置中/英，可在工程里追加任意语言并逐控件覆盖词条）
- **插件化控件**：`WidgetRegistry` 基于字符串 discriminator 注册，第三方控件包可热插拔
- **自动化接口**：离线 CLI 与 MCP（本机 `127.0.0.1` + 令牌鉴权，三级授权），可让 AI Agent 读工程、出图、改控件

| 分类 | 数量 | 控件 |
| --- | --- | --- |
| 基础图元 | 9 | 直线、矩形、椭圆、图片、组容器、表格、折线、多边形、圆弧 |
| 系统 | 9 | 画面跳转、弹出窗口、位状态设置、报警列表、报警条、历史报警、事件列表、用户登录、配方调用 |
| 输入类 | 8 | 按钮、数值控件、文本输入、开关、下拉选择、滑动条、软键盘、功能键 |
| 指示类 | 7 | 文本标签、指示灯、多态灯、动态文本、滚动标签、状态图片、键盘显示 |
| 数据显示 | 5 | 柱状图、时钟、表盘时钟、LED 数字、波形图 |
| 图表 | 5 | 实时曲线、历史曲线、仪表盘、液位图、饼图 |
| 工业设备 | 5 | 鼓风机、传送带、瓶子/液罐、温度计、切换开关 |
| 样式美化 | 3 | 进度条、步骤条、圆角面板 |
| 多媒体 | 2 | 音频播放、视频播放（占位） |

> 视频播放与配方调用目前是占位控件（`DevWipTypes` 拦截并提示）。网页浏览器控件已整体移除。

## 安装（最终用户）

发布页提供两种下载，按现场条件选一个：

| 资产 | 体积 | .NET 依赖 | 适用 |
| --- | --- | --- | --- |
| **`HMI-Setup-0.1.0-pre1.exe`** | 约 143 MB | **无**（自包含） | 产线现场机、离线环境；有安装/卸载、开始菜单与桌面快捷方式 |
| **`HMI-Portable-0.1.0-pre1.zip`** | 约 50~60 MB | 需自备 **.NET 8** | 开发机、临时演示；解压即用，不需要管理员权限 |

**安装包**：安装时可选「完整安装（设计器 + 运行时）」或「仅触摸屏运行时」。安装器会把 `Runtime\Data`、`Logs` 目录的写权限放开给 Users（「所有用户」安装到 Program Files 时必需），卸载时保留 `Runtime\Data`（报警历史与采样数据）。

**便携版**：

```text
解压 → Studio\Hmi.Studio.exe   或   Runtime\Hmi.Runtime.exe
```

前提是目标机已安装 **.NET 8 Desktop Runtime** 与 **.NET 8 ASP.NET Core Runtime**（两个都要；仅装 Desktop 会报找不到 `Microsoft.AspNetCore.App`）。**必须是 8.x**，装 9/10 不能替代。数据与日志写在程序目录下，卸载 = 删除该目录（先把 `Runtime\Data` 备份出来）。

**系统要求**：Windows 10 版本 2004（build 19041）及以上、x64。（触屏机常见的 Win10 LTSC 1809 不满足，需 19041+。）

## 从源码构建（开发者）

```bash
dotnet build -m:1     # 必须 -m:1：并行构建会触发 WPF _wpftmp 竞态，出现假的「InitializeComponent 不存在」
dotnet test           # 132 个测试文件 / 1364 用例，全绿为基线
dotnet run --project Hmi.Studio
```

想打安装包（需要本机装 Inno Setup 6 与 .NET SDK 8+）：

```powershell
pwsh -File installer\build-installer.ps1 -Version 0.1.0 -PreLabel pre1
# 产物：artifacts\installer\HMI-Setup-0.1.0-pre1.exe 与 HMI-Portable-0.1.0-pre1.zip
```

## 5 分钟跑起来

```bash
# 1) 构建（一次即可）
dotnet build -m:1

# 2) 用仓库自带的示例工程跑只读体检（21 屏 / 281 变量 / 45 报警，合成数据，无客户信息）
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe info   -p samples/demo-line.hproj
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe check  -p samples/demo-line.hproj   # 退出码 2 = 有 Error
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe layout -p samples/demo-line.hproj --all

# 3) 全部画面离线出图（不需要 PLC、不弹窗口）
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe render -p samples/demo-line.hproj --all -o artifacts/screens/demo
```

然后 `dotnet run --project Hmi.Studio` 打开 `samples/demo-line.hproj` 直接改。示例工程连的是 `192.168.0.10:502`（不存在的占位设备），用 Runtime 打开会显示「通信中断」——这是预期行为，不是故障；要看运行端数据请改成真实 PLC 地址，或先用离线仿真。

## 架构

```
Hmi.Core        领域模型与契约（零第三方依赖，纯 BCL）
Hmi.Controls    Widget → WPF 渲染 + 53 种控件数据类 + 主题
Hmi.Drivers     SimDriver + HslCommunication PLC 驱动（7 品牌）
Hmi.Engine      轮询引擎 / 标签缓存 / 报警 / 趋势 / 配方 / 权限 / Kiosk
Hmi.Storage     工程存取（.hproj 单文件 + 开发模式目录）+ SQLite 记录
Hmi.Scripting   Roslyn C# 脚本 + AvalonEdit
Hmi.Agent       AI 自然语言生成控件（OpenAI 兼容接口）
Hmi.ProjectGeneration  PLC 变量表/配置 → 完整工程（CLI 与 Studio MCP 共用）
Hmi.Automation  自动化工具实现（渲染、布局分析、工程读写，CLI 与 MCP 共用）
Hmi.Mcp         MCP 服务端入口（离线只读 / 联机桥接）
Hmi.PlcBench    真机压测与可靠性验证工具（可选引用本机 ShLib.dll）
Hmi.Plugins.Sample   第三方控件插件示例
Hmi.Studio      设计器（Prism + AvalonDock）
Hmi.Runtime     运行端（Prism，Kiosk）
Hmi.Tests       xUnit（含端到端、渲染、CLI、MCP 约定用例）
tools/Hmi.Cli              hmi.exe：info / check / layout / render / studio / runtime / status
tools/Hmi.ProjectDoctor    旧工程格式诊断与确定性升级（inspect / fix / prompt）
tools/Hmi.ProjectImporter  PLC CSV → 工程（不在 Hmi.slnx，需单独构建）
```

共 17 个项目在 `Hmi.slnx` 内（第 18 个 `tools/Hmi.ProjectImporter` 不在解决方案内）。

核心约定之一：**Widget 是数据，不是控件** —— 设计器与运行端共用同一套 `IScreenRenderer`，保证「所见即所得」，且只有一条渲染代码路径需要维护。

核心约定之二：**只认当前工程格式**。加载器不做「尽量兼容」：未知控件类型、未知字段、缺失必填项一律拒绝打开并给出精确诊断（哪一屏、哪个控件、哪个字段）。旧格式的转换职责在离线工具 `Hmi.ProjectDoctor`，详见 [docs/工程格式契约与升级流程.md](docs/工程格式契约与升级流程.md)。

```bash
# 旧工程打不开时（或升级前先体检）
dotnet run --project tools/Hmi.ProjectDoctor -- inspect "工程.hproj"
dotnet run --project tools/Hmi.ProjectDoctor -- fix     "工程.hproj"   # 确定性修复，输出 .upgraded.hproj
dotnet run --project tools/Hmi.ProjectDoctor -- prompt  "工程.hproj"   # 导出已脱敏的 AI 修复材料
```

## 文档

| 文档 | 内容 |
| --- | --- |
| [docs/CLI.md](docs/CLI.md) | `hmi.exe` 用法与排障手册（无头入口，可进 CI） |
| [docs/AUTOMATION.md](docs/AUTOMATION.md) | 自动化服务（MCP）：离线/联机通道、工具清单、安全边界 |
| [docs/工程格式契约与升级流程.md](docs/工程格式契约与升级流程.md) | 工程格式契约、诊断模型、升级流程 |
| [docs/用户管理.md](docs/用户管理.md) | 权限位、登录锁定、默认账号 |
| [docs/脚本功能.md](docs/脚本功能.md) | 脚本触发器、Host API、超时与隔离 |
| [samples/README.md](samples/README.md) | 示例工程说明 |
| [Hmi.Mcp/README.md](Hmi.Mcp/README.md) | MCP 服务端接入（离线只读 / 联机桥接） |
| [tools/Hmi.Cli/README.md](tools/Hmi.Cli/README.md) | CLI 命令清单与退出码 |
| [tools/Hmi.ProjectDoctor/README.md](tools/Hmi.ProjectDoctor/README.md) | 格式诊断规则表 |
| [tools/Hmi.ProjectImporter/README.md](tools/Hmi.ProjectImporter/README.md) | PLC 变量表导入与地址映射 |
| [插件控件开发指南.md](插件控件开发指南.md) | 第三方控件插件五步接入 |
| [技术方案_HMI监控软件.md](技术方案_HMI监控软件.md) / [技术方案_AI_Agent功能.md](技术方案_AI_Agent功能.md) | 设计与实现细节 |
| [TODO.md](TODO.md) | 未完成项与路线图（F01–F27） |

## 安全提示

- **自动化服务（MCP，可选）**：Studio / Runtime 可开启本机自动化服务，允许外部 AI Agent 读取工程、渲染画面预览，并在授权下修改控件或写入运行时变量。该服务只监听 `127.0.0.1`、需令牌鉴权（每次启动随机生成、不落盘）、按「读 / 改工程 / 写运行时变量」三级授权，且所有工程改动都进撤销栈可被 Ctrl+Z 回退。
  **两端默认值不同**：Studio **默认关闭**（菜单「参数配置 → 自动化服务(MCP)」显式开启）；运行端**默认开启但仅只读**（产线机通常只装运行端，默认关闭会让自动化永远开不起来），要写运行时变量需手改 `%APPDATA%\HmiStudio\automation-settings.runtime.json` 的 `permissions` 并重启运行端。
  两个角色的连接信息与设置**分别落盘、互不覆盖**，可同时被 AI 助手连接。详见 [docs/AUTOMATION.md](docs/AUTOMATION.md)。
- **AI Agent API Key**：保存在工程配置中，会随工程一起序列化。**请勿把自己的 `*.hproj` 或工程解包目录提交到版本库**（本仓库 `.gitignore` 已排除）。
- **工程文件不加密**：`.hproj` 为明文 ZIP。口令派生密钥（AES-256-GCM + PBKDF2）方案已评估，**决定不实施**，工程文件请按机密资料自行保管。
- **示例工程可直接分发**：`samples/demo-line.hproj` 是合成数据，不含客户信息，AI Agent 配置段未启用（无 Key）。

## 已知限制

- `Hmi.PlcBench` 的「自建信捷模拟端点」需要额外的本机 `ShLib.dll`（`-p:ShLibPath=...` 指定）；缺省时项目仍可构建，只是该模式不可用。
- `tools/Hmi.ProjectImporter` 不在 `Hmi.slnx` 内，需单独 `dotnet build tools/Hmi.ProjectImporter`。
- 视频播放、配方调用为占位控件；网页浏览器控件已移除。
- 汇川 Easy 原生协议的 32 位字序（DCBA）按第三方协议描述实现，尚未在真机验证；Modbus 口径为 CDAB。

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。提 PR 前请确保：

```bash
dotnet build -m:1     # 0 警告 0 错误（项目开启了 TreatWarningsAsErrors）
dotnet test           # 全绿
```

## 第三方组件与许可

- **Font Awesome Free 7**（`assets/fonts/`，编译进 `Hmi.Controls.dll`）
  图标 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)、字体 [SIL OFL 1.1](https://scripts.sil.org/OFL)、代码 MIT，© Fonticons, Inc.
  许可全文见 [`assets/fonts/LICENSE.txt`](assets/fonts/LICENSE.txt) 与 [`assets/fonts/OFL.txt`](assets/fonts/OFL.txt)。
- **HslCommunication** — PLC 通信
- **Dirkster.AvalonDock** — 设计器停靠布局
- **SqlSugarCore / Microsoft.Data.Sqlite** — 数据访问
- **NLog** — 日志
- **Roslyn / AvalonEdit** — 脚本引擎与代码编辑器
- **Prism.Wpf / CommunityToolkit.Mvvm** — MVVM 基础设施
- **ModelContextProtocol** — 自动化服务协议
- **xUnit** — 测试

各第三方库按其自身许可条款使用，详见各自项目主页。

## License

[MIT](LICENSE) © 2026 SHTC
