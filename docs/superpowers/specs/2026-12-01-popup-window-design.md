# 威纶通式弹窗（Popup Window）技术方案

- 日期：2026-12-01
- 状态：**已实施**（实施记录见第 11 节）
- 范围：`Hmi.Controls`、`Hmi.Runtime`、`Hmi.Tests`；`Hmi.Core` **零改动**（`Project.CurrentFormatVersion` 仍为 2）
- 不涉及：PLC 驱动、存储格式版本、离线出图逻辑

## 1. 背景

用户提问："类似威纶通的弹窗功能，本软件如何实现？"

现状（已核对代码）：

- 画面模型是「一张主画面 + 每屏各一个 Bottom/Middle/Top 槽位」
  （`Hmi.Core/Model/Screen.cs:22-31`，解析口径收敛在 `Hmi.Core/Model/ScreenLayerResolver.cs`）。
- 运行端只能**整屏**叠加一层：`ShowTopScreen/HideTopScreen`
  （`Hmi.Runtime/Views/MainWindow.Navigation.cs:109-125`）把一张画面按整屏尺寸画在主画面上。
  想做小窗口、跟随按钮定位、同时开多个、点外面关闭，都做不到。
- `docs/superpowers/specs/2026-12-01-common-status-bar-design.md:61` 已经把这个缺口写在风险里：
  "Top 槽位被公共状态条占住，将来若要做报警弹窗，只能用 Middle 或把模型扩展成多顶层"。

本方案补这个缺口，且**不占用任何层槽位**（Bottom/Middle/Top 全部保持现状）。

威纶通 EBPro 里的对应能力有两个对象：「弹出窗口」（Popup Window，点触发或位地址触发）和
「直接窗口」（Direct Window，窗口编号由寄存器值决定）。本次只做前者。

## 2. 结论摘要

1. **弹窗内容直接复用现有「画面」（`Screen`）**，弹窗元件只记目标画面 Id + 位置/外观/关闭规则。
   不新增"弹窗实体"、不改 `Screen` 模型、不动工程格式版本。
2. **新增内置控件 `PopupWindowWidget`**（纯数据类）作为触发元件，运行端新增一个**弹窗宿主层**负责
   渲染、定位、遮罩、关闭条件与轮询接入。
3. 打开方式支持两种：**点击元件**、**PLC 位（电平：=1 显示、=0 关闭）**。寄存器画面号（直接窗口）
   本轮不做，枚举末尾预留追加位。

## 3. 为什么不是另外两条路

| 方案 | 结论 | 理由 |
|---|---|---|
| 扩展成"多顶层"（`Screen.TopScreenId` → 列表） | 否决 | 只解决"多层叠加"，仍做不出**局部小窗口**（层永远是整屏），也带不来跟随定位、遮罩、关闭规则；还会改动工程格式（`Screen` 加字段 → 需升 `SchemaVersion` 并走 `docs/工程格式契约与升级流程.md` 的流程）。 |
| 把 Top 层增强为"可按条件显示 + 指定尺寸/位置" | 否决 | 一张画面只有一个 Top 槽位，开第二个弹窗就冲突；且 Top 层是被人当作"公共状态条"用的（90 号画面），改语义会破坏现有工程。 |
| **新控件 + 弹窗宿主层**（本方案） | 采用 | 弹窗变成"画面上的一个元件"，天然支持多实例、跟随触发元件定位、逐实例关闭规则；`Screen` 模型零改动；工具箱/属性面板/序列化/撤销重做/MCP 全部自动跟随。 |

## 4. 设计

### 4.1 内容载体：普通画面

一个弹窗就是工程里的一张普通 `Screen`，自带 `Width/Height`（例如 400×260），由弹窗元件的
`TargetScreenId` 指向它。渲染直接复用 `ScreenRenderer.Render(screen, designMode: false)`
（`Hmi.Controls/Renderer/ScreenRenderer.cs:387`），返回 `Canvas`，尺寸等于画面设计尺寸。

- 优点：零新增持久化结构；Studio 的画面编辑器、属性面板、复制/删除、工程树、MCP 写入工具全部现成。
- 约定：弹窗画面用命名前缀区分（如 `弹窗-AlarmDetail`），**不新增** `Screen.IsPopup` 字段
  （避免动工程格式与老工程兼容）。是否"当弹窗用"由弹窗元件决定，同一张画面也可以既当普通画面又当弹窗。

