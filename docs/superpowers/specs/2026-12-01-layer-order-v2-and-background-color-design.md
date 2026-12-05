# 画面底色可编辑 + 层序 v2（底色降到最底层）

- 日期：2026-12-01
- 范围：`Hmi.Controls`（分层合成顺序）、`Hmi.Studio`（画布与窗口设置）、`Hmi.Tests`、文档
- 不改：运行端命中顺序、工程文件格式（无新增字段、无迁移）

## 1. 背景

两件事同时存在：

1. **底色看不见也改不了。** `Screen.BackgroundColor` 只由生成器写、由渲染器读。Studio 的「窗口设置」里没有背景色（`ScreenPropertyDialog.xaml` 只有名称/编号/宽高/安全级别/三层引用/遮罩），设计画布也不画它——`DesignCanvasService.RefreshCanvas` 把 `Render(CurrentScreen)` 返回的 Canvas 里的 Children 搬出来、带 Background 的那层 Canvas 丢弃，所以画布上看到的浅色其实是编辑器主题色。
2. **底色的层位不对。** 当前合成顺序是 `底层 → 主背景 → 中层 → 主控件`：主画面只要设了底色，底层画面就被整块盖住。于是"页面有底色 + 共享一张底层内容"无法表达，要么清空所有页底色，要么别用底层。

用户提出：把主画面底色降到最底，让底层画面的控件压在底色之上（等价于给层排一个固定优先级，而不是让用户配任意 ZIndex）。

## 2. 方案

### 2.1 层序 v2

`ScreenRenderer.RenderLayered` 的合成顺序调整为：

```
主画面背景 → 底层画面 → 中层画面 → 主画面控件 → 遮罩 → 顶层画面
```

- 底线（主画面背景色/背景图）永远在最下面，是真正的"画布底"；
- 底层画面成为"主底色之上的第一内容层"，可以放公共底图、水印、装饰、安全区框；
- 中层、主控件、顶层的位置不变，现有导航条（91–93）与公共状态条（90）行为不受影响。

**不做可配优先级。** 四个固定层已能表达 EBpro 语义；把层序做成可调数值会让"谁盖谁、谁先命中"只能在运行期确定，运行端 / Studio 画布 / 离线出图三条渲染路径各自排序、任何一处不一致就是"出图和运行不一样"，测试也会从顺序断言退化成组合断言。要更细的层叠，正确方向是"一层挂多个画面"，不是给层配数字。

### 2.2 Studio 画布：画出底色

`RefreshCanvas` 在清空后先垫两层（都 `IsHitTestVisible=false`）：

| Z | 内容 | 说明 |
|---|---|---|
| -4 | 16px 棋盘格 | 表示"这一层没有底色"，透明时可辨认 |
| -3 | `screen.BackgroundColor` 矩形 | 半透明底色会透出棋盘格，透明度立即可见 |
| -2 | 底层画面（锁定层，40% 透明） | 现在压在底色之上，与运行端同序 |
| -1 | 中层画面（锁定层） | |
| 0 | 当前画面控件 | |
| 2 | 顶层画面（锁定层） | |

棋盘格笔刷抽成 `Hmi.Studio/Views/DesignCanvas/TransparencyBoard.Brush`（已 `Freeze()`），设计画布与窗口设置的预览共用。

### 2.3 窗口设置：背景色 + 不透明度

「窗口设置」新增「背景」分组（放在「基本信息」之后）：

- **颜色**：`#RRGGBB` 输入框 + 44×24 预览块（`ColorArgb.Parse`，支持 `#RGB`/`#RRGGBB`/`#AARRGGBB`）；
- **不透明度**：0–100 滑块 + 百分比读数，写入颜色的 A 通道；
- **透明背景（不画底色）**：勾选后 `BackgroundColor = null`，颜色与滑块禁用，预览显示棋盘格；
- 非法 hex 在「确定」时拦截并提示，不关闭对话框（现状是 `ColorArgb.Parse` 直接抛异常）。

「遮罩」分组同步加不透明度滑块与预览块，并修掉同一处"非法 hex 抛异常"的问题。遮罩色与背景色采用同一套读写逻辑（颜色=RGB、透明度=滑块），hex 里带的 alpha 在载入时并入滑块。

### 2.4 语义与兼容

- 底层画面**自己的底色**现在会盖住主画面底色（它在上方）。所以"公共底图"的用法是：底层画面设底色、页面设透明；"页面底色 + 共享底层控件"的用法是：底层画面保持透明。
- 已有工程若同时用了"半透明页面底色 + 底层背景图"（靠底色给底图调色），顺序会反过来。本仓库检查结果：21 张画面 `bottomScreenId` 全为 `null`，无此用法；工程文件格式不变，不需要迁移。
- 运行端命中顺序仍为 `Top → 主画面 → 中层 → 底层`，与"视觉上谁在上"一致：底层永远最后被点中。

## 3. 改动清单

| 文件 | 改动 |
|---|---|
| `Hmi.Controls/Renderer/ScreenRenderer.cs` | `RenderLayered` 主背景提前到底层之前；注释与顺序说明同步 |
| `Hmi.Studio/Services/DesignCanvasService.cs` | `RefreshCanvas` 新增 `RenderScreenBackground`（棋盘格 + 底色） |
| `Hmi.Studio/Views/DesignCanvas/TransparencyBoard.cs` | 新增：冻结的棋盘格 `DrawingBrush` |
| `Hmi.Studio/Views/Dialogs/ScreenPropertyDialog.xaml(.cs)` | 新增「背景」分组；遮罩加不透明度；统一颜色读写与校验；窗口高度调整 |
| `Hmi.Tests/ScreenRendererLayerTests.cs` | 子元素顺序断言按新序改写，并断言"底色在底层之下" |
| `Hmi.Tests/ScreenJumpHighlightTests.cs` | 注释更正（该断言实际是主控件层） |
| `Hmi.Core/Model/Screen.cs`、`ScreenLayerResolver.cs`、`技术方案_HMI监控软件.md`、`StudioMcpWriteTools` 工具描述 | 底层语义改写为"主底色之上、中层之下" |

## 4. 验证

1. `dotnet build -m:1`：0 警告 0 错误。
2. `dotnet test`：全量通过；分层顺序用例覆盖新序。
3. 手动（Studio）：打开越南螺丝机工程 → 第 4 页 → 窗口设置里改底色与不透明度 → 画布立即变化；勾选"透明背景"→ 预览显示棋盘格、刷新后画布显示棋盘格。
4. 出图核对：`render_screen` 第 4 / 7 页，主底色在图里且未被状态条遮挡（顶层仍最上）。
5. 运行端：加载工程，确认 4–7 号页底色与改动前一致（工程里底色仍是 `#EAF3F3`），导航条与状态条位置不变。
