# HMIProject

基于 **.NET 8 / WPF** 的工业人机界面（HMI/SCADA）组态与运行平台，包含两个应用：

| 应用 | 说明 |
| --- | --- |
| **HmiStudio** | 组态设计器：画面编辑、变量管理、报警配置、配方管理、离线仿真 |
| **HmiRuntime** | 运行端：全屏 Kiosk（标题栏可隐藏为无边框全屏，`Ctrl+Alt+F12` 呼出系统设置）、自适应缩放、软键盘、断线重连 |

## 特性

- **离线优先**：内置 `SimDriver` 仿真驱动，无需 PLC 即可开发、演示与跑测试
- **7 种 PLC 协议**：信捷 XD/XDH/XDE、汇川 H3U/H5U（Modbus TCP）与 Easy（原生协议 12939）、三菱 FX3U/FX5U、松下 MEWTOCOL、西门子 S7-1200/1500、Modbus TCP
- **52+ 种控件**：按钮 / 指示灯 / 数值输入 / 仪表 / 趋势图 / 报表 / 视频 / 网页 等；报警条支持静态/横向滚动/多条轮播三态，
  报警列表支持列显隐与列宽、排序/类别过滤、批量确认与行点击跳转，另有历史报警表（过滤 + 分页 + CSV 导出）
- **分层画面**：每张画面可各自引用底层与上层画面（公共导航条、报警弹窗），设计预览、离线出图与运行端同一合成口径
- **数据链**：按需轮询 → 标签缓存 → 报警评估 / 趋势缓冲 → SQLite 落库
- **脚本**：内嵌 Roslyn C# 脚本引擎 + AvalonEdit 编辑器
- **权限与多语言**：PBKDF2 口令散列、细粒度权限位、JSON 语言包（内置中英双语）
- **插件化控件**：`WidgetRegistry` 基于字符串 discriminator 注册，第三方控件包可热插拔

## 快速开始

```bash
dotnet build -m:1     # 必须 -m:1：并行构建会触发 WPF _wpftmp 竞态
dotnet test           # 全量测试
dotnet run --project Hmi.Studio
```

## 架构

```
Hmi.Core       领域模型与契约（零第三方依赖）
Hmi.Controls   Widget → WPF 渲染
Hmi.Drivers    SimDriver + HslCommunication PLC 驱动
Hmi.Engine     轮询引擎 / 标签缓存 / 报警 / 趋势
Hmi.Storage    工程存取（文件夹模式 + .hproj 打包）+ SQLite 记录
Hmi.Scripting  Roslyn C# 脚本 + AvalonEdit
Hmi.Agent      AI 自然语言生成控件（OpenAI 兼容接口）
Hmi.ProjectGeneration  PLC 变量表/配置 → 完整工程（CLI 与 Studio MCP 共用）
Hmi.Studio     设计器（Prism + AvalonDock）
Hmi.Runtime    运行端（Prism）
Hmi.Tests      xUnit（含端到端集成用例）
tools/Hmi.ProjectDoctor  工程格式诊断与升级工具（离线，承载全部旧格式映射知识）
```

核心约定：**Widget 是数据，不是控件** —— 设计器与运行端共用同一套 `IScreenRenderer`，
保证"所见即所得"，且只有一条渲染代码路径需要维护。

核心约定之二：**只认当前工程格式**。加载器不做"尽量兼容"：未知控件类型、未知字段、
缺失必填项一律拒绝打开并给出精确诊断（哪一屏、哪个控件、哪个字段）。旧格式的转换
职责在离线工具 `Hmi.ProjectDoctor`，详见 [docs/工程格式契约与升级流程.md](docs/工程格式契约与升级流程.md)。

```bash
# 旧工程打不开时（或升级前先体检）
dotnet run --project tools/Hmi.ProjectDoctor -- inspect "工程.hproj"
dotnet run --project tools/Hmi.ProjectDoctor -- fix     "工程.hproj"   # 确定性修复，输出 .upgraded.hproj
dotnet run --project tools/Hmi.ProjectDoctor -- prompt  "工程.hproj"   # 导出已脱敏的 AI 修复材料
```

Studio 打开失败时会直接弹出诊断窗口，可「复制诊断摘要 / 复制 AI 修复指令 / 导出诊断包」，
也可「一键 AI 升级」：AI 只回传片段补丁，改动先落在临时副本并通过严格校验，通过后才写出新工程。

## 安全提示

- **自动化服务（MCP，可选）**：Studio / Runtime 可开启本机自动化服务，允许外部 AI Agent 读取工程、
  渲染画面预览，并在授权下修改控件或写入运行时变量。该服务只监听 `127.0.0.1`、需令牌鉴权（每次启动
  随机生成、不落盘）、按「读 / 改工程 / 写运行时变量」三级授权，且所有工程改动都进撤销栈可被 Ctrl+Z 回退。
  **两端默认值不同**：Studio **默认关闭**（菜单「参数配置 → 自动化服务(MCP)」显式开启）；运行端**默认开启但仅只读**
  （产线机通常只装运行端，默认关闭会让自动化永远开不起来），要写运行时变量需手改
  `%APPDATA%\HmiStudio\automation-settings.runtime.json` 的 `permissions` 并重启运行端。
  两个角色的连接信息与设置**分别落盘、互不覆盖**，可同时被 AI 助手连接。
  详见 [docs/AUTOMATION.md](docs/AUTOMATION.md)；离线只读通道另见 [Hmi.Mcp/README.md](Hmi.Mcp/README.md)。
  **行为变更（2026-11）**：已废弃的共用设置文件 `%APPDATA%\HmiStudio\automation-settings.json`
  不再被采纳，升级后各角色回到安全默认（Studio 关闭、运行端开启但只读），请在设置页重新勾选。
- **AI Agent API Key**：保存在工程配置中，会随工程一起序列化。
  **请勿把工程文件（`*.hproj`）或工程解包目录提交到版本库。**
- **工程文件不加密**：`.hproj` 为明文 ZIP。口令派生密钥（AES-256-GCM + PBKDF2）方案已评估，
  **2026-09-22 决定不实施**，工程文件请按机密资料自行保管。

## Third-party Notices

- **Font Awesome Free 7**（`assets/fonts/`）
  图标 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)、
  字体 [SIL OFL 1.1](https://scripts.sil.org/OFL)、代码 MIT，© Fonticons, Inc.
  许可全文见 [`assets/fonts/LICENSE.txt`](assets/fonts/LICENSE.txt) 与
  [`assets/fonts/OFL.txt`](assets/fonts/OFL.txt)。
- **HslCommunication** — PLC 通信
- **Dirkster.AvalonDock** — 设计器停靠布局
- **SqlSugarCore** — 数据访问
- **NLog** — 日志
- **Roslyn / AvalonEdit** — 脚本引擎与代码编辑器
- **Prism.Wpf / CommunityToolkit.Mvvm** — MVVM 基础设施

各第三方库按其自身许可条款使用，详见各自项目主页。

## License

[MIT](LICENSE) © 2026 SHTC
