# 弹窗 P2：MCP 工具 `open_popup`/`close_popup` + 脚本 API `Host.OpenPopup`

- 日期：2026-12-01
- 状态：**已实施**（2026-12-01；`dotnet build -m:1` 0/0，`dotnet test` 1210 通过 / 0 失败，新增 12 条用例）
- 前置：弹窗元件与运行端宿主已落地（提交 `e499da8`，设计见 `docs/superpowers/specs/2026-12-01-popup-window-design.md`）
- 交付：MCP 三个工具 + 脚本 Host 两个方法 + 文档同步 + 测试；`Hmi.Core` 仅扩接口（默认实现，不破坏第三方）

## 1. 目标

让 agent 与脚本能"打开/关闭弹窗"，走的是和人点画面元件**完全同一条**路径（同一 `OpenPopup`/`ClosePopup`），
从而覆盖：MCP 端到端验收弹窗（screenshot 直接看图）、现场脚本按条件弹提示/报警窗。

## 2. 默认口径（如需调整请在批准时说明）

| 决策 | 取值 | 理由 |
|---|---|---|
| 权限 | `open_popup`/`close_popup` = **WriteRuntime**；`list_popups` = Read | 弹窗改变操作员所见界面，与 `login/logout` 同口径（只读部署下不能远程开窗） |
| 打开形态 | 居中、遮罩开、点窗外=关闭、标题栏可拖动+✕、尺寸=目标画面（可传宽高） | 无触发元件可对齐，`AlignToObject` 对 agent 无意义 |
| 重复打开 | 同画面已开 → 返回 `ok:true, alreadyOpen:true`，不叠第二个 | 防止 agent 循环调用把窗口堆成山 |
| `close_popup()` 无参数 | 关闭**全部**弹窗（含操作员手动开的） | 便于清理现场；位触发的窗口会被"压住"直到位归零（见风险 4） |
| 脚本 API | `Host.OpenPopup(screenId)` / `Host.ClosePopup(screenId?)` | 与 `Host.NavigateTo` 命名/形态对称 |
| screen 写法 | Id / 名称 / 编号任一（复用 `ProjectProjection.ResolveScreen`） | 与 `navigate` 完全一致，报错带可用画面清单 |

## 3. 微任务

### T1 脚本 API（`Hmi.Core` + `Hmi.Scripting`）

- `Hmi.Core/Contracts/IScriptHost.cs`：新增「弹窗」段
  - `void OpenPopup(string screenId);`
  - `void ClosePopup(string? screenId = null);`
  - **写成 default interface method（空实现）**：`Hmi.Core` 是对外契约，插件/测试里的自定义 `IScriptHost` 实现不应因新增成员编译失败。
- `Hmi.Scripting/ScriptContext.cs`：ctor 末尾追加可选参数 `Func<string, Task>? popupOpenAction = null, Func<string?, Task>? popupCloseAction = null`（现有 6 处构造点不受影响），实现两个方法：
  - 有委托 → `_ = action(...)`（与 `NavigateTo` 同款即发不等）；无委托 → `Logger.Warn("脚本宿主未注入弹窗能力…")`，不抛异常。
- 测试 `Hmi.Tests/ScriptPopupApiTests.cs`：
  1. `OpenPopup_ForwardsScreenId`
  2. `ClosePopup_NullMeansCloseAll`
  3. `Popup_WithoutInjectedAction_DoesNotThrow`
  4. `ScriptBody_CanCallHostOpenPopup`（Roslyn 跑 `Host.OpenPopup("s1");`，断言转发到了委托——证明脚本侧可编译可调用）

### T2 自动化默认弹窗构造（`Hmi.Automation/PopupAutomation.cs` 新增）

```csharp
public static class PopupAutomation
{
    public const int MaxAutoCloseSeconds = 86400;
    public static PopupWindowWidget CreateWidget(Screen screen, double width = 0, double height = 0,
        bool modal = true, int autoCloseSeconds = 0, string? title = null);
}
```
映射：`TargetScreenId=screen.Id`、`TriggerMode=Click`、`PositionMode=Center`、`PopupWidth/Height=max(0,·)`、
`DimBackground=modal`、`CloseOnOutsideClick=modal`、标题栏/✕/拖动/投影=true、`BorderRadius=8`、`ZOrder=50`、
`AutoCloseSeconds=clamp(0..86400)`、`Title=title?.Trim() ?? ""`（空则由运行端回落到画面名）。

- 测试 `Hmi.Tests/PopupAutomationTests.cs`：默认值、负尺寸归零、超时夹取、`modal=false` 时遮罩与点窗外关闭都为 false、标题空串保留（由宿主回落）。

### T3 运行端门面（`Hmi.Runtime/Views/MainWindow.Automation.cs` + `Popup.cs`）

- `MainWindow.Popups.cs`：
  - `OpenPopup(PopupWindowWidget widget, FrameworkElement? trigger)`：`trigger == null` 且 `AlignToObject` → 退化为居中（自动化没有触发元件）；`PopupInstance` 增加 `bool FromAutomation`（`list_popups` 标明来源，避免 agent 误判"工程少配了元件"）。
  - `PopupCloseReason` 增加 `Automation`，与 `Manual/AutoTimeout` 同属"压住位触发"的一类。
