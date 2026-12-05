# 更新日志

本项目的所有重要变更记录在此。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，
版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。

## [0.1.0-pre.1] - 2026-12-05

首个公开预览版。仓库以 MIT 许可开放，并提供两种可直接使用的发布资产。

### Added

- **双应用**：`HmiStudio` 组态设计器与 `HmiRuntime` 触摸屏运行端（WPF / .NET 8 / Prism）。
- **53 种控件**（9 大类）：基础图元、系统、输入、指示、数据显示、图表、工业设备、样式、多媒体；图表（实时/历史趋势、仪表盘、饼图、液位、波形）全部为手绘 WPF，无图表库依赖。
- **7 种 PLC 协议**：信捷 XD/XDH/XDE、汇川 Easy（原生 12939）与 Modbus TCP、三菱 FX3U（A1E）/FX5U（MC）、松下 MEWTOCOL、西门子 S7-1200/1500、Modbus TCP；含 `SimDriver` 离线仿真。
- **分层画面**：画面可引用底层与上层（公共导航条、报警弹窗），设计预览、离线出图与运行端同一合成口径。
- **报警体系**：实时报警条（静态/横向滚动/多条轮播）、报警列表（列显隐/排序/过滤/批量确认/行跳转）、历史报警表（过滤 + 分页 + CSV 导出）。
- **C# 脚本**：Roslyn 编译执行 + AvalonEdit 编辑器，超时隔离、级联深度保护、写入抑制窗口。
- **权限与多语言**：PBKDF2 口令散列、细粒度权限位、JSON 语言包。
- **自动化接口**：离线 CLI `hmi.exe`（`info`/`check`/`layout`/`render`/`studio`/`runtime`/`status`）与 MCP 端点（离线只读 / Studio 联机 32 工具 / Runtime 联机 29 工具）。
- **工程格式工具**：`Hmi.ProjectDoctor` 诊断与确定性升级；`Hmi.ProjectImporter` 由 PLC 变量表生成工程。
- **发布资产**：`HMI-Setup-0.1.0-pre1.exe`（自包含安装包，目标机无需 .NET）与 `HMI-Portable-0.1.0-pre1.zip`（框架依赖便携包）。
- **示例工程**：`samples/demo-line.hproj`（21 屏 / 281 变量 / 45 报警，合成数据，无客户信息）。
- **仓库文档**：README、`docs/` 五篇专题文档、三份工具 README、贡献指南。

### Changed

- 工程格式只认当前版本（`CurrentFormatVersion = 3`），旧格式一律拒绝打开并给出精确诊断，转换职责交给离线 `Hmi.ProjectDoctor`。
- 块读取按协议分区与地址间隔合并请求（实测 1000 个连续 D 区变量：单周期 165 ms → 约 4 ms，请求数 1000 → 9）。
- 运行端画面等比适配统一到设计坐标，弹窗与画面同尺度缩放。

### Fixed

- 块读取解码改为按字偏移而非紧凑打包（此前遇到地址间隔会读成别的寄存器的值）。
- 设备故障期间的 `Quality` 从首帧失败起即为 `CommError`，不再随连接标志漂移。
- 可编辑下拉与多语言空条目回退；数字小键盘抽为独立控件并修复定位。

### Known limitations

- 汇川 Easy 原生协议的 32 位字序（DCBA）尚未在真机验证。
- 视频播放、配方调用为占位控件；网页浏览器控件已移除。
- `Hmi.PlcBench` 的自建模拟端点需要额外的本机 `ShLib.dll`。