### 4.2 新控件 `PopupWindowWidget`

位置：`Hmi.Controls/Widgets/AdvancedWidgets.cs` 的「系统」区（与 `ScreenJumpWidget` 相邻，
`AdvancedWidgets.cs:519`），基类 `DataBoundWidget`（为了白拿 `GetBindingKey()`，位触发用）。

```csharp
public enum PopupTriggerMode { Click = 0, BitLevel = 1 }          // 追加型枚举，只许在末尾加
public enum PopupPositionMode { AlignToObject = 0, Center = 1, Absolute = 2 }
```

| 分组 | 属性 | 类型 / 默认 | 说明 |
|---|---|---|---|
| 内容 | `TargetScreenId` | `string` / "" | `WidgetEditor("ScreenSelector")`；空或悬空时运行端拒绝打开并提示 |
| 内容 | `Title` | `string` / "" | 标题栏文字，空时用目标画面名 |
| 触发 | `TriggerMode` | `PopupTriggerMode` / `Click` | `Click`=点元件打开；`BitLevel`=绑定位为 1 显示、为 0 关闭（威纶通"位地址触发"的电平语义） |
| 触发 | （继承）`TagName` 等 | — | 自动注入"绑定变量"编辑器（`WidgetRegistry` 的 `TagPicker` 注入分支，`WidgetRegistry.cs:484-509`） |
| 位置 | `PositionMode` | `PopupPositionMode` / `AlignToObject` | 跟随触发元件 / 画面居中 / 绝对坐标 |
| 位置 | `OffsetX` / `OffsetY` | `double` / 0 | 相对对齐点的偏移 |
| 位置 | `AbsoluteX` / `AbsoluteY` | `double` / 0 | 仅 `Absolute` 模式使用（相对画面左上角） |
| 尺寸 | `PopupWidth` / `PopupHeight` | `double` / 0 | 0 = 用目标画面自身尺寸；>0 = `Viewbox` 等比缩放到该尺寸 |
| 外观 | `ShowTitleBar` / `ShowCloseButton` / `AllowDrag` | `bool` / true | 标题栏、右上角 ✕、拖动标题栏移动窗口 |
| 外观 | `BorderColor` / `BorderRadius` / `ShowShadow` | `ColorArgb?` / `double` / `bool` | 边框色、圆角、投影（阴影与浮动数字键盘同款 `DropShadowEffect`） |
| 遮罩 | `DimBackground` / `OverlayColor` | `bool` true / `ColorArgb?` = (128,0,0,0) | 半透明遮罩，同时**拦截下层输入**（模态效果） |
| 关闭 | `CloseOnOutsideClick` / `AutoCloseSeconds` | `bool` true / `int` 0 | 点窗外关闭；0 = 不自动关闭 |
| 层级 | `ZOrder` | `int` / 0 | 多弹窗叠加顺序，同值时后开在上 |

注册三处（缺一不可）：

1. `Hmi.Controls/WidgetTypes.cs`：`WidgetType` 枚举加 `PopupWindow`，`WidgetTypeRegistration` 加
   `WidgetJsonConverter.Register(nameof(WidgetType.PopupWindow), typeof(PopupWindowWidget))`；
2. `Hmi.Controls/Renderer/WidgetRegistry.cs` 的 `CreateDefault()`「系统」区加一行
   `RegisterWidget<PopupWindowWidget>(r, nameof(WidgetType.PopupWindow), "弹出窗口", "系统", "WindowRestore", ...)`；
3. `Hmi.Controls/Renderer/ScreenRenderer.cs` 加 `RenderPopupButton`（见 4.6）。

`WindowRestore` 已是 `IconGlyph` 里的既有常量，工具箱图标不需要新增字形
（`IconGlyphCoverageTests` 会校验每个控件的 `IconKey` 在捆绑字体里存在）。

### 4.3 运行时弹窗宿主

新增 partial 文件 `Hmi.Runtime/Views/MainWindow.Popups.cs`（与 `MainWindow.Navigation.cs` 等并列），
XAML 只加一行：在 `RootScrollViewer`（`MainWindow.xaml:50-55`）之后、`KeyboardOverlay` 之前插入

