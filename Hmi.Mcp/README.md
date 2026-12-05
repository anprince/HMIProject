# Hmi.Mcp — MCP 入口

> 纯离线只读、只想在脚本/CI 里用的场景，可以不配 MCP 客户端，直接用命令行入口
> `hmi.exe`（`tools/Hmi.Cli`）——输出与本 server 的工具结果逐字节一致。

同一个 exe，两种模式：

| 模式 | 命令 | 作用 | 前提 |
|---|---|---|---|
| **离线工程工具**（默认） | `Hmi.Mcp.exe` | 读工程结构、布局审查、静态检查、画面渲染、跑构建与测试 | 无（不需要 HMI 软件在运行） |
| **联机转发** | `Hmi.Mcp.exe --http-bridge [--role studio\|runtime]` | 把只支持 stdio 的客户端接到运行中的 Studio / Runtime | 目标已启动并启用自动化服务 |

> 支持自定义 HTTP header 的客户端可以直连 `http://127.0.0.1:<port>/mcp`（`Authorization: Bearer <token>`），
> 不必经过转发层。端口与令牌见按角色分开的连接信息文件：
> `%LOCALAPPDATA%\HmiStudio\automation.token.studio.json`（设计端）、`automation.token.runtime.json`（运行端）。

## 构建

```bash
dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release
```

产物：`Hmi.Mcp/bin/Release/net8.0-windows10.0.19041/Hmi.Mcp.exe`

## 接入 MCP 客户端

```json
{
  "mcpServers": {
    "hmi-project": {
      "type": "stdio",
      "command": "<不含空格的路径>/Hmi.Mcp/bin/Release/net8.0-windows10.0.19041/Hmi.Mcp.exe",
      "args": ["--offline"]
    },
    "hmi-studio": {
      "type": "stdio",
      "command": "<不含空格的路径>/Hmi.Mcp/bin/Release/net8.0-windows10.0.19041/Hmi.Mcp.exe",
      "args": ["--http-bridge", "--role", "studio"]
    },
    "hmi-runtime": {
      "type": "stdio",
      "command": "<不含空格的路径>/Hmi.Mcp/bin/Release/net8.0-windows10.0.19041/Hmi.Mcp.exe",
      "args": ["--http-bridge", "--role", "runtime"]
    }
  }
}
```

