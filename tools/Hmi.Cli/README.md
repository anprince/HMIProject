# Hmi.Cli — 命令行入口（`hmi.exe`）

> **排查问题 / 无人值守验证的实操手册在 `docs/CLI.md`**（场景剧本、排障表、日志与连接信息位置）。
> 本文只列命令与输出约定。

给 **脚本 / CI / agent** 用的无头入口。它不含任何业务逻辑：每条命令都调用
`Hmi.Automation` 里的同名纯函数（与 `Hmi.Mcp`、Studio/Runtime 的 MCP 工具同源），
把返回值**原样**写到 stdout。因此 CLI 的输出与 MCP 工具的结果逐字节一致
（`Hmi.Tests/ProjectCliTests` 的 parity 用例锁住这一点）。

## 构建

```bash
dotnet build tools/Hmi.Cli/Hmi.Cli.csproj -m:1
```

产物：`tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe`

## 命令

工程命令需要 `-p/--project`（`.hproj` 文件，或含 `project.json` 的开发模式目录）：

| 命令 | 说明 |
|---|---|
| `hmi info -p <工程>` | 工程概览（画面/控件/变量/设备/报警数、分辨率、启动画面） |
| `hmi screens -p <工程>` | 画面清单 |
| `hmi screen -p <工程> <画面键>` | 画面详情（含全部控件属性）；键可为 Id / 名称 / 编号 |
| `hmi tags -p <工程> [--group <分组>]` | 变量表 |
| `hmi devices -p <工程>` | 设备清单（不含密钥值） |
| `hmi alarms -p <工程>` | 报警定义 |
| `hmi check -p <工程>` | 静态检查（变量引用/启动画面/跳转/资源/越界） |
| `hmi script-check -p <工程>` | 脚本 Roslyn 编译检查 |
| `hmi layout -p <工程> <画面键>` | 布局分析：越界/零尺寸/负坐标/同层重叠 |
| `hmi layout -p <工程> --all` | 全部画面聚合，带 `errorCount` / `warningCount` |
| `hmi render -p <工程> <画面键> [-o <文件>] [--scale 2]` | 画面渲染成 PNG |
| `hmi render -p <工程> --all [-o <目录>]` | 全部画面出图（文件名带序号前缀，避免同名覆盖） |

开发命令（不依赖工程）：

| 命令 | 说明 |
|---|---|
| `hmi build [--target <项目\|Hmi.slnx>] [-c Debug\|Release]` | 固定 `-m:1`（WPF `_wpftmp` 竞态） |
| `hmi test [--filter <表达式>]` | 跑 `Hmi.Tests` |

进程命令：

| 命令 | 说明 |
|---|---|
| `hmi status [--role studio\|runtime]` | 打印连接信息（pid/url/工程/是否就绪/进程是否存活），**不含令牌** |
| `hmi studio -p <工程> [--timeout 60] [--exe <path>]` | 启动 Studio 并**等到真正就绪**才返回 |
| `hmi runtime -p <工程> [--timeout 60] [--exe <path>]` | 同上（运行端） |

## 输出与退出码

- **stdout 只有 JSON**（`hmi help` 除外）；诊断信息走 stderr。
- 退出码：

| 码 | 含义 |
|---|---|
| 0 | 成功，且没有 error 级问题 |
| 1 | 用法错误（缺 `-p`、未知命令、非法参数） |
| 2 | 内容问题（`check` 有 Error / `layout` 有 error / `script-check` 有脚本编译失败 / 画面键不存在 / 工程格式不兼容） |
| 3 | IO 或写盘失败（路径不存在、渲染输出目录不可写） |
| 4 | 超时（仅 `hmi studio` / `hmi runtime` 等就绪） |

CI 里典型用法：

```bash
hmi check -p "projects/line1.hproj"    # 退出码非 0 就让流水线红
hmi render -p "projects/line1.hproj" --all -o artifacts/screens
```

## `--wait-ready` 的语义

端点启动与工程打开是两件事：Studio 的自动化端点在 `OnStartup` 里先启动，
此时工程还没加载。所以 CLI 等的是连接信息文件里的 **`ready: true`**
（由宿主在工程打开/首帧渲染完成后写入），不是文件本身出现。

- 目标端自动化服务必须启用。`hmi studio` / `hmi runtime` 会给**子进程**设置
  `HMI_AUTOMATION_FORCE=1`（仅本次进程，不写回设置文件），因此干净机器上也能直接等到就绪；
  手动启动 Studio 时仍需在「参数配置 → 自动化服务(MCP)」里开启。
- 超时会打印进程 pid 与自救指引并返回 4；进程**不会被 CLI 杀掉**（需要时自行 `taskkill /PID <pid>`）。
- `hmi status` 不输出令牌：stdout 常被写进日志或粘进对话，令牌泄露等于把端点交出去。

## 与 MCP 的分工

| 场景 | 用什么 |
|---|---|
| 读工程、出图、布局检查、跑构建测试 | 都可以；CLI 更适合脚本、批处理、CI |
| 改控件、撤销、活体截图、点击、写运行时变量 | **只能用 MCP**（需要 UI 线程亲和性与长生命周期进程） |

`hmi studio` / `hmi runtime` 会把目标进程的控制台日志**转发到本命令的 stderr**（按系统 OEM 代码页
解码后统一写成 UTF-8）——stdout 始终只有 JSON。目标进程不会被本命令结束，需要时自行
`taskkill /PID <pid>`；它的文件日志仍是完整来源（`Hmi.Studio/bin/…/Logs/`）。

## 后续（未做，暂不排期）

见 `TODO.md` 的「F21 剩余部分」：

1. 与 `Hmi.ProjectDoctor` / `Hmi.ProjectImporter` 合并成单一 `hmi` 命令（`hmi doctor` / `hmi generate`）。
2. 二次开发 SDK 样例（控件/驱动插件 + `docs/SDK.md`），等插件体系 F20 定稿后再写。

## 测试

```bash
dotnet test Hmi.Tests/Hmi.Tests.csproj --filter "FullyQualifiedName~ProjectCliTests"
```