```xml
<Canvas x:Name="PopupHost" Grid.Row="1" Panel.ZIndex="500"/>
```

- 不设背景色 → 空区域的点击自然穿透到下层画面；只有弹窗矩形与遮罩参与命中。
- `ZIndex=500` 低于浮动数字键盘的 `FloatingKeypadHost`（`ZIndex=900`，`MainWindow.xaml:194`），
  因此弹窗里点数值控件时小键盘仍然浮在最上面；软键盘 `KeyboardOverlay` 声明在弹窗之后，同样盖住弹窗。
- 弹窗坐标是**视口坐标**（不随 `RootScrollViewer` 滚动），用
  `triggerElement.TransformToVisual(PopupHost)` 换算（与浮动键盘定位同一句，
  `MainWindow.Keypad.cs:30`），滚动与缩放自动吸收。

生命周期：

```csharp
private sealed class PopupInstance
{
    public Widget Source;          // 触发元件（Widget.Id 作幂等键）
    public string ScreenId;
    public FrameworkElement Frame; // 外框（标题栏 + 内容 + 阴影）
    public Canvas Content;         // ScreenRenderer.Render 的产物
    public DateTime OpenedAt;
}
private readonly List<PopupInstance> _popups = new();
```

`OpenPopup(widget, triggerElement)`：

1. 解析画面（`_project.FindScreen(TargetScreenId)`），空/悬空 → `ShowStatus("弹窗目标画面不存在: …")` 并返回；
2. 安全级别：`target.MinSecurityLevel > 0 && !_auth.HasSecurityLevel(...)` → 拒绝 + `ShowStatus`
   （口径与 `MainWindow.Navigation.cs:55-68` 一致；**不弹**模态登录框，理由同该处注释：
   模态框会阻塞宿主 `OnUi` 编组，把 MCP 调用卡死）；
3. 幂等：同一 `Source.Id` 已在 `_popups` 里则直接返回（位触发每 200ms 都会走到这里）；
4. 搭结构：遮罩 `Border`（`DimBackground` 时加，`Background=OverlayColor`、可点）→ 外框 `Border`
   （边框/圆角/阴影）→ 标题栏 `Grid`（文字 + ✕，`AllowDrag` 时挂按下/移动/抬起三个事件）→ 内容
   `_renderer.Render(screen)`；
5. 定位（见下）；
6. 接线：`RegisterWidgetEvents(Content)`（内容里的按钮/输入控件照常工作）、
   `UpdateDisplayValues(Content, _cache)` 立刻刷一帧；
7. `RebuildPolling()`：把弹窗画面的变量并入扫描组（否则内容永远空白，见 4.4）；
8. 脚本钩子：`_scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenLoad, screenId)`（与 `NavigateTo` 口径一致）。

定位规则（`PopupLayout`，见 4.7 的纯函数）：

| 模式 | 计算 |
|---|---|
| `AlignToObject` | 触发元件左上角在 `PopupHost` 的坐标 + (`OffsetX`,`OffsetY`) |
| `Center` | `((PopupHost.ActualWidth - 窗宽)/2, (PopupHost.ActualHeight - 窗高)/2)` |
| `Absolute` | (`AbsoluteX`,`AbsoluteY`) 经 `ScreenHost → PopupHost` 变换 |

结果按 `PopupHost` 边界夹取，保证标题栏不会被挤出可视区。

关闭条件（每次 200ms tick 评估，优先级从高到低）：

1. 标题栏 ✕（`ShowCloseButton`）；
2. 点遮罩（`DimBackground && CloseOnOutsideClick`）；
3. `AutoCloseSeconds > 0` 且已超时；
4. `TriggerMode == BitLevel` 且绑定位当前值转 `false`（位归零关闭）；
5. 切画面 / 工程卸载 → `CloseAllPopups()`（`NavigateTo` 内调用一次，与 EBPro 一致）。

`ClosePopup(instance)`：从 `PopupHost` 移除、`_popups.Remove`、`RebuildPolling()`、
记 `OnScreenUnload` 脚本钩子。

### 4.4 轮询与刷新口径（不做这一步，弹窗里所有控件永远空白）

