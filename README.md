# HMIProject

基于 **.NET 8 / WPF** 的工业人机界面（HMI/SCADA）组态与运行平台，包含两个应用：

| 应用 | 说明 |
| --- | --- |
| **HmiStudio** | 组态设计器：画面编辑、变量管理、报警配置、配方管理、离线仿真 |
| **HmiRuntime** | 运行端：全屏 Kiosk、自适应缩放、软键盘、断线重连 |

## 特性

- **离线优先**：内置 `SimDriver` 仿真驱动，无需 PLC 即可开发、演示与跑测试
- **7 种 PLC 协议**：信捷 XD/XDH/XDE、汇川 H3U/H5U（Modbus TCP）、三菱 FX3U/FX5U、松下 MEWTOCOL、西门子 S7-1200/1500、Modbus TCP
- **51+ 种控件**：按钮 / 指示灯 / 数值输入 / 仪表 / 趋势图 / 报表 / 视频 / 网页 等
- **数据链**：按需轮询 → 标签缓存 → 报警评估 / 趋势缓冲 → SQLite 落库
- **脚本**：内嵌 Roslyn C# 脚本引擎 + AvalonEdit 编辑器
- **权限与多语言**：PBKDF2 口令散列、细粒度权限位、JSON 语言包（内置中英双语）
- **插件化控件**：`WidgetRegistry` 基于字符串 discriminator 注册，第三方控件包可热插拔

## 快速开始

```bash
dotnet build -m:1     # 必须 -m:1：并行构建会触发 WPF _wpftmp 竞态
dotnet test           # 基线 486 tests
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
Hmi.Studio     设计器（Prism + AvalonDock）
Hmi.Runtime    运行端（Prism）
Hmi.Tests      xUnit（含端到端集成用例）
```

核心约定：**Widget 是数据，不是控件** —— 设计器与运行端共用同一套 `IScreenRenderer`，
保证"所见即所得"，且只有一条渲染代码路径需要维护。

## 安全提示

- **AI Agent API Key**：保存在工程配置中，会随工程一起序列化。
  **请勿把工程文件（`*.hproj`）或工程解包目录提交到版本库。**

## Third-party Notices

- **Font Awesome Free 7**（`assets/fonts/`）
  图标 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)、
  字体 [SIL OFL 1.1](https://scripts.sil.org/OFL)、代码 MIT，© Fonticons, Inc.
  许可全文见 [`assets/fonts/LICENSE.txt`](assets/fonts/LICENSE.txt) 与
  [`assets/fonts/OFL.txt`](assets/fonts/OFL.txt)。
- **HslCommunication** — PLC 通信
- **LiveCharts2** — 实时趋势曲线
- **Dirkster.AvalonDock** — 设计器停靠布局
- **SqlSugarCore** — 数据访问
- **NLog** — 日志
- **Roslyn / AvalonEdit** — 脚本引擎与代码编辑器
- **Prism.Wpf / CommunityToolkit.Mvvm** — MVVM 基础设施

各第三方库按其自身许可条款使用，详见各自项目主页。

## License

[MIT](LICENSE) © 2026 SHTC