> - stdio 传输下 stdout 只承载 JSON-RPC，所有日志走 stderr。
> - **Studio 与运行端各配一条联机条目**：两端各写自己的连接信息文件，可同时连着两个进程，互不覆盖。
>   只想连"当前在跑的那个"时可以省掉 `--role`：恰好一个存活就连它，两个都在跑则明确报错并提示指定角色。
> - `--http-bridge` 自己从对应角色的连接信息文件读端口与令牌，**客户端配置里不需要填密钥**。
> - 联机模式下若目标未运行，握手与工具表仍会正常返回（工具表为空），只有真正调用工具才报原因——
>   不会让 server 在客户端里显示成红色失败；但**启用自动化服务后需重载该 server** 才能列出工具。
> - **命令路径有三条硬约束**（实测客户端的 MCP 启动器）：① `args` **不能为空**——为空时它退化成
>   「命令行字符串」模式，先按**空格**切分、再把 `\` 当**转义**吃掉，于是 Windows 路径必然失败
>   （现象：`MCP error -32000: Connection closed` 加一条 `C:UsersSHAppData...` 不是内部或外部命令）；
>   ② `command` 用**正斜杠**（无可转义字符，且 cmd 能正常启动）；③ 路径**不含空格**。
>   仓库路径含空格时先跑配置助手：它建一个不含空格的目录联接（junction，不需要管理员权限）、
>   验证经该路径能启动并握手、打印可直接粘贴的配置片段。
>
>   ```bash
>   pwsh -File Hmi.Mcp/scripts/setup-mcp-path.ps1
>   ```

## 工具清单

离线模式：所有工具都要传 `path`（`.hproj` 文件，或含 `project.json` 的开发模式工程目录）。

| 工具 | 用途 |
|---|---|
| `project_info` | 工程概览：画面/控件/变量/设备/报警数量、基础分辨率、启动画面 |
| `list_screens` | 画面清单（Id/名称/编号/尺寸/控件数/底层上层引用） |
| `get_screen` | 画面详情（含全部控件及其属性）；`screen` 支持 Id / 名称 / 编号 |
| `list_tags` | 变量表（全名/设备/地址/类型/读写/扫描类/单位/注释），可按分组过滤 |
| `list_devices` | 设备清单（含 `inovanceProtocol`/`inovanceSeries` 与 Options **键名**，不含值） |
| `list_alarms` | 报警定义（条件/阈值/优先级/是否启用/数据来源） |
| `check_project` | 静态检查：变量引用、启动画面、跳转目标、资源引用、越界 |
| `script_check` | 脚本编译检查：真实 Roslyn 编译全部启用的脚本，逐脚本错误清单（含行号） |
| `analyze_layout` | 布局分析：越界 / 零尺寸 / 负坐标 / 同层重叠（纯计算，比截图快） |
| `render_screen` | 画面渲染成 PNG（可指定路径与缩放倍数） |
| `build` | 构建解决方案或单个项目（默认 `Hmi.slnx -c Debug -m:1`） |
| `run_tests` | 运行 xUnit 测试，可带 filter，返回通过/失败数与输出尾部 |
| `echo` | 连通性自检 |

联机模式（`--http-bridge`）：工具由目标进程提供——Studio 侧 30 个（`studio_status` / `list_widget_types` /
`add_widget` / `update_widget` / `new_project` / `open_project` / `generate_project_from_config` / `save_project` …），
Runtime 侧 27 个（`runtime_status` / `script_status` / `dump_tag_quality` / `write_tag` / `set_sim_value` /
`dump_history` / `open_popup` / `list_widgets` / `click_widget` / `screenshot` …）。完整清单见 `docs/AUTOMATION.md`。

## 标准工作流

1. `project_info` — 先看规模。
2. `list_screens` — 拿画面清单。
3. 逐个关注画面：`analyze_layout`（快）→ `render_screen`（**看图再下结论**）→ `get_screen`（需要属性细节时）。
4. `check_project` — 收尾体检；Error 必须报给用户，Warning 视情况提示。

Studio 联机模式下，新工程可先用 `generate_project_from_config` 批量生成 `.hproj` 并打开；
之后用 `get_screen` / `update_widget` / `save_project` 继续修改当前工程，**不要重新生成覆盖手改**。
已有工程用 `open_project` 打开；当前工程有未保存改动时会拒绝切换。

## 安全边界

- **离线模式只读**：没有任何写工具，不改工程、不碰设备。
- **脱敏**：返回值经白名单投影，不含 `AgentSettings.ApiKey`、`User.PasswordHash`、`DeviceConfig.Options` 的值。
- **联机模式的写能力由目标端授权**：转发层不额外提权，越权由目标端拒绝并返回中文原因。
- **默认值按角色**：Studio 默认关闭（设置页显式开启）；运行端默认开启但**仅只读**——产线机通常只装运行端，
  默认关闭会让自动化永远开不起来；要写运行时变量必须手改 `%APPDATA%\HmiStudio\automation-settings.runtime.json`
  的 `permissions` 并重启。只绑回环、令牌每次启动随机生成且不落盘，这条边界两端都不变。
- **stdout 纪律**：日志一律 stderr，不污染 JSON-RPC。
- 工程文件本身不加密（见项目根 `README.md` 安全提示），工具读取的内容会进入 Agent 上下文——**不要把含敏感配置的工程交给不可信的 Agent 服务**。

## 冒烟验证

```bash
pwsh -File Hmi.Mcp/scripts/smoke-stdio.ps1                    # 默认模式连通（initialize / tools/list）
pwsh -File Hmi.Mcp/scripts/smoke-tools.ps1                    # 离线端到端（造最小工程 → 查询/检查/渲染/脱敏）
pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role studio      # 联机转发（Studio 侧：握手 + 工具表 + 真实调用）
pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role runtime     # 联机转发（运行端侧）
pwsh -File Hmi.Mcp/scripts/smoke-runtime-scripts.ps1          # 脚本功能真机冒烟（定时/联动触发 + script_status 指标 + 写入落库）
pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1                   # 自动模式：两目标并存时必须明确报错
pwsh -File Hmi.Mcp/scripts/smoke-write-undo.ps1               # 写工具不变式（一次调用一步撤销、无幽灵选中）
```

## 已知格式约束

- 工程 JSON 里的**枚举以数字存储**（`ProjectService` 未注册 `JsonStringEnumConverter`）。手工构造工程文件时，写 `"dataType":"Bool"` 会抛 `JsonException`——要么写数字，要么省略该字段用默认值。
