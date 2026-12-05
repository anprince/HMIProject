# 运行端 MCP「点击」工具：`list_widgets` + `click_widget`

- 日期：2026-12-01
- 状态：**已实施**（2026-12-01；`dotnet build -m:1` 0/0，`dotnet test` 全绿，新增 16 条判定用例）
- 动因：MCP 目前只能 `navigate` / `write_tag` / `open_popup`，没有"点一下画面元件"的能力——
  点击触发的弹窗、按钮写值、导航条这些**只有人手能验**，agent 无法闭环。

## 1. 结论：可以加，但"点击"有两种实现，必须分开定位

| 机制 | 做法 | 能验什么 | 代价 |
|---|---|---|---|
| **A 派发事件**（默认） | 找到控件渲染出来的元素，直接触发它自己的事件：`ButtonBase` → `RaiseEvent(ButtonBase.ClickEvent)`；其它（如报警条是 `MouseLeftButtonUp`）→ raise 按下+抬起 | 控件**接线**对不对（点按钮是否写值/跳画面/开弹窗/触发脚本） | 不经过命中测试 → 验不到"被遮罩挡住""Z 序抢点击" |
| **B 真输入**（可选） | `SendInput` 在元素屏幕中心真点一次（左键按下+抬起） | 命中测试、遮罩拦截、Z 序、Kiosk 行为 | 会移动鼠标、要求运行端在前台；失败会把点击打到别的窗口 |

两条都做，`mode` 参数选：默认 `invoke`（A，安全、可无人值守），`input`（B，需要前台校验，**不在前台直接拒绝**）。

## 2. 工具设计

### `list_widgets(screen?, includePopups=true)`（读，Read）

返回当前（或指定）画面上的控件清单，供 agent 选点击目标：

```
[{ id, type, name, x, y, width, height, clickable, bindingKey, layer: "screen"|"bottom"|"middle"|"top"|"popup", screenId, screenName }]
```
- `clickable`：该控件类型有可触发的交互（Button/ScreenJump/PopupWindow/KnifeSwitch/ToggleSwitch/BitStateSet/UserLogin/RecipeCall/SoundPlayer/AlarmBar/AlarmDisplay…），其余为 `false`。
- 弹窗里的控件同样列出（`layer:"popup"`），因为弹窗内容才是最常需要点的地方。
- 目标画面 = 主画面 + 分层 + 打开中的弹窗（复用现有 `VisibleRenderRoots()` / `EnumerateWidgets`）。

### `click_widget(widget, mode="invoke")`（写，WriteRuntime）

- `widget`：控件 **Id**（精确）；也接受 **Name**，重名时报错并列出候选 Id（避免点错）。
- `mode`：`invoke`（默认，派发事件）/ `input`（真输入）。
- 成功返回：
```json
{ "ok": true, "widget": { "id": "...", "type": "PopupWindow", "name": "报警弹窗" },
  "mode": "invoke", "before": {...}, "after": {...},
  "navigatedTo": null, "popupOpened": true, "popupCount": 1 }
```
  前后差异来自点击前后各采一次 `currentScreenId` / 弹窗数 / 活动报警数——agent 不用再猜"点了有没有生效"。
- 失败（结构化，不抛异常）：控件不存在 / 重名 / 屏幕外或不可见 / 该类型不支持点击 / `input` 模式下运行端不在前台。

### `click_at(x, y, space="viewport")`（写，WriteRuntime）

对坐标做命中测试（`PopupHost.InputHitTest` → `ScreenHost.InputHitTest`），再对**命中的那个元素**派发点击。
用途：验证"弹窗遮罩是否吃掉下层点击""层级谁在上"。这是 A/B 之间的折中：走真实命中测试，但不移动鼠标。
（`space="screen"` 表示设计坐标，会经 `ScreenHost → 视口` 变换，适配滚动。）

> 工具总数：Runtime 24 → **27**（`list_widgets` 读，`click_widget`/`click_at` 写）。

## 3. 权限与安全

- `list_widgets` = **Read**；`click_widget` / `click_at` = **WriteRuntime**（按钮可能写 PLC，与 `write_tag` 同级）。
- 点击**不绕过任何闸门**：它触发的就是渲染元素上原本挂的处理器 → 写值仍走 `PerformWrite`（用户权限/安全级别/写入抑制），导航仍走 `NavigateTo`（画面安全级别），弹窗仍走 `OpenPopup`。
- `input` 模式必须先校验 `GetForegroundWindow() == 本窗口 HWND`，否则返回 `{ok:false, error:"运行端不在前台，未发送点击（避免打到其它程序）"}`——这是硬防护，不能省。
- 每次调用都进 `AutomationAudit`（与现有工具同一条审计）。

## 4. 微任务

1. `Hmi.Runtime/Views/MainWindow.AutomationClick.cs`（新 partial）：
   - `ResolveClickableWidget(key, out element, out widget, out error)`：在 `VisibleRenderRoots()` 里按 Id→Name 找，取最上层实例；
   - `ChooseGesture(FrameworkElement)`：`ButtonBase` → Click；`Border`/其他 → MouseDown+MouseUp（纯函数，可单测）；
   - `AutomationListWidgets(screenKey?)`、`AutomationClickWidget(key, mode, out error)`、`AutomationClickAt(x, y, space, out error)`；
   - 真输入：`SendInput` 封送 + 屏幕坐标换算（`element.PointToScreen(center)`）+ 前台校验。
2. `Hmi.Runtime/Services/RuntimeMcpTools.cs`：三个工具（形状对齐 `navigate`：`{ok:false,error}` 结构化返回）。
3. 测试 `Hmi.Tests/WidgetClickPlannerTests.cs`（纯函数层）：
   - `ChooseGesture`：Button → Click、ToggleSwitch(ToggleButton) → Click、Border → MouseUp、非交互元素 → None；
   - 目标解析：Id 命中、Name 唯一命中、Name 重名报错并带候选、未知 key 报错带提示；
   - `click_at` 坐标换算：设计坐标 + 滚动偏移 → 视口坐标。
   - 说明：真实派发需要 `MainWindow` 实例（16 个依赖 + WPF 窗口），不做单元测试，靠真机 `click_widget → screenshot` 验收。
4. 文档：`docs/AUTOMATION.md`（24→27 + "点击两种模式的区别与适用场景"）、`Hmi.Mcp/README.md`、`docs/用户管理.md`（写权限清单）、`docs/superpowers/specs/...popup-window-design.md`（P2 再补一条"点击工具已实施"）。
5. 验收（真机）：`list_widgets` 取 id → `click_widget(id)` → `screenshot` 看图 → 再 `click_widget`（点弹窗里的按钮）→ `close_popup`；
   `click_at` 点在遮罩上验证"点窗外关闭"。

## 5. 不做 / 风险

- **不做**：双击、长按、拖拽、软键盘字符输入（软键盘控件有专门路径，后续需要再加 `send_text`）。
- **不做**：对 Slider/ComboBox/TextInput 的"点击"——它们没有点击语义，`click_widget` 直接返回"该控件不支持点击，请用 `write_tag` 改值"。
- 风险 1：`invoke` 模式不经命中测试，可能"工具通过、真机点不到"（被遮罩挡住/被弹窗盖住）。文档写明：验层级/遮挡用 `click_at` 或 `mode:"input"`。
- 风险 2：`input` 会移动真实鼠标并抢焦点；Kiosk 前台锁可能拒绝，失败必须显式报错而不是静默。
- 风险 3：点击可能写 PLC。默认 `invoke` 同样是真写（和操作员一样），所以权限按写操作管理，不做"演练"模式。
