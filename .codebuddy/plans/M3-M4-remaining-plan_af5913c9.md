---
name: M3-M4-remaining-plan
overview: 对照技术方案 v2.2 分析 M0~M2 已全部完成，M3 体验（用户权限/多语言/离线模拟UI/Kiosk部署/系统设置）和 M4 打磨（性能压测/Excel导入导出/工程静态检查/文档帮助）为下一步工作。
todos:
  - id: m3-user-auth
    content: M3-1 用户权限：新增 IUserService/UserService（登录/登出/PBKDF2验证/会话超时/权限校验），新增 LoginDialog UI，Runtime 集成权限灰显控件机制，新增 AuditLogService 审计日志
    status: completed
  - id: m3-localization
    content: M3-2 多语言：新增 ILocalizationService/LocalizationService（包裹 ResourceManager + 切换通知），ScreenRenderer 实现 @lang:key 文本绑定与即时刷新，新增 LanguageSelector 语言切换 UI，新增 LanguageDialog 翻译管理对话框
    status: completed
  - id: m3-sim-ui
    content: M3-3 离线模拟 UI：新增 SimSceneManager（保存/加载 .simscene），新增 SimSceneDialog（Studio 端配置行为+联动规则），新增 Runtime 端 SimValuePanel 手动置值面板
    status: completed
  - id: m3-kiosk-settings
    content: M3-4 Kiosk部署+系统设置：新增 KioskLockService（热键拦截/屏保/退出密码验证+开机自启配置），新增 SystemSettingsDialog + LogViewer + 通信诊断面板
    status: completed
    dependencies:
      - m3-user-auth
  - id: m3-e2e-tests
    content: M3 集成测试：新增 M3 测试覆盖权限/多语言/模拟场景/审计日志，验证门禁 G3（全项目 0 error 编译 + 全部测试通过）
    status: completed
    dependencies:
      - m3-user-auth
      - m3-localization
      - m3-sim-ui
      - m3-kiosk-settings
  - id: m4-perf-export
    content: M4-1/2 性能压测+Excel导入导出：新增 PerformanceMonitor 性能监控面板，新增 ExcelExportService 变量表/配方/趋势 CSV/Excel 导入导出
    status: completed
    dependencies:
      - m3-e2e-tests
  - id: m4-checker-help
    content: M4-3/4 工程检查+帮助文档：新增 ProjectChecker 静态检查器+报告对话框，新增 HelpWindow F1 上下文帮助+控件参考文档，软件版本号管理与更新检查
    status: completed
    dependencies:
      - m4-perf-export
---

## Product Overview

基于《技术方案_HMI监控软件.md》v2.2 与当前已完成代码（M0/M1/M2 全部达成，80 测试通过）的对比分析，规划 M3（体验）和 M4（打磨）里程碑的补全工作。M3 聚焦用户权限、多语言、离线模拟 UI、Kiosk 部署与系统设置共 5 个子系统，使产品达到可交付现场的品质；M4 聚焦性能压测、Excel 导入导出、工程静态检查、帮助文档与软件更新，完成产品化打磨。

## Core Features

### M3-1 用户权限子系统

- IUserService 接口与实现（登录/登出/会话超时/权限校验）
- Runtime 端登录对话框 UI（用户名+密码+记住用户）
- 权限生效机制：Runtime 根据当前用户 SecurityLevel 灰显/隐藏受限控件和画面
- 审计日志：关键操作（登录/登出/写变量/确认报警/配方下载/退出）写入 EventLog
- 密码策略（可选）：失败锁定 + 定期过期

### M3-2 多语言子系统

- Runtime 端语言切换 UI（工具栏语言菜单/按钮）
- @lang:key 文本绑定机制：Widget 的 Text/Tooltip 属性支持语言键引用，切换语言即时刷新
- 多语言翻译管理对话框（Studio 端，key×语言表格编辑 + 导出/导入 Excel）
- 数值/日期格式随 CultureInfo 自动适配

### M3-3 离线模拟 UI

- SimDriver 场景管理对话框（保存/加载 .simscene 文件，含变量行为+联动规则）
- Runtime 端手动置值面板（单点/批量改值 + 值步进）
- Studio 端 SimDriver 配置界面（设置各变量行为/联动规则）

### M3-4 Kiosk 部署

- 热键拦截（Alt+F4 / Win / Ctrl+Shift+Esc 通过键盘钩子）
- 退出密码验证（管理员密码校验后才允许退出 Kiosk）
- 屏幕保护（超时后显示指定画面，触摸唤醒）
- 开机自启配置（注册表 Run 项 / Startup 快捷方式）

