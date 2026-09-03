# HMIProject 后期 TODO 列表

> 本文档记录因优先级或时间原因暂未实现的功能，供后续迭代参考。

---

## 1. 脚本编辑器 — 多标签页管理

**状态**: 延后  
**提出来源**: 2026-07-10 脚本编辑器增强计划 C1

### 描述
当前脚本编辑器只能同时编辑一个脚本，切换脚本后未保存内容会丢失。需要支持类似 VS Code 的多标签页，用户可同时打开多个脚本编辑。

### 参考方案
- 参考 dnSpy 的 `IDocumentTabService` 多标签页管理
- 可通过 AvalonDock 的 `LayoutDocumentPane` 实现（Studio 已集成 AvalonDock）
- 每个标签页独立维护 Document/UndoStack/脏状态

### 工作量估算
〜5-8 小时（涉及数据模型变更 + UI 重构）

---

## 2. 脚本编辑器 — 代码模板/片段系统

**状态**: 延后  
**提出来源**: 2026-07-10 脚本编辑器增强计划 C2

### 描述
当前仅有一个硬编码模板（创建脚本时的默认代码）。需要可扩展的代码模板系统，支持预设模板如"Tag 读写"、"条件判断"、"循环控制"、"报警触发"等。

### 参考方案
- 参考 dnSpy 的代码生成模板
- 定义 `ScriptTemplate` 模型（Name, Description, Code, Category）
- 可通过 JSON 文件存储自定义模板
- 预设模板内置在代码中，用户可扩展

### 工作量估算
〜3-4 小时

---

## 3. 脚本编辑器 — 可点击跳转的编译错误列表

**状态**: 延后  
**提出来源**: 2026-07-10 脚本编辑器增强计划 D1

### 描述
当前编译错误仅以纯文本形式显示在输出面板，无法点击跳转到对应代码行。需要结构化错误列表，双击错误项自动跳转到编辑器中对应位置。

### 参考方案
- 参考 dnSpy 的错误列表面板
- 使用 ListView 替代 TextBlock 作为输出区域
- 每个错误项绑定 Line/Column 信息
- 双击时调用 `TextEditor.ScrollTo(line, column)` + `TextEditor.Select(line, column, ...)`
- 错误图标用红色圆圈 + 感叹号

### 工作量估算
〜2-3 小时

---

## 4. 脚本控件（Script Widget）方案评估

**状态**: 延后  
**提出来源**: 2026-07-10 脚本编辑器集成方案 Q3

### 描述
当前仅实现了工程级全局脚本的编辑管理。以下三种脚本控件方案以待后期评估：

### 方案 A：ScriptBlockWidget 新控件类型
- 在工具箱新增「脚本块」控件，可拖拽到画布上
- 控件绑定一段 C# 脚本代码，运行时由 ScriptScheduler 调度执行
- 类似 EasyBuilder Pro 的「宏指令」控件
- **优点**：画面级独立脚本，灵活放置，触发条件清晰
- **缺点**：需要新增 Widget 类型 + 渲染器 + 属性面板支持
- **工作量估算**：〜8-12 小时

### 方案 B：在现有控件属性面板配置 ScriptTriggers（已选，暂不实现）
- 在 Button 等控件的属性面板暴露 `ScriptTriggers` 属性
- 配置下拉可选择已有的工程级脚本，绑定到控件事件
- 利用已有的 `Widget.ScriptTriggers` 字段，无需新增 Widget 类型
- **优点**：复用已有基础设施，改动量小
- **缺点**：只能绑定工程级脚本，不能写控件专属脚本
- **工作量估算**：〜2-3 小时

### 方案 C：工具箱新增脚本类控件，结合编辑弹窗
- 工具箱新增专用于脚本执行的控件类型（如 ScriptActionWidget）
- 拖拽到画布后弹出脚本编辑弹窗，编写该控件专属的脚本代码
- 控件外观可配置（图标/文字/颜色等）
- **优点**：画面级专属脚本，直观的 WYSIWYG 体验
- **缺点**：实现复杂度最高，需要新增 Widget 类型 + 渲染器 + 完整编辑器集成
- **工作量估算**：〜12-16 小时

---

## 5. 工程加密 — 数据保护方案

**状态**: 延后（M3+ 阶段评估）  
**提出来源**: 2026-07-13 VM.Compress 反编译分析 + 技术方案需求

### 描述
当前 `.hproj` 文件使用 `System.IO.Compression.ZipFile` 进行无密码打包，工程数据（JSON）以明文存储。技术方案中提到的「对称加密工程关键数据，密钥由用户密码派生」尚未实现，需要在后期评估并引入加密保护。

### 技术路线（推荐）
- **加密算法**: AES-256-GCM（`System.Security.Cryptography.Aes`）
- **密钥派生**: PBKDF2 或 Argon2，从用户密码派生加密密钥
- **加密粒度**: 对 JSON 数据加密后再放入 ZIP，而非对整个 ZIP 加密
- **不采用**: SharpZipLib PKZIP Classic 加密（安全强度不足，仅 CRC 校验级别）

