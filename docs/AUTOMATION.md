# 自动化服务（MCP）

让外部 AI Agent 与本机运行的 HMI 软件交互：读工程、改画面、调运行端、跑构建测试。

分两条通道，互相独立：

| 通道 | 载体 | 前提 | 能力 |
|---|---|---|---|
| **离线** | `Hmi.Mcp.exe`（stdio） | 无（不需要软件在运行） | 只读：工程结构、布局分析、静态检查、画面渲染 |
| **联机** | Studio / Runtime 内嵌（Streamable HTTP） | 软件已运行且开启自动化服务 | 读 + 写：改控件（可撤销）、运行端导航/读写变量/仿真/截图 |

另有**命令行入口** `hmi.exe`（`tools/Hmi.Cli`）：给脚本/CI 用的非 MCP 通道，覆盖上表的离线能力
外加进程启停，见[第六节](#六命令行入口hmiexe)。

---

## 一、离线通道（Hmi.Mcp）

```bash
dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release
```

MCP 客户端配置（stdio）：

```json
{
  "mcpServers": {
    "hmi-project": {
      "command": "<repo>\\Hmi.Mcp\\bin\\Release\\net8.0-windows10.0.19041\\Hmi.Mcp.exe",
      "args": ["--offline"]
    }
  }
}
```

工具（13 个，全部只读或进程外操作，不碰 PLC）：

| 工具 | 用途 |
|---|---|
| `project_info` / `list_screens` / `get_screen` | 工程概览与画面详情 |
| `list_tags` / `list_devices` / `list_alarms` | 变量表 / 设备（含汇川显式协议与系列）/ 报警定义 |
| `check_project` | 静态检查（变量引用、启动画面、跳转目标、资源、越界） |
| `script_check` | 脚本编译检查（真实 Roslyn 编译，逐脚本错误清单含行号） |
| `analyze_layout` | 布局分析（越界/零尺寸/负坐标/同层重叠） |
| `render_screen` | 画面渲染成 PNG |
| `build` / `run_tests` | 构建与测试（进程外，不需要软件在运行） |
| `echo` | 连通性自检 |

配套工具：`tools/Hmi.Cli` 提供等价的离线命令（`hmi info` / `check` / `layout` / `render`），不需要 MCP 客户端，也不需要 Studio/Runtime 在运行。

---

## 二、联机通道（Studio / Runtime 内嵌）

### 开启

**Studio**：菜单「**参数配置 → 自动化服务(MCP)**」：勾选启用、设端口（0 = 自动分配）、勾选权限、保存，**重启 Studio 生效**。
默认关闭；设置存放在 `%APPDATA%\HmiStudio\automation-settings.studio.json`（与工程文件分离，不随工程分享）。

**Runtime**：**没有设置界面**，配置直接编辑 `%APPDATA%\HmiStudio\automation-settings.runtime.json`（首次运行自动生成，字段说明写在同一文件的 `_note` 里），**改完重启运行端生效**：

```json
{ "enable": true, "port": 0, "permissions": "Read", "_note": "字段说明见文件" }
```

运行端**默认就是「开启 + 只读」**——产线机通常只装运行端，默认关闭会让自动化永远开不起来。要允许写运行时变量，把 `permissions` 改成 `"Read, WriteRuntime"` 再重启（`Read` / `WriteProject` / `WriteRuntime` 三个值用逗号分隔；留空按只读处理，要完全关闭请设 `enable: false`）。

> 两端的设置**按角色分文件**：给 Studio 勾「写入工程」不再连带影响运行端，反之亦然。
> 两个角色都建议保持 `port: 0`（系统分配）——都写同一个固定端口时，后启动者会绑定失败。

### 连接

启动后各自写自己那份连接信息文件：

| 角色 | 文件 | 内容 |
|---|---|---|
| Studio | `%LOCALAPPDATA%\HmiStudio\automation.token.studio.json` | `{ "pid": 1234, "role": "studio", "port": 54537, "url": "http://127.0.0.1:54537/mcp", "token": "<每次启动随机生成>", "projectPath": "...", "startedAt": "..." }` |
| Runtime | `%LOCALAPPDATA%\HmiStudio\automation.token.runtime.json` | 同结构，`role` 为 `runtime` |

**分文件是硬要求**：端口由系统分配（`port: 0`），这份文件是 agent 唯一的发现途径。共用一份时会出现
「谁后启动就只连得上谁」，而且先启动者退出会把后启动者的连接信息一起删掉——现在退出只删自己那份，并且校验 `pid`。

客户端需要：`Authorization: Bearer <token>`，且 `Accept: application/json, text/event-stream`
（Streamable HTTP 的响应体是 SSE 帧 `event: message` + `data: {...}`）。

只支持 stdio 的客户端无需额外脚本——同一个 exe 带参数就是转发器，**按角色各配一条**：

```json
{
  "mcpServers": {
    "hmi-project": {
      "type": "stdio",
      "command": "<repo>\\Hmi.Mcp\\bin\\Release\\net8.0-windows10.0.19041\\Hmi.Mcp.exe",
      "args": ["--offline"]
    },
    "hmi-studio": {
      "type": "stdio",
      "command": "<repo>\\Hmi.Mcp\\bin\\Release\\net8.0-windows10.0.19041\\Hmi.Mcp.exe",
      "args": ["--http-bridge", "--role", "studio"]
    },
    "hmi-runtime": {
      "type": "stdio",
      "command": "<repo>\\Hmi.Mcp\\bin\\Release\\net8.0-windows10.0.19041\\Hmi.Mcp.exe",
      "args": ["--http-bridge", "--role", "runtime"]
    }
  }
}
```

`--role` 省略时进入**自动模式**：恰好一个目标存活就连它；两个都在跑时**明确报错并提示用 `--role` 指定**（不会随机挑一个）；取值非法时桥直接以 exit code 2 退出，不静默回落。

`--http-bridge` 会自己从对应角色的连接信息文件读端口与令牌（所以客户端配置里不需要填密钥），并且**目标未运行时优雅降级**：`initialize` 与 `tools/list` 仍返回合法响应（工具表为空），只有真正调用工具才报带原因的错误——不会让 server 在客户端里显示成红色失败。
代价是：启用自动化服务后需要**重载该 MCP server**（或重连会话）才能列出工具。

> **客户端配置有三条硬约束**（实测 CodeBuddy 的 MCP 启动器，日志见 `%LOCALAPPDATA%\CodeBuddyExtension\Logs\CodeBuddyIDE\<日期>\*.log`）：
>
> 1. `args` **不能为空**——为空时它退化成「命令行字符串」模式：先把命令按**空格**切分，再把 `\` 当**转义**吃掉。于是 Windows 路径必然失败，报 `MCP error -32000: Connection closed` 外加一条 `C:UsersSHAppData...` 不是内部或外部命令。离线条目显式带 `--offline`（与默认行为一致）即可走 argv 直启路径。
> 2. `command` 用**正斜杠**——即使 `args` 非空，去掉可转义字符也更安全；cmd 能正常启动正斜杠路径。
> 3. 路径**不含空格**——仓库路径含空格时先 `pwsh -File Hmi.Mcp/scripts/setup-mcp-path.ps1` 建一个不含空格的目录联接（junction，无需管理员权限），配置里改用该联接路径。

### 工具

Studio（32 个，含探针）：
- 读：`studio_status` / `list_widget_types` / `get_project_info` / `list_screens` / `get_screen` / `list_tags` / `list_devices` / `list_alarms` / `check_project` / `analyze_layout` / `render_screen` / `set_preview_language`（切换设计画布预览语种，不改工程数据）
- 写：`new_project` / `open_project` / `generate_project_from_config` / `add_widget` / `update_widget` / `delete_widget` / `move_widget` / `select_widget` / `undo` / `redo` / `save_project` / `generate_language_keys`（dryRun=true 只预览；false 把原文写入默认语言词条表，其它语言建空条目待翻译；不进撤销栈）
- 画面：`open_screen`（切换当前编辑画面，之后的写操作都作用于它）/ `add_screen`（新建画面）/ `update_screen`（改画面属性：名称 / 分辨率 / 底层 / 中层 / 顶层引用 / 遮罩 / 最低安全级别，可撤销）
- 用户：`list_users` / `add_user` / `update_user` / `delete_user`（与 Studio「用户管理」对话框同一套校验：用户名唯一 + 至少一个启用管理员）
- 探针：`automation_probe`

> `render_screen` 使用 Studio 当前预览语种出图（可用 `set_preview_language` 切换）；CLI/离线出图使用工程 `DefaultLanguage`。

`generate_project_from_config(configPath, outputPath?, openAfterGenerate=true, overwrite=false, profile?)`：
- 调用共享 `Hmi.ProjectGeneration` 库，从 PLC 变量表 + 配置批量生成完整 `.hproj`；
- `configPath` 要求绝对路径；`outputPath` 为空时按配置 `output.projectPath` 目录 + 工程名推导；
- 目标已存在时默认拒绝，必须显式 `overwrite=true`；
- 当前工程有未保存改动时，`openAfterGenerate=true` 会拒绝；生成后打开失败会返回可读错误；
- 返回画面数、变量数、报警数、缺失绑定数量，不返回完整工程。

`open_project(path)`：无对话框打开已有 `.hproj` 或开发目录；当前工程脏时拒绝。
用户手改保存后，继续用 `get_screen` / `update_widget` / `save_project` 修改当前工程，不要重跑生成器。

Runtime（29 个，含探针）：
- 读：`runtime_status` / `dump_tag_quality` / `read_tag` / `dump_trend` / `dump_history` / `list_screens` / `navigate` / `list_widgets` / `list_popups` / `list_active_alarms` / `screenshot` / `script_status` / `keypad_info`
- 写：`write_tag` / `set_sim_value` / `set_sim_behavior` / `ack_alarm` / `open_popup` / `close_popup` / `click_widget` / `click_at` / `set_language`
- 用户与会话：`list_users` / `current_user` / `check_permission`（读）；`login` / `logout` / `change_password`（需 WriteRuntime——登录改的是操作员会话，不碰变量，但通道上仍按写权限闸门管理；**只读部署下无法远程登录**，被画面安全级别拦住的 navigate 会提示这一点）
- 探针：`automation_probe`

> 两端各含 1 个 `automation_probe` 探针（Studio 32、Runtime 29 的计数都含它；实测 `tools/list` 与本节一致）。
>
> `new_project(name, width?, height?, path?)`：无人值守地新建工程（不弹任何对话框），默认 1024×768，
> 自动带 Screen1、默认报警组与 admin / eng / operator 三个默认账号。
> **统一保存为 `.hproj` 单文件，不再产生开发模式 `project.json` 目录**；返回值带 `path`。
> `path` 可传完整 `.hproj` 路径或保存目录；省略时默认与当前工程同目录，没有当前工程则保存到
> `文档\HMIProjects\<名称>.hproj`。当前工程有未保存改动时结构化拒绝，需先 `save_project`
> 或在 Studio 中保存；分辨率范围 320~4096 × 240~2160。

趋势曲线为空的排查顺序：`dump_trend(tag)` 看 `tracked`（false → 该变量没有被任何趋势控件的「变量列表」引用，缓冲不会采）
→ 看 `sampleCount`（0 → 变量没在被轮询，检查变量名拼写与设备连接）→ 看 `last`（有样本但界面无曲线 → 检查控件的时间窗口与 Y 轴上下限）。

> **变量名的写法**：趋势控件的 `TagNames` 必须与其它控件的绑定名一致，通常是**「分组.变量名」**（例如 `数值.Speed`），
> 而不是裸变量名（`Speed` 会被当成直接地址、解析不到而丢弃）。同一工程里可用 `list_tags`（离线/Studio 侧）取准确全名；
> 写错时趋势控件会显示「变量未被识别：…」，`dump_trend` 也会给出 `tracked=false`。

历史曲线为空的排查顺序：`dump_history(tag, from, to)` 看 `pointCount`（0 → 这段时间没有落盘采样：历史数据来自运行端每 5 秒一批的落盘，
只有**当时在跑**的运行端采过才有）→ 看 `last` 的时刻是否落在曲线窗口内（超出就改控件的起止时间）→
与 `read_tag(tag)` 比当前值。返回里的 `elapsedMs` 是这次分桶查询的真实耗时（无 (Tag,Ts) 索引时会全表扫描，长时间段建议缩窗口）。

远程导航的用法：先 `list_screens` 取目标，再 `navigate` 切换。`navigate` 的 `screen` 与 Studio 侧一样接受
**Id / 名称 / 编号**任一（三处复用同一个解析器，报错都带可用画面清单）；找不到目标时返回
`{ "ok": false, "error": "..." }` 而不是静默成功。

弹窗（`open_popup` / `list_popups` / `close_popup`）：`open_popup` 把任意画面以浮动窗口弹在运行画面上，
与画面上的「弹出窗口」元件走同一条路径（居中、可带遮罩/标题栏/✕，尺寸缺省用画面自身尺寸）。
三处口径要注意：

- **同画面已打开时不会叠第二个**：返回 `ok=true, alreadyOpen=true`。要换形态（尺寸/遮罩）先 `close_popup` 再开。
- **`close_popup` 不带参数 = 关闭全部**（含操作员手动开的窗口）。位触发打开的窗口被关掉后会**压住**，
  直到绑定位归零才允许再次自动弹出——所以"关掉后 200ms 又弹回来"不是 bug；此时检查该位是否仍为 1。
- **`open_popup`/`close_popup` 需 WriteRuntime**：只读部署下无法远程开窗（与 `login` 同口径）。

`list_popups` 的 `fromAutomation=true` 表示窗口是 agent/脚本开的（工程里找不到对应元件是正常的），
`false` 表示由画面元件打开。

点击（`list_widgets` / `click_widget` / `click_at`）：点画面元件等价于操作员点一下，两条路各有分工——

- `list_widgets` 对文本类控件（`TextLabel` / `Button` / `ScrollLabel` / `ToggleSwitch`）额外返回 `text` 与 `textKey`：
  `text` 是**渲染后的实际文案**（已解析多语言、Key 缺失时回退原文），可直接用于断言界面文案，不必截图读图。
- `click_widget(id)`（默认 `mode:"invoke"`）直接触发元件自己的点击事件：**不动鼠标、不要求前台**，
  验的是"控件接线对不对"（点按钮是否写值/跳画面/开弹窗/触发脚本）。返回点击前后的画面与弹窗差异。
- `click_widget(id, mode:"input")` 在元件中心发真实鼠标点击：验命中测试、Z 序、遮挡；
  要求运行端在前台，**否则直接拒绝发送**（避免把点击打到别的程序上）。
- `click_at(x, y, space:"screen")` 先做真实命中测试（**数字小键盘层优先**，其次弹窗遮罩，最后画面）再对命中元素派发：
  专门验"弹窗遮罩是否吃掉下层点击""层级谁在上"，不移动鼠标。`space` 默认 `screen`（**画面设计坐标**，
  与 `list_widgets` 的 `x/y/width/height` 同一口径，已自动处理画面缩放与留边）；传 `space:"viewport"` 则是
  窗口客户区坐标，用于按窗口摆放的元素（如浮动小键盘按钮）。小键盘按钮不是 Widget，用 `keypad_info`
  取每个按钮的坐标后再点；命中键盘时返回 `hit.type="Button"`。
- `keypad_info`：数字小键盘是否打开、视口位置/尺寸、当前输入文本。系统键盘返回带文字按钮的
  `text/x/y`；自定义键盘额外返回 `isCustom=true`、`screenId/screenName`、`displayText`，以及每个
  FunctionKey 的 `text/action/value/x/y`。键盘收起时返回 `{ "isOpen": false }`。
- 自定义键盘打开时，`list_widgets` 会额外返回 `layer="keypad"` 的 `FunctionKey` / `KeypadDisplay`；
  可直接用 `click_widget` 按名称/Id 点击功能键，或用 `keypad_info` 的坐标 `click_at`。

注意 `invoke` 通过 ≠ 真机能点到（可能被弹窗/遮罩挡住），验遮挡请用 `click_at` 或 `mode:"input"`；
只读显示类控件（文本/指示灯/趋势等）不支持点击，改用 `write_tag`。

典型验收套路：`list_widgets` 取 Id → `click_widget(id)` → `screenshot` 看图确认 → 需要时再点弹窗里的按钮。
（`list_widgets` 的坐标与 `click_at` 的默认坐标系同为画面设计坐标；`screenshot` 的 PNG 也是设计像素，与窗口/显示器分辨率无关。）

语种切换（`set_language`）：等价于操作员在状态栏语言下拉里选一项。

- 先读 `runtime_status` 的 `language` / `availableLanguages`；`lang` 必须是清单里的值（去首尾空白、忽略大小写，命中后按清单里的写法生效）。
- 返回 `changed=false` 表示本来就是这个语种（不重绘）；成功切换时画面**立即刷新**（纯文本控件原地改、复杂控件按元素重建）。
- **切换会关闭已打开的弹窗**：弹窗内的文案是渲染期生成的，没有原地改的路径。
- 语种只记进内存，**退出时随 `.hproj` 写回**（`runtime.lastLanguage`），不立即落盘；下次启动按「上次选择 → 工程默认语种 → 第一个可用」决定。
- Demo 模式（未加载工程）没有词条可切，返回 `{ "ok": false, "error": "..." }`。
- 需 **WriteRuntime**：只读部署下无法远程切语种（与 `navigate` / `login` 同口径）。

典型验收套路：`runtime_status` 读清单 → `set_language("en")` → `screenshot` 看英文文案 → `set_language("zh")` 切回；
画面里的**字面量文本不会变**，只有带 `文本Key` 的控件跟随语种，验收时以这一点区分「没生效」和「没配置」。

自动化闭环（不需要看图）：`pwsh -File Hmi.Mcp/scripts/smoke-runtime-language.ps1`
（需运行端在跑、工程 ≥2 个语种、当前画面有带 `文本Key` 的文本控件；可用 `-McpExe` 指向 Debug 构建）。
脚本逐语种切换后用 `list_widgets.text` 比对文案——**各语种文案相同、文案为空、显示了键名本身、
重复切换未返回 `changed=false`、未知语种未被拒**，任一条不满足都会失败；结束时自动恢复进入时的语种。

Studio 写工具的三条行为约定（都由真机回归脚本覆盖）：

- **一次调用 = 一步撤销**：`add_widget`（新增 + N 个属性）与 `update_widget`（N 个属性）会在撤销栈里合并成一步，用户按一次 Ctrl+Z 就能回退 agent 的一次操作。
- **文本类控件自动撑开**：调用方未显式给 `Width`/`Height` 时，实现 `IHasMeasurableText` 的控件（如 `TextLabel`）会按文本量算尺寸并撑开——**只增不减**，不覆盖有意设置的尺寸；`add_widget` 返回值里带 `autoFitWidth`/`autoFitHeight`。
- **撤销后清理选中**：撤销/重做把控件从画面上移除时，会剔除已失效的选中项，避免属性面板显示幽灵控件、后续按该 Id 的操作命中无效对象。
- **可预期的失败不抛异常**：画面键写错、控件类型写错、工程路径不存在、权限不足这类输入问题返回 `{ "ok": false, "error": "..." }`（错误文本里带可用画面清单／可用类型名／权限开启指引），而不是抛异常——MCP 宿主会把异常文本替换成 `An error occurred invoking ...` 这类通用文案，agent 就看不到它必须据以自我纠正的信息了（实测得出）。**读工具同样适用**（`get_screen` / `analyze_layout` / `render_screen` 传错画面键同契约，由 `ProjectProjection.TryResolveScreen` 支撑）。
- **`update_screen` 先全量校验再落值**：一个字段非法（如宽度 ≤ 0、重名、悬空引用）时**整次调用一个字段都不改**，避免留下半改状态；分层引用字段 `bottomScreen` / `middleScreen` / `topScreen` 可传 `"none"` 清除对应层；引用成环、缩小画面导致控件越界属于**警告**（`ok: true` + `warnings`），与 `check_project` 的 Error/Warning 分级一致。
- **`update_user` 校验失败整体回滚**：快照旧值→落值→校验，失败即还原——不会出现「拒绝了的改动留在内存里、随后跟着别的保存落盘」。

配套工具：联机写入工具的实现在 `Hmi.Studio/Services/StudioMcpWriteTools.cs` 与 `Hmi.Runtime/Services/RuntimeMcpTools.cs`；日常只读审计优先用离线 `hmi.exe`。

**脚本功能真机冒烟**：`pwsh -NoProfile -File Hmi.Mcp/scripts/smoke-runtime-scripts.ps1` —— 验证 Runtime 内置冒烟脚本（MCPAuto 工程：SmokeTest 组绑 ModbusPro 本机内存 + smoke-timer/smoke-cascade 两脚本）的定时触发、级联联动、script_status 指标增长与写入落库。

**真机冒烟**：`pwsh -NoProfile -File Hmi.Mcp/scripts/smoke-studio-tools.ps1` —— 32 个 Studio 工具全触达 + 错误契约 + undo/redo 往返 + 用户增改删，自清理不留痕（需 Studio 在运行且开启自动化服务）。`smoke-write-undo.ps1` 则专测写工具的四条不变式。

**属性写入的转换口径**（`WidgetPropertySetter`，agent 侧可直接照此传参）：
- 颜色 `#RRGGBB` / `#AARRGGBB`，空串 = 清空可空颜色；枚举名大小写不敏感；数值互转。
- 数组 → `List<T>` / `T[]`（趋势 TagNames、表格 HeaderTexts/CellTexts）。
- JSON 对象 → 结构/类：无参构造走属性赋值（PieSlice、BarItem）；没有无参构造（`PointD` 这类 record struct）按构造参数名绑定。
- **元组**（`NumStateLamp.Thresholds` / `StateImage.States`）：对象形态按**声明名**匹配（`{"min":0,"max":1000,"color":"#FF9E9E9E"}`，名字来自 `TupleElementNamesAttribute`），也可用位置数组（`[0,1000,"#FF9E9E9E"]`）。
- 元组/结构数据能被 `get_screen` 看到、随工程保存加载（两处 JSON options 都开了 `IncludeFields`）。

---

## 三、安全边界

- **只绑回环**：`127.0.0.1`，绝不对局域网开放。
- **令牌鉴权**：每次启动随机生成、不落盘（只写本机令牌文件）；`/health` 免鉴权仅用于探测。
- **默认关闭**：未开启时端点不存在。
- **权限分级**：读 / 改工程 / 写运行时变量三级独立开关；越权返回明确中文错误。
- **脱敏**：工具返回值经白名单投影，不含 `AgentSettings.ApiKey`、`User.PasswordHash`、`DeviceConfig.Options` 的值。
- **可撤销**：agent 对控件与画面属性的改动进 Undo 栈，用户可 Ctrl+Z 回退；例外：`add_screen`、`generate_language_keys`、`new_project` / `open_project` / `generate_project_from_config`（工程生命周期/批量操作不进撤销栈）。
- **审计**：每次调用落 NLog（`Logs/Studio-*.log`），MCP 宿主自身的异常另落 `%LOCALAPPDATA%\HmiStudio\automation.log`。

> ⚠️ Runtime 的写权限等价于把操作员的手伸到画面上。**生产环境建议只开 Read**，需要写时临时开启。

---

## 四、排障

| 现象 | 排查 |
|---|---|
| 客户端连不上 | 令牌文件是否存在？服务是否在设置里开启并**重启过**软件？`curl http://127.0.0.1:<port>/health` 应返回 `ok` |
| 工具调用统一返回 `An error occurred invoking 'xxx'.` | SDK 不回真实异常。**看 `%LOCALAPPDATA%\HmiStudio\automation.log`**（有完整堆栈） |
| 工具报「未授予…权限」 | 到设置里勾选对应权限并重启 |
| `studio_status` 显示有画面但没有工程 | Studio 启动时 `Project` 本就为 null（欢迎页状态），需先新建/打开工程 |
| 日志文件是空的 | 确认 `nlog.config` 已随构建输出到 exe 同目录（曾被漏掉，导致 Studio 全程无日志） |
| 工具返回 `isError`、只有 `An error occurred invoking 'xxx'.` | 说明是**非预期异常**（可预期的输入错误都已改成结构化 `{ok:false,error}` 返回）。看 `%LOCALAPPDATA%\HmiStudio\automation.log` 拿真实堆栈 |

---

## 五、实现要点（改代码前先读）

- `Hmi.Automation` 承载全部可测业务逻辑（投影、布局分析、渲染、权限、审计、进程执行）；`Hmi.Mcp` 与宿主侧的 `*McpTools` 只是薄包装。**业务逻辑放内核**，才能进 `Hmi.Tests` 覆盖率。
- MCP 宿主用的是自己的 `WebApplication` 容器：实例工具类必须经 `AutomationMcpHost.Start` 的 `configureServices` 回调注册，宿主应用（Prism）的注册**不会流入**。
- 所有对 ViewModel / 窗口的访问必须经 `OnUi` / `OnUiAsync` 回到 UI 线程。
- 运行端门面是 `MainWindow.Automation.cs`（partial），通过转发私有成员实现，**不改动任何既有代码**。

---

## 六、命令行入口（`hmi.exe`）

MCP 之外的第二条**非 LLM** 通道：`tools/Hmi.Cli` → 产物 `hmi.exe`。它同样只是
`Hmi.Automation` 纯函数的薄包装，**stdout 与 MCP 工具结果逐字节一致**（`Hmi.Tests/ProjectCliTests`
的 parity 用例锁住这一点），区别只在于有进程退出码、无需 MCP 客户端配置、可进 CI。

| 能力 | 命令 |
|---|---|
| 工程只读查询 | `hmi info` / `screens` / `screen` / `tags` / `devices` / `alarms` |
| 静态检查与出图 | `hmi check` / `script-check` / `layout --all` / `render --all` |
| 构建与测试 | `hmi build` / `hmi test`（与 MCP 的 `build` / `run_tests` 共用 `BuildRunner`） |
| 进程生命周期 | `hmi status` / `hmi studio -p <工程>` / `hmi runtime -p <工程>` |

**就绪语义**：连接信息文件里的 `ready: true`（`AutomationTokenFile.MarkReady`）。Studio 的端点在
`OnStartup` 里先于工程加载启动，因此「文件存在」并不等于「可调工具」——`hmi studio --wait-ready`
等的就是工程打开后的这句标记。运行端的 `Start` 已在首帧渲染之后，所以它标记即真就绪。

**强制启用**：`hmi studio` / `hmi runtime` 会给子进程设置 `HMI_AUTOMATION_FORCE=1`
（`AutomationSettingsStore.LoadForStartup` 读它，仅本次进程、不写回设置文件），
保证无人值守启动能拿到端点；手动启动 Studio 仍走「设置页显式开启」的默认边界。

详见 `tools/Hmi.Cli/README.md`（命令清单）与 `docs/CLI.md`（场景剧本 + 排障表）。
**改控件/点击/截图仍只能用 MCP**——那些需要 UI 线程亲和性。