### M3-5 系统设置

- Studio 端系统设置对话框（工程默认值/日志级别/数据目录等全局选项）
- Runtime 端日志查看器（NLog 日志文件按级别/时间过滤查看）
- 通信诊断面板（设备连接状态/收发字节/错误计数/平均往返/调试单点读写）

### M4-1 性能压测

- 5000 变量工程构建 + 100ms 扫描类周期压力测试
- 性能监控面板（帧率/通信成功率/变量更新率/内存占用）

### M4-2 Excel 导入导出

- 变量表 CSV/Excel 批量导入导出（ClosedXML）
- 配方数据导出
- 趋势采样数据 CSV 导出
- 翻译表导出/导入（Excel）

### M4-3 工程静态检查

- 编译检查器：绑定变量存在性/地址合法性/死链检测/资源引用完整性报警
- 检查报告输出（错误/警告分级，双击定位）

### M4-4 帮助文档与更新

- F1 上下文帮助（本地 HTML 按控件/功能区显示）
- 控件参考文档（42 种控件属性说明+示例）
- 版本号管理 + 启动时更新检查

## Tech Stack

- 全面复用现有技术栈：.NET 8、WPF、Prism.Wpf + Prism.DryIoc、CommunityToolkit.Mvvm
- NLog 日志（权限审计/操作记录/诊断）
- SqlSugarCore + SQLite（审计日志 EventLogEntry 已有模型）
- System.Text.Json（多语言资源/模拟场景 JSON）
- ClosedXML（Excel 导入导出，M4）
- 关键技术依赖均已在 M0 引入，M3/M4 零新增 NuGet 包

## 实施策略

### 总体分 2 个 Phase，按依赖关系推进

```
M3-1 用户权限 ──┬──> M3-4 Kiosk 部署（依赖退出密码验证）
               └──> M3-5 系统设置（依赖审计日志/权限校验）

M3-2 多语言 ──> 独立，可与 M3-1 并行

M3-3 离线模拟 UI ──> 独立，可与 M3-1/M3-2 并行

M4 任务 ──> 依赖 M3 全部完成（需要完整的软件基础设施）
```

### 关键设计决策

1. **IUserService 放在 Hmi.Engine**（与 IAlarmService 一致），Runtime/Studio 通过 DI 注入
2. **@lang:key 绑定机制**：在 ScreenRenderer.ApplyCommon 中增加 TextBlock/Button 等控件的语言键解析，监听 ResourceManager.LanguageChanged 事件刷新
3. **权限灰显**：Runtime 渲染时根据 CurrentUser.SecurityLevel vs Widget.MinSecurityLevel 决定 IsEnabled/Visibility
4. **热键拦截**：使用全局键盘钩子（WH_KEYBOARD_LL），在 Runtime 启动时注册，退出时卸载
5. **Excel 导入导出**：使用 ClosedXML（已在技术方案 §26.4 依赖清单中列为可选），Hmi.Storage 新增 ExcelExportService

### 架构设计

```mermaid
graph TB
    subgraph "M3 核心新增组件"
        US[IUserService / UserService]
        LS[ILocalizationService]
        SS[SimSceneManager]
        KS[KioskLockService]
        SY[SystemSettingsService]
    end

    subgraph "现有组件"
        UA[UserAuth PBKDF2]
        RM[ResourceManager]
        SD[SimDriver]
        RS[RuntimeSettings]
        NR[NLog]
    end

    subgraph "M4 新增"
        PF[PerformanceMonitor]
        EX[ExcelExportService]
        PC[ProjectChecker]
        HL[HelpService]
    end

    US --> UA
    US --> NR
    LS --> RM
    SS --> SD
    KS --> US
    KS --> RS
    SY --> RS
    SY --> NR
    PC --> EX
    HL --> PC
```

### 目录结构