### 不采用 VM.Compress / SharpZipLib 的原因
- VM.Compress target net40，依赖 SharpZipLib 是因为 .NET 4.0 不支持 `System.IO.Compression.ZipFile`
- 当前项目 target net8.0，内置 API 已完全覆盖 ZIP 打包需求
- SharpZipLib 的加密模块仅为 PKZIP Classic（弱加密），不适合真正的工程数据保护

### 待评估的子任务
- [ ] 制定加密粒度策略：工程级整体加密 vs 敏感字段选择性加密
- [ ] 密钥管理方案：用户密码派生 vs 设备绑定 vs 两者结合
- [ ] 密码修改/重置时的密钥重加密流程
- [ ] 加密后的 `.hproj` 文件格式兼容性（版本迁移）
- [ ] 性能影响评估（大工程文件加解密耗时）

### 关联模块
- `Hmi.Storage/ProjectService.cs` — 工程保存/加载入口
- `Hmi.Core/Model/Project.cs` — 工程根模型，可能需添加加密元数据字段

### 工作量估算
〜12-16 小时（含密钥管理 + 版本兼容 + 测试）

---

## 6. 未来更新建议路线图（架构评审）

**状态**: 待排期  
**提出来源**: 2026-07-14 架构评审（基于 CODEBUDDY.md / 技术方案 / 原执行计划 M0-M4（已于 2026-09-02 删除）/ 本 TODO）。共 **27 项**，其中 **5 个 P0**。已与本文档既有延后项对齐（F09←#5、F23←#1/2/3、F24←#4）。

### P0（即刻，约 1 个月内）
- **F09** 工程加密 AES-256-GCM + PBKDF2/Argon2（← 既有的 #5）
- **F12** 消除 18 处 xUnit1031 阻塞式 Task 死锁隐患（改为 `async/await` 测试）
- **F14** 建 CI 门禁（`TreatWarningsAsErrors` + 零警告 + 覆盖率门槛）
- **F16** 性能与规模化（TrendBuffer 内存上限、SQLite 批量写、轮询异步化）
- **F17** 现代协议 OPC UA / MQTT（新增 `Hmi.Drivers.Opc`/`Mqtt`，`IDeviceDriver` 契约）

### P1（中期，1–3 个月）
- **F23** 脚本编辑器多标签（← #1）/ 模板片段（← #2）/ 可点击错误（← #3）
- **F24** 脚本控件方案落地（← #4，建议先 B 后 C）
- **F08** 用户权限模型深化（变量级权限、双因子、审批流）
- **F10** 审计日志防篡改哈希链（追加写 + 链哈希）
- **F13** 清理残余告警（CS8602 / CS0414 / xUnit2009-2013）
- **F15** 提升测试覆盖率与场景扩展（TrendBuffer/Alarm/5000 标签性能基线/SimDriver 场景，含「块读取全链路」单测）
- **F19** 连接健壮性（写失败重试、通道级质量位、断线补采、设备熔断）
- **F04** 控件库高级化（数据表/网格、电子签名、PDF 报表、多路视频）
- **F05** 报警看板与 OEE/产量统计可视化
- **F20** 插件化体系落地（控件/驱动/脚本插件 ModuleCatalog 深化）
- **F22** 工程兼容与迁移长期策略（schemaVersion 维护规范、增量迁移、跨版本回滚）

### P2（长期，3 个月+）
- **F01** Web/HMI 远程监控发布 · **F02** 移动端只读监控
- **F03** 行业模板库（水处理/包装/暖通/注塑/产线）
- **F06** 数据记录报表与打印（Excel/PDF、班次/日报表）· **F07** 配方版本对比强化
- **F18** 更多 PLC 品牌与串口变体（欧姆龙 FINS、台达、施耐德）
- **F21** CLI/SDK 与二次开发样例（扩展 Hmi.Demo）· **F25** 趋势图交互增强 · **F26** AI 能力深化（基于 Hmi.Agent）· **F27** 软件更新与生命周期（差分更新/回退）

---

## 7. Image 控件 Icon 模式字体渲染异常

**状态**: 待处理  
**提出来源**: 2026-07-15 Image 控件 ICON 功能测试

### 描述
Image 控件 `SourceType=Icon` 模式下，TextBlock 中的 FA 字体图标码点无法正常渲染。已修复 `ScreenRenderer.cs` 中 C# 端字体路径格式问题（`/Hmi.Controls;component/...` → `pack://application:,,,/Hmi.Controls;component/assets/fonts/...`），但图标显示仍有问题，需进一步排查。

### 可能方向
- 字体资源在 Design/Runtime 模式下的加载时机
- `TextBlock.FontFamily` 的运行时设置与 XAML 资源字典的区别
- 图标码点 Unicode 映射是否正确

### 关联文件
- `Hmi.Controls/Renderer/ScreenRenderer.cs` — `RenderImage()` / `CreateImagePlaceholder()`

---