`CollectVisibleTagNames()` 与 `CollectDirectAddressMeta()`
（`MainWindow.Navigation.cs:128-180`）目前各自手写了一遍"主/底/中/顶层"列表。
方案抽成 `IReadOnlyList<Screen> VisibleScreens()`，**并把打开中的弹窗画面追加进去**，两处共用同一份，
避免"设计看得到、运行读不到"这类口径漂移。`Screen.GetAllReferencedTagNames`
（`Hmi.Core/Model/Screen.cs:42`）已支持任意画面列表且递归 `GroupContainer`，`Hmi.Core` 无需改动。

刷新：`RefreshScreen()`（`MainWindow.ScreenRefresh.cs:43-71`）尾部追加 `RefreshPopups()`：

- 每个弹窗：`UpdateDisplayValues(instance.Content, _cache)`（复用现有 200ms 数值回填）；
- 关闭条件评估；
- 位触发扫描：遍历当前可见画面上的 `PopupWindowWidget`（`TriggerMode == BitLevel` 且
  `GetBindingKey()` 非空），读数 `_cache` → 1 则 `OpenPopup`，0 则关掉它开的那个实例。
  去抖：只在"弹窗集合真的变化"时 `RebuildPolling()`，其余 tick 只做数值刷新。

### 4.5 与既有代码的交叉点（实施时逐条改）

1. **`StopAllSoundPlayback` 必须上提。** `RegisterWidgetEvents` 第一行就调它
   （`MainWindow.Write.cs:222-226`），注释写明原因是"画面重建 = 旧画面的音频元件消失"。
   弹窗打开也要复用这个方法来接线，会把主画面正在播的背景音掐掉。
   改法：把该调用从 `RegisterWidgetEvents` 挪到画面重建的调用点（`RefreshScreen` 的
   `_needsFullRender` 分支），`RegisterWidgetEvents` 只负责接线。
2. **`EnumerateWidgets` 不穿透 `Border`。** `UnwrapBorderRadius` 只拆"子元素带 Widget Tag"的圆角包裹层，
   且只递归 `Panel`（`MainWindow.ScreenRefresh.cs:78-122`）；弹窗外框是 `Border`，遍历到它就停了。
   因此弹窗内容必须**按实例**单独调 `RegisterWidgetEvents(Content)` / `UpdateDisplayValues(Content, …)`，
   不能指望从 `ScreenHost` 一次遍历到底。
3. **触摸命中要放行弹窗。** `Window_TouchDown`（`MainWindow.Shell.cs:24-40`）已有"键盘/就地编辑区内直接 return"
   的守卫；需再加一条"触点落在弹窗内则 return"，否则会被 `HitTestWidget` 判成画面控件而 `Handled=true`，
   干扰弹窗内控件的事件。
4. **只遍历 `ScreenHost` 的刷新函数要补 `PopupHost`。** 已确认三处：
   - `RefreshUserDisplays()`（`MainWindow.Shell.cs:322-342`）：登录/登出后弹窗里的"当前用户"文字不会变；
   - `RefreshAlarmWidgets()`（`MainWindow.Alarms.cs:98` 起）：弹窗里的报警条/报警列表不刷新；
   - `RefreshJumpHighlights()`（`MainWindow.ScreenRefresh.cs:100-101`）：弹窗里的导航按钮不高亮当前页。
   改法统一：这三个函数改成遍历"`ScreenHost` + `PopupHost`"，或抽一个 `ForEachLayerRoot(Action<Panel>)`。
5. **导航与顶层的语义不变。** `ShowTopScreen/HideTopScreen` 仍是"整屏覆盖一层"，与弹窗并存、互不替代
   （公共状态条继续走 Top；报警弹窗走新的弹窗宿主）。`NavigateTo` 里加 `CloseAllPopups()`。

### 4.6 设计期（Studio）

- 工具箱条目由 `RegisterWidget` 自动出现（分类「系统」，名称「弹出窗口」），无需改 `ToolboxViewModel`。
- 属性面板：`TargetScreenId` 走已有的 `ScreenSelector` 编辑器
  （`Hmi.Controls/Controls/PropertyGrid.xaml.cs:1351`，数据源 `ScreenListSource` 已接线于
  `Hmi.Studio/Views/MainWindow.xaml:902`）；枚举属性自动用 `EnumEditor`；位触发变量走自动注入的 `TagPicker`。