- `MainWindow.Automation.cs` 新增三个 internal 门面（都在 UI 线程调用）：
  - `bool AutomationOpenPopup(string screenKey, double w, double h, bool modal, int autoCloseSeconds, string? title, out string? error)`
  - `int AutomationClosePopup(string? screenKey)`（null=全部；返回关闭数量）
  - `IReadOnlyList<(string ScreenId, string Name, string Title, DateTime OpenedAt, bool Modal, bool FromAutomation)> AutomationPopupList()`
- 脚本注入：`MainWindow.InitScriptEngineAsync` 的 `new ScriptContext(...)` 追加
  `popupOpenAction: id => Dispatcher.InvokeAsync(() => AutomationOpenPopup(id, 0,0,true,0,null, out _)).Task`、
  `popupCloseAction: id => Dispatcher.InvokeAsync(() => AutomationClosePopup(id)).Task`。

### T4 MCP 工具（`Hmi.Runtime/Services/RuntimeMcpTools.cs`）

| 工具 | 权限 | 签名 | 返回 |
|---|---|---|---|
| `open_popup` | GuardWrite | `(screen, width=0, height=0, modal=true, autoCloseSeconds=0, title=null)` | `{ok, opened, alreadyOpen, screenId, name, title, width, height, modal}`；失败 `{ok:false, error}`（画面不存在/安全级别不足/未加载工程） |
| `list_popups` | Guard | `()` | `[{screenId, screenName, title, openedAt, modal, fromAutomation, autoCloseSeconds}]` |
| `close_popup` | GuardWrite | `(screen=null)` | `{ok, closed}`；`screen` 解析失败 → `{ok:false, error}` |

- 错误不抛异常（与 `navigate` 同契约）：`AutomationResolveScreen` 的 `InvalidOperationException` → 结构化 `ok:false`。

### T5 文档

- `docs/AUTOMATION.md`：Runtime 工具数 **21 → 24**；读清单加 `list_popups`；写清单加 `open_popup`/`close_popup`；补一段用途与两种注意事项（只读部署不能开窗；`close_popup` 关位触发窗口会被压住直到位归零）。
- `Hmi.Mcp/README.md`：Runtime 侧 **21 → 24**。
- `docs/用户管理.md`：Runtime 侧清单补 `open_popup` / `close_popup`（WriteRuntime）。
- `docs/脚本功能.md`：Host API 表补两行 + 一句"默认居中/遮罩/画面尺寸"，以及"脚本里 `Host.OpenPopup` 与画面元件同路径，会触发目标画面的 OnScreenLoad 脚本"。
- `docs/superpowers/specs/2026-12-01-popup-window-design.md`：§6 第 5 条与 §11 第 7 条由"P2 未做"改为"已实施"（附工具名）。

### T6 验证

1. `dotnet build -m:1`：0 警告 0 错误。
2. `dotnet test`：全绿（当前基线 1198，本批预计 +8~10）。
3. 本机若能起运行端：用 MCP 走 `list_screens → open_popup → screenshot（看图确认窗口/遮罩）→ list_popups → close_popup → screenshot（确认已关）`；起不来则在交付说明里给出一段可点的手工步骤，并明确标注"未做 GUI 验收"。

## 4. 风险与取舍

1. **接口扩张**：`IScriptHost` 加成员用 default 实现，插件与测试假实现不受影响；`ScriptContext` 覆盖为真实转发。
2. **只读部署**：`open_popup` 需 WriteRuntime，只读令牌下拒绝——与 `login` 一致，文档写明"想远程开窗必须给写权限"。
3. **自动化窗口的来源混淆**：`list_popups` 带 `fromAutomation`，并在 `AUTOMATION.md` 说明"工程里没有对应元件是正常的"。
4. **位触发窗口关不掉**：`close_popup` 按 Automation 归入手动关闭 → 位仍为 1 时压制、位归零自动解除；文档写明，避免 agent 反复重试以为失败。
5. **脚本线程**：两个脚本 Action 都经 `Dispatcher.InvokeAsync` 回 UI 线程（弹窗只能在 UI 线程建），与 `navigateAction` 同款。
6. **不做**：`open_popup` 的 `align/absolute` 定位、按编号批量开关、弹窗内截图专用工具（`screenshot` 已覆盖整个画面区域）。

## 5. 改动清单

| 文件 | 改动 |
|---|---|
| `Hmi.Core/Contracts/IScriptHost.cs` | +2 个 default 方法 |
| `Hmi.Scripting/ScriptContext.cs` | ctor +2 可选委托；+2 实现 |
| `Hmi.Automation/PopupAutomation.cs`（新增） | 自动化默认弹窗工厂 |
| `Hmi.Runtime/Views/MainWindow.Popups.cs` | `OpenPopup` 支持 null 触发元件；`FromAutomation`；关闭原因加 `Automation` |
| `Hmi.Runtime/Views/MainWindow.Automation.cs` | +3 个门面方法 |
| `Hmi.Runtime/Views/MainWindow.xaml.cs` | `ScriptContext` 注入两个弹窗委托 |
| `Hmi.Runtime/Services/RuntimeMcpTools.cs` | +3 个工具 |
| `Hmi.Tests/ScriptPopupApiTests.cs`、`Hmi.Tests/PopupAutomationTests.cs`（新增） | 用例 |
| `docs/AUTOMATION.md`、`Hmi.Mcp/README.md`、`docs/用户管理.md`、`docs/脚本功能.md`、弹窗设计文档 | 数量与用法同步 |