```
M3 新增/修改文件清单：

Hmi.Core/
├── Model/
│   └── User.cs                  # [MODIFY] 补充 FailedCount/LockUntil/PasswordExpiry 字段

Hmi.Engine/
├── IUserService.cs              # [NEW] 用户服务接口 (Login/Logout/CheckPermission/GetCurrentUser)
├── UserService.cs               # [NEW] 用户服务实现 (PBKDF2验证/会话超时/权限校验)
├── ILocalizationService.cs      # [NEW] 多语言服务接口 (SetLanguage/GetString/事件)
├── LocalizationService.cs       # [NEW] 多语言服务实现 (包裹ResourceManager + 切换通知)
├── SimSceneManager.cs           # [NEW] 模拟场景管理 (保存/加载 .simscene JSON)
├── KioskLockService.cs          # [NEW] Kiosk 锁定服务 (键盘钩子/屏保/退出验证)
├── SystemSettingsService.cs     # [NEW] 系统设置服务 (读写 RuntimeSettings)

Hmi.Storage/
├── AuditLogService.cs           # [NEW] 审计日志服务 (记录到 EventLogEntry)
├── ExcelExportService.cs        # [NEW] M4 Excel 导出 (变量/配方/趋势CSV/Excel)

Hmi.Controls/
├── Renderer/ScreenRenderer.cs   # [MODIFY] ApplyCommon 中增加 @lang:key 解析 + 权限灰显

Hmi.Studio/
├── Views/Dialogs/
│   ├── SimSceneDialog.xaml/.cs  # [NEW] 模拟场景管理对话框
│   ├── LanguageDialog.xaml/.cs  # [NEW] 多语言翻译管理对话框
│   └── SystemSettingsDialog.xaml/.cs  # [NEW] 系统设置对话框
├── ViewModels/
│   ├── MainWindowViewModel.cs   # [MODIFY] 新增 OpenSimScene/OpenLanguage/OpenSettings 命令
├── Views/MainWindow.xaml        # [MODIFY] 工程菜单新增入口

Hmi.Runtime/
├── Views/
│   ├── LoginDialog.xaml/.cs     # [NEW] 登录对话框
│   ├── LanguageSelector.xaml/.cs # [NEW] 语言切换控件
│   ├── SimValuePanel.xaml/.cs   # [NEW] 手动置值面板
│   └── LogViewer.xaml/.cs       # [NEW] 日志查看器
├── App.xaml.cs                  # [MODIFY] 注册 IUserService/ILocalizationService 单例
├── Views/MainWindow.xaml.cs     # [MODIFY] 集成权限校验/热键拦截/语言切换/面板

M4 新增:
├── Hmi.Engine/
│   ├── PerformanceMonitor.cs    # [NEW] 性能监控 (帧率/通信/内存)
│   └── ProjectChecker.cs        # [NEW] 工程静态检查器
├── Hmi.Studio/Views/Dialogs/
│   ├── HelpWindow.xaml/.cs      # [NEW] F1 帮助窗口
│   └── CheckReportDialog.xaml/.cs # [NEW] 检查报告对话框
```

## Implementation Notes

1. **权限灰显实现**：ScreenRenderer.Render(widget) 时检查 widget.MinSecurityLevel vs UserService.CurrentUser.SecurityLevel，低于阈值时 fe.IsEnabled=false 且 Opacity=0.4；写操作控件（Button/NumInput/ToggleSwitch）额外检查 Permission.WriteTag
2. **@lang:key 解析**：ApplyCommon 中扫描 FrameworkElement 的所有 TextBlock/Button Content 属性，若文本以 @lang: 开头则从 LocalizationService.GetString 查表赋值，并订阅 LanguageChanged 事件自动刷新
3. **审计日志**：UserService 的 Login/Logout/WriteTag/AckAlarm/RecipeDownload 等关键操作调用 AuditLogService.Record(operator, module, message)，异步写 SQLite 不阻塞主线程
4. **热键拦截**：KioskLockService 使用 user32.dll SetWindowsHookEx(WH_KEYBOARD_LL) 全局低层键盘钩子，仅拦截 Win/Alt+F4/Ctrl+Esc 系统组合键，不影响应用内正常键盘操作
5. **工程静态检查**：ProjectChecker 遍历 Project 所有控件绑定，检查 TagName 是否在 Tags 列表中存在、跳转画面 ID 是否存在、资源路径文件是否存在，输出 CheckReport(错误/警告列表)
6. **性能监控**：PerformanceMonitor 在 PollEngine 每个扫描周期采样通信耗时+成功率，UI 层 DispatcherTimer 每 2 秒采集帧率和内存，输出到性能面板显示
7. **所有新增文件需在 .csproj 中确认已注册**；M3 任务不应引入任何新 NuGet 包

## Agent Extensions

### SubAgent

- **code-explorer**
- Purpose: 在实现各组件前深入探索现有 User/UserAuth/ResourceManager/RuntimeSettings 代码的精确 API，确认所有调用链和依赖关系
- Expected outcome: 确保新增代码与现有模型无缝对接，避免引入不兼容的 API 改动