- 设计画布：`ScreenRenderer.RenderPopupButton` 返回**占位按钮**（复用 `RenderJump` 的圆角模板与
  `SafeDesign`，`ScreenRenderer.cs:1871`）：文字 `弹出窗口 · {目标画面名}`，画面缺失时显示
  `弹出窗口 · (未指定画面)` 并用警示色。设计期不做 WYSIWYG 预览（与 EBPro 一致，EBPro 里弹窗对象也是占位框）。
- 静态检查：`ProjectChecker` 已按反射检查 `TargetScreenId` 悬空并报 **Error**
  （`Hmi.Engine/ProjectChecker.cs:160-169`），弹窗元件天然被覆盖；可选把文案从"跳转目标画面ID 不存在"
  按控件类型改成"弹窗目标画面不存在"。
- 撤销/重做、复制粘贴、对齐、越界告警：全部自动（弹窗是普通 `Widget`）。

### 4.7 可单测的纯逻辑（先于 UI 落地）

为让核心规则不依赖 WPF 就能测，抽两个纯函数（放 `Hmi.Controls/Renderer/`，几何用 `Hmi.Core` 的 `PointD`/`RectD`）：

- `PopupLayout.Compute(PopupPositionMode mode, RectD triggerRect, double popupW, double popupH,
  double hostW, double hostH, double offsetX, double offsetY, double absX, double absY) → PointD`（含夹取）；
- `PopupCloseRule.ShouldAutoClose(PopupWindowWidget w, DateTime openedAt, DateTime now) → bool`
  以及位触发的电平判定 `ShouldBeOpen(bool? bitValue, PopupTriggerMode mode) → bool`。

## 5. 与威纶通 EBPro 的对照

| EBPro | 本方案 | 备注 |
|---|---|---|
| 弹出窗口（点击触发） | `PopupWindowWidget` + `TriggerMode=Click` | 元件即触发器，也能当普通按钮显示 |
| 弹出窗口（位地址触发，位=1 打开） | `TriggerMode=BitLevel` + 绑定变量 | 电平语义；位抖动由 200ms tick 天然去抖 |
| 窗口位置：对齐触发元件 / 绝对 / 居中 + 偏移 | `PositionMode` + `OffsetX/Y` + `AbsoluteX/Y` | 对齐点用 `TransformToVisual` 实测，滚动/缩放均正确 |
| 窗口尺寸 | `PopupWidth/PopupHeight`（0=画面尺寸） | 非等比时用 `Viewbox` 等比缩放 |
| 标题栏 / 关闭按钮 / 点窗外关闭 / 超时关闭 | `ShowTitleBar` / `ShowCloseButton` / `CloseOnOutsideClick` / `AutoCloseSeconds` | |
| 窗口遮罩（背景变暗、下层不可点） | `DimBackground` + `OverlayColor` | 拦截输入，不是 WPF 模态窗口 |
| 直接窗口（寄存器指定窗口编号，0=关闭） | **不做** | `PopupTriggerMode` 末尾可追加 `RegisterNo`，实现时只需多一个 `ScreenNumber` 查表 |
| 窗口 Z 等级 | `ZOrder` | 同值后开在上 |

## 6. 明确不做

1. **寄存器画面号（直接窗口）**：本轮不做，只在枚举里预留追加位。
2. **离线出图 / `render_screen` 里出现弹窗**：弹窗是运行态，离线出图只渲染主画面 + Bottom/Middle/Top。
   Agent 核对弹窗内容时应打开弹窗画面本身出图。
3. **`Screen` 新增"是否弹窗"字段**：保持工程格式版本 = 2 不变。
4. **弹窗内二级弹窗的额外限制**：技术上天然支持（弹窗内容里的弹窗元件同样接线），不额外做"仅一层"约束。
5. **MCP 工具与脚本 API**：`open_popup` / `close_popup` / `list_popups`（对标现有 `show_top_screen`）与脚本
   `Host.OpenPopup` / `Host.ClosePopup` —— **已实施**（见 `docs/superpowers/plans/2026-12-01-popup-mcp-and-script-api.md`）。

## 7. 取舍与风险

1. **版本耦合**：工程里出现新的 `$type: "PopupWindow"` 后，**老版本 Studio/Runtime 会按严格加载直接拒绝打开**
   （见 `docs/工程格式契约与升级流程.md` 的"未知 `$type` 拒绝"口径）。现场必须 Studio 与 Runtime 同版本升级，
   这和以往每次加控件类型的约束相同。
