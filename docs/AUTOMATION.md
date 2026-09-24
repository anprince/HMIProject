# 自动化服务（MCP）

让外部 AI Agent 与本机运行的 HMI 软件交互：读工程、改画面、调运行端、跑构建测试。

分两条通道，互相独立：

| 通道 | 载体 | 前提 | 能力 |
|---|---|---|---|
| **离线** | `Hmi.Mcp.exe`（stdio） | 无（不需要软件在运行） | 只读：工程结构、布局分析、静态检查、画面渲染 |
| **联机** | Studio / Runtime 内嵌（Streamable HTTP） | 软件已运行且开启自动化服务 | 读 + 写：改控件（可撤销）、运行端导航/读写变量/仿真/截图 |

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

工具（12 个，全部只读或进程外操作，不碰 PLC）：

| 工具 | 用途 |
|---|---|
| `project_info` / `list_screens` / `get_screen` | 工程概览与画面详情 |
| `list_tags` / `list_devices` / `list_alarms` | 变量表 / 设备 / 报警定义 |
| `check_project` | 静态检查（变量引用、启动画面、跳转目标、资源、越界） |
| `analyze_layout` | 布局分析（越界/零尺寸/负坐标/同层重叠） |
| `render_screen` | 画面渲染成 PNG |
| `build` / `run_tests` | 构建与测试（进程外，不需要软件在运行） |
| `echo` | 连通性自检 |

配套 skill：`.codebuddy/skills/hmi-project-audit/`。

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

Studio（22 个）：
- 读：`studio_status` / `list_widget_types` / `get_project_info` / `list_screens` / `get_screen` / `list_tags` / `list_devices` / `list_alarms` / `check_project` / `analyze_layout` / `render_screen`
- 写：`add_widget` / `update_widget` / `delete_widget` / `move_widget` / `select_widget` / `undo` / `redo` / `save_project`
- 画面：`open_screen`（切换当前编辑画面，之后的写操作都作用于它）/ `add_screen`（新建画面）/ `update_screen`（改画面属性：名称 / 分辨率 / 底层引用 / 上层引用 / 遮罩，可撤销）

Runtime（13 个）：
- 读：`runtime_status` / `dump_tag_quality` / `read_tag` / `dump_trend` / `dump_history` / `list_screens` / `navigate` / `list_active_alarms` / `screenshot`
- 写：`write_tag` / `set_sim_value` / `set_sim_behavior` / `ack_alarm`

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

Studio 写工具的三条行为约定（都由真机回归脚本覆盖）：

- **一次调用 = 一步撤销**：`add_widget`（新增 + N 个属性）与 `update_widget`（N 个属性）会在撤销栈里合并成一步，用户按一次 Ctrl+Z 就能回退 agent 的一次操作。
- **文本类控件自动撑开**：调用方未显式给 `Width`/`Height` 时，实现 `IHasMeasurableText` 的控件（如 `TextLabel`）会按文本量算尺寸并撑开——**只增不减**，不覆盖有意设置的尺寸；`add_widget` 返回值里带 `autoFitWidth`/`autoFitHeight`。
- **撤销后清理选中**：撤销/重做把控件从画面上移除时，会剔除已失效的选中项，避免属性面板显示幽灵控件、后续按该 Id 的操作命中无效对象。
- **可预期的失败不抛异常**：画面键写错、控件类型写错这类输入问题返回 `{ "ok": false, "error": "..." }`（错误文本里带可用画面清单／可用类型名），而不是抛异常——MCP 宿主会把异常文本替换成 `An error occurred invoking ...` 这类通用文案，agent 就看不到它必须据以自我纠正的信息了（实测得出）。
- **`update_screen` 先全量校验再落值**：一个字段非法（如宽度 ≤ 0、重名、悬空引用）时**整次调用一个字段都不改**，避免留下半改状态；分层引用可传 `"none"` 清除该层；引用成环、缩小画面导致控件越界属于**警告**（`ok: true` + `warnings`），与 `check_project` 的 Error/Warning 分级一致。

配套 skill：`.codebuddy/skills/hmi-studio-automation/`。

---

## 三、安全边界

- **只绑回环**：`127.0.0.1`，绝不对局域网开放。
- **令牌鉴权**：每次启动随机生成、不落盘（只写本机令牌文件）；`/health` 免鉴权仅用于探测。
- **默认关闭**：未开启时端点不存在。
- **权限分级**：读 / 改工程 / 写运行时变量三级独立开关；越权返回明确中文错误。
- **脱敏**：工具返回值经白名单投影，不含 `AgentSettings.ApiKey`、`User.PasswordHash`、`DeviceConfig.Options` 的值。
- **可撤销**：agent 的所有工程改动都进 Undo 栈，用户可 Ctrl+Z 回退。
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
| 离线工具返回 `isError` | 消息文本即原因；常见是路径不对或工程 JSON 里枚举写成了字符串（枚举须用数字或省略） |

---

## 五、实现要点（改代码前先读）

- `Hmi.Automation` 承载全部可测业务逻辑（投影、布局分析、渲染、权限、审计、进程执行）；`Hmi.Mcp` 与宿主侧的 `*McpTools` 只是薄包装。**业务逻辑放内核**，才能进 `Hmi.Tests` 覆盖率。
- MCP 宿主用的是自己的 `WebApplication` 容器：实例工具类必须经 `AutomationMcpHost.Start` 的 `configureServices` 回调注册，宿主应用（Prism）的注册**不会流入**。
- 所有对 ViewModel / 窗口的访问必须经 `OnUi` / `OnUiAsync` 回到 UI 线程。
- 运行端门面是 `MainWindow.Automation.cs`（partial），通过转发私有成员实现，**不改动任何既有代码**。