2. **首帧空白**：弹窗画面变量默认"打开才轮询"（`RebuildPolling` 触发），首 1~2 个扫描周期（100~400ms）
   内容可能显示空值。可选扩展点 `PreloadTags`（把目标画面变量常驻扫描），默认关闭以不增加常驻变量数——
   5000 变量基线已占扫描周期 88%，不宜默认常驻（见 `CODEBUDDY.md` 的性能基线）。
3. **开关弹窗会重建扫描组**：位高频翻转会 churn。缓解：只在集合变化时重建 + 200ms tick 去抖。
4. **遮罩是"拦截输入"而不是 WPF 模态窗口**：Kiosk 全屏下不需要真模态；真 `ShowDialog` 会阻塞 MCP 的
   `OnUi` 编组（`MainWindow.Navigation.cs:52-54` 踩过）。
5. **弹窗画面混在工程树里**：靠命名约定区分，可能被误当普通画面导航。可接受（EBPro 的窗口也是同一列表）。
6. **设计期无内容预览**：只显示占位框，需要看内容就打开目标画面本身编辑。

## 8. 实施顺序（供后续 writing-plans 展开成微任务）

每步都能独立编译并跑测试：

1. `PopupWindowWidget` 数据类 + `WidgetType`/`WidgetTypeRegistration`/`WidgetRegistry.CreateDefault` 注册
   → 测试：JSON 往返 `$type: "PopupWindow"`、schema 存在、`IconKey` 可解析；
2. `ScreenRenderer.RenderPopupButton` 占位渲染 → 测试：返回元素类型、文字含目标画面名、画面悬空时文案降级；
3. `PopupLayout` / `PopupCloseRule` 纯函数 → 测试：三种定位模式 + 边界夹取、超时关闭、位电平判定；
4. `MainWindow.Popups.cs` + XAML 一行 + `RegisterWidgetEvents` 的 `StopAllSoundPlayback` 上提；
5. `VisibleScreens()` 重构 + 弹窗画面并入扫描组；
6. 交叉点收尾：`NavigateTo` 关窗、`Window_TouchDown` 守卫、三个"只遍历 ScreenHost"的刷新函数补 `PopupHost`；
7. 端到端：在 SimDriver 工程里建两张弹窗画面，分别验"点击触发 / 位触发"；
8. P2：`MainWindow.Automation.cs` 加 `AutomationOpenPopup/AutomationCloseAllPopups`，
   `Hmi.Runtime/Services/RuntimeMcpTools.cs` 加 `open_popup`/`close_popup` 工具；
   `ScriptContext` 加 `openPopupAction`/`closePopupAction`（现有 `navigateAction` 是同一个注入模式，
   `MainWindow.xaml.cs:506`）。
## 9. 验证清单（实施完成后）

1. `dotnet build -m:1`：0 警告 0 错误（WPF 单进程构建，见 `.codebuddy/rules/WpfBuildRules.md`）。
2. `dotnet test`：与改动前基线对比，全绿；新增 `PopupWindowTests`。
3. Studio：拖出"弹出窗口"→ 选目标画面 → 保存 → 关闭重开工程，元件与属性仍在；
   `check_project` 对悬空目标画面报错。
4. Runtime（SimDriver 工程）：
   - 点击触发：点元件弹窗出现、位置对齐元件、拖动标题栏移动、✕ 关闭、点遮罩关闭；
   - 位触发：位写 1 弹窗出现、写 0 消失、反复翻转不残留实例；
   - 超时关闭：`AutoCloseSeconds=3` 到点自动关；
   - 弹窗内控件可用：数值输入弹小键盘（应浮在弹窗之上）、按钮写值、趋势/报警控件刷新；
   - 切画面：弹窗全部关闭；打开弹窗时 `PerfPanel` 变量数增加，关闭后回落；
   - 登录/登出：弹窗里的"当前用户"文字同步变化。

## 10. 改动清单（实施时）

| 文件 | 改动 |
|---|---|
| `Hmi.Controls/Widgets/AdvancedWidgets.cs` | 新增 `PopupWindowWidget` + 两个枚举 |
| `Hmi.Controls/WidgetTypes.cs` | 枚举成员 + 序列化注册各一行 |
| `Hmi.Controls/Renderer/WidgetRegistry.cs` | `CreateDefault()` 加一条注册 |
| `Hmi.Controls/Renderer/ScreenRenderer.cs` | 新增 `RenderPopupButton`（复用 `RenderJump` 的模板与 `SafeDesign`） |
| `Hmi.Controls/Renderer/PopupLayout.cs`、`PopupCloseRule.cs`（新增） | 纯几何/规则函数 |
| `Hmi.Runtime/Views/MainWindow.Popups.cs`（新增） | 弹窗宿主：打开/关闭/刷新/命中/位触发 |
| `Hmi.Runtime/Views/MainWindow.xaml` | 一行 `PopupHost` Canvas |
| `Hmi.Runtime/Views/MainWindow.Navigation.cs` | `VisibleScreens()` 抽取 + 弹窗画面并入；`NavigateTo` 关窗 |
| `Hmi.Runtime/Views/MainWindow.Write.cs` | `RegisterWidgetEvents` 加 `case PopupWindowWidget` 接线；`StopAllSoundPlayback` 上提 |
| `Hmi.Runtime/Views/MainWindow.ScreenRefresh.cs` | `RefreshScreen` 末尾 `RefreshPopups()`；高亮刷新覆盖 `PopupHost` |
| `Hmi.Runtime/Views/MainWindow.Shell.cs` | `Window_TouchDown` 弹窗守卫；`RefreshUserDisplays` 覆盖 `PopupHost` |
| `Hmi.Runtime/Views/MainWindow.Alarms.cs` | `RefreshAlarmWidgets` 覆盖 `PopupHost` |
| `Hmi.Tests/PopupWindowTests.cs`（新增） | 序列化、渲染占位、定位、关闭规则用例 |
| `Hmi.Core` | **无改动** |

## 11. 实施记录（2026-12-01）

已按第 8 节顺序落地，`dotnet build -m:1` 0 警告 0 错误，`dotnet test` 1198 通过 / 0 失败（新增 12 条用例）。

与方案原文的差异（均为实施中发现、已改在代码里）：

1. **软键盘 Z 序**：`KeyboardOverlay` 原本没有 `Panel.ZIndex`（默认 0），声明的先后顺序会让弹窗宿主（500）盖住软键盘。已给软键盘设 `ZIndex="600"`，弹窗里点文本框仍能弹键盘。
2. **窗口尺寸口径**：`PopupWidth/PopupHeight` 定为**内容区**尺寸，外框额外 +1px 边框、有标题栏再 +28px；实际定位与夹取用外框尺寸（否则内容右侧会被边框裁掉 2px）。
3. **设计期画面名解析**：新增 `ScreenRenderer.ScreenNameResolver`（可选委托），Studio（`MainWindowViewModel`）、运行端（`MainWindow` 构造）、离线出图（`ScreenImageRenderer.RenderToPng` 新增可选参数，由 `render_screen` 传入工程查名）三处注入；未注入时占位文案退回显示画面 Id。
4. **位触发防"关不掉"**：位触发弹窗被用户 ✕ / 点窗外 / 超时关掉后，把元件 Id 记进 `_bitTriggerSuppressed`，位仍为 1 时不再自动弹回，等位归零才清除。否则下一个 200ms tick 立刻又弹出来。
5. **地址偏移口径也并入弹窗**：`MainWindow.AddressOffset.cs` 的 `CollectVisibleWidgets()` 原来也各自写了一遍层列表，已改为共用 `VisibleScreens()`（方案只提到变量收集与直接地址元数据两处，实际是三处）。
6. **动画刷新覆盖弹窗**：`UpdateAnimations`（50ms）同样改为遍历 `VisibleRenderRoots()`，弹窗里的鼓风机/传送带才会转。
7. **P2 已补齐**（2026-12-01）：MCP `open_popup` / `list_popups` / `close_popup` 与脚本 `Host.OpenPopup` /
   `Host.ClosePopup`（详见 `docs/superpowers/plans/2026-12-01-popup-mcp-and-script-api.md`）。
   `open_popup`/`close_popup` 需 WriteRuntime；`close_popup` 不带参数关全部，被关的位触发窗口会压住直到位归零。

