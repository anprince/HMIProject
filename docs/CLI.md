# 命令行入口（`hmi.exe`）——用法与调试手册

> 面向**后续会话/Agent/同事**：拿到这个仓库时如果不读这份文档，很可能仍然只会用 MCP 或直接开 Studio，
> 于是重复踩下面「排障」里的坑。命令清单与实现说明在 `tools/Hmi.Cli/README.md`，本文只讲**怎么用它定位问题**。

`hmi.exe` = 无头入口：把 `Hmi.Automation` 里的纯函数接到命令行上，stdout 只有 JSON（与对应 MCP 工具
结果逐字节一致），靠**退出码**表达成败。所以它能进 CI、能被脚本判断、也能被 agent 当 shell 命令直接跑。

---

## 一、先分清三种入口的适用场景

| 要做的事 | 用什么 | 原因 |
|---|---|---|
| 读工程、出图、查布局、跑构建测试 | **`hmi.exe`** 或 MCP 离线工具（二者结果一致） | 不需要 GUI；CLI 有退出码、可批处理 |
| 无人值守启动 Studio/Runtime 并**确认真的起来了** | **`hmi.exe studio/runtime --wait-ready`** | MCP 无法"启动进程并等就绪" |
| 改控件、撤销、点击、活体截图、写运行时变量 | **只能 MCP**（Studio/Runtime 内嵌端点） | 需要 UI 线程亲和性与长生命周期进程 |
| 人工看画面、调样式 | Studio 界面 | —— |

补充：`tools/Hmi.ProjectDoctor`（旧格式诊断/修复）与 `tools/Hmi.ProjectImporter`（PLC CSV → 工程）
仍是**独立 exe**，尚未合并进 `hmi.exe`（见 `TODO.md` 的「F21 剩余部分」）。

仓库自带 `samples/demo-line.hproj`（21 屏 / 281 变量 / 45 报警，合成数据），下列命令都可以直接拿它试，不需要自己的工程。

---

## 二、构建与定位

```bash
dotnet build tools/Hmi.Cli/Hmi.Cli.csproj -m:1
# 产物（下称 $HMI）：
#   tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe
```

**⚠ 一个容易找错的地方**：`Hmi.Runtime` 的 `OutputPath` 被重定向到 `Hmi.Studio\bin\$(Configuration)\`
（见 `Hmi.Runtime/Hmi.Runtime.csproj`），所以两个应用的 exe 都在 **Studio 的 bin 目录**里：

```
Hmi.Studio/bin/Debug/net8.0-windows10.0.19041/Hmi.Studio.exe
Hmi.Studio/bin/Debug/net8.0-windows10.0.19041/Hmi.Runtime.exe
```

`hmi studio/runtime` 会自己向上找含 `Hmi.slnx` 的仓库根去定位这两个 exe；找不到时报
「先在仓库根运行 dotnet build -m:1」，也可以用 `--exe <完整路径>` 直接指定。

---

## 三、命令速查

```bash
$HMI help                                    # 完整命令清单（唯一非 JSON 输出）

# 工程只读
$HMI info        -p <工程>                   # 画面/控件/变量/设备/报警数、分辨率、启动画面
$HMI screens     -p <工程>
$HMI screen      -p <工程> <画面键>           # 画面键 = Id / 名称 / 编号
$HMI tags        -p <工程> [--group <分组>]
$HMI devices     -p <工程>
$HMI alarms      -p <工程>
$HMI script-check -p <工程>                  # 真实 Roslyn 编译全部脚本

# 体检与出图
$HMI check       -p <工程>                   # 有 Error → 退出码 2
$HMI layout      -p <工程> <画面键> | --all   # 越界/零尺寸/负坐标/同层重叠
$HMI render      -p <工程> <画面键> | --all [-o <文件或目录>] [--scale 2]

# 构建/测试（固定 -m:1）
$HMI build       [--target <项目|Hmi.slnx>] [-c Debug|Release]
$HMI test        [--filter <表达式>]

# 进程生命周期
$HMI status      [--role studio|runtime]     # pid/url/工程/ready/alive（不含令牌）
$HMI studio      -p <工程> [--timeout 60] [--exe <path>]
$HMI runtime     -p <工程> [--timeout 60] [--exe <path>]
```

**退出码**（脚本判断依据，别去 grep 中文文案）：

| 码 | 含义 |
|---|---|
| 0 | 成功，且无 error 级问题 |
| 1 | 用法错误（缺 `-p`、未知命令、非法参数） |
| 2 | 内容问题（`check` 有 Error / `layout` 有 error / `script-check` 有脚本编译失败 / 画面键不存在 / 工程格式不兼容） |
| 3 | IO 失败（路径不存在、渲染写盘失败、目标 exe 找不到） |
| 4 | 超时（仅 `studio`/`runtime` 等就绪） |

---

## 四、典型调试剧本

### 剧本科普：工程打不开 / 报格式不兼容

```bash
$HMI check -p "Projects/x.hproj"; echo $?     # 2 = 有硬错误
# 格式不兼容（schemaVersion 或已删除字段）时，用离线工具看细节并升级：
tools/Hmi.ProjectDoctor/bin/Debug/net8.0-windows10.0.19041/Hmi.ProjectDoctor.exe inspect "Projects/x.hproj"
... Hmi.ProjectDoctor.exe fix "Projects/x.hproj" --out "Projects/x.fixed.hproj"
```
运行时不保留旧格式兼容分支——**旧工程只能靠 ProjectDoctor 转换**，别去改加载代码。

### 剧本：画面看着不对

```bash
$HMI layout -p "Projects/x.hproj" --all        # 先纯计算，秒级，比截图快
$HMI render -p "Projects/x.hproj" --all -o artifacts/screens
# 然后**真的看图**（用图片查看能力打开 PNG），不要只看 JSON 就下结论
```
出图是设计模式渲染（不含选中手柄），并且带分层画面（底层/中层/顶层），与运行端/设计画布同口径。

### 剧本：变量/设备/报警对不上

```bash
$HMI tags    -p "Projects/x.hproj" --group <分组>
$HMI devices -p "Projects/x.hproj"        # Options 只给键名，不给值（脱敏）
$HMI alarms  -p "Projects/x.hproj"
$HMI check   -p "Projects/x.hproj"        # 悬空变量引用 = Warning；跳转目标缺失 = Error
```

### 剧本：脚本改动后没生效

```bash
$HMI script-check -p "Projects/x.hproj"   # 与 Runtime 预编译同口径，逐脚本给行号错误
```

### 剧本：改完代码要自检

```bash
dotnet build -m:1 2>&1 | findstr /C:"Error(s)" /C:"Warning(s)"   # 必须 0 警告 0 错误
dotnet test                                                     # 全绿再谈收尾
$HMI check -p "samples/demo-line.hproj"                          # 仓库自带示例工程跑一遍
```

### 剧本：无人值守起 Studio/Runtime 并确认可用

```bash
$HMI studio  -p "Projects/x.hproj" --wait-ready --timeout 90
$HMI status  --role studio
$HMI runtime -p "Projects/x.hproj" --wait-ready --timeout 90
```
成功时 stdout 形如 `{"ok":true,"pid":…,"role":"studio","url":"http://127.0.0.1:…/mcp",…}`。
**进程不会被 CLI 结束**，用完自己 `taskkill /PID <pid>`；强杀会留下 `ready:true, alive:false`
的残留连接信息，`hmi status` 会如实标成 `alive:false`（不是 bug）。

---

## 五、排障表

| 症状 | 原因 | 处理 |
|---|---|---|
| 退出码 0 但 `{"ok": false}` | 该命令的判定来源没接上 | 判定来源不止一种：顶层 `ok`（画面键类）、`errorCount`（`check`）、`scripts[].ok`（`script-check`）。新增命令务必同时定义退出码，否则 CI 永远看到 0 |
| `status` 里 `alive:false` | 进程被强杀，连接信息文件残留 | 正常现象；重启目标会覆盖，或忽略（读取方都按 pid 判活） |
| `status` 里空数组 | 目标端自动化服务未启用 | Studio：设置页开启；无人值守：`hmi studio` 会为子进程设 `HMI_AUTOMATION_FORCE=1` |
| `studio --wait-ready` 一直超时（4） | ① 工程打开了但有**模态弹窗**（格式不兼容对话框挡住流程）② 工程路径与请求不一致 ③ 自动化没启用 | 看 stderr 转发的宿主日志 + `%…%/Logs/Studio-*.log`；先 `hmi check` 确认工程能打开 |
| 找不到 `Hmi.Studio.exe` | 没构建，或从非仓库目录运行 | 仓库根 `dotnet build -m:1`，或 `--exe <完整路径>` |
| 报 `stdout` 里混入日志 | 已修：`Launcher` 重定向子进程输出并转发到 **stderr** | 若再次出现，检查是否有人绕开 `Launcher` 直接 `Process.Start` |
| 转发日志中文乱码 | 子进程按系统 OEM 代码页写字节，按 UTF-8 解就是乱码 | 已修：`Launcher` 用 `CodePagesEncodingProvider` 按 OEM 解码后转 UTF-8 |
| `build` 报 `InitializeComponent` 不存在等假错误 | 并行构建的 `_wpftmp` 竞态 | 一律 `-m:1`（`hmi build` 已内置） |
| 路径含空格/中文报错 | 未加引号 | 命令里给路径加引号：`-p "samples/demo-line.hproj"` |
| `layout --all` / `render --all` 的输出形状与 MCP 不同 | 聚合是 CLI 独有形态（MCP 一次只处理一个画面） | 单画面命令才保证与 MCP 逐字节一致，parity 用例只覆盖单画面 |

**读日志的位置**（转发只是方便，完整来源是文件）：

```
Hmi.Studio/bin/Debug/net8.0-windows10.0.19041/Logs/Studio-YYYY-MM-DD.log
Hmi.Studio/bin/Debug/net8.0-windows10.0.19041/Logs/Runtime-YYYY-MM-DD.log
%LOCALAPPDATA%\HmiStudio\automation.token.{studio|runtime}.json   # 端口/令牌/是否就绪
%APPDATA%\HmiStudio\automation-settings.{role}.json               # 自动化开关与权限
```

---

## 六、改这块代码时的三条硬约束

1. **CLI 不写业务逻辑**：每条命令只能加载工程 + 调 `Hmi.Automation` 的既有纯函数。
   `Hmi.Tests/ProjectCliTests` 的 parity 用例（CLI stdout 与对应 MCP 工具输出逐字节相等）会直接失败。
2. **stdout 只有 JSON**：诊断、进度、宿主日志一律 stderr。`help` 是唯一例外。
3. **判定读结构不读文案**：退出码用 `JsonDocument`/`JsonNode` 读 `errorCount` / `severity` / `ok`，
   不要 `Contains("错误")`——文案会随人改。

新增命令的步骤：在 `tools/Hmi.Cli/Program.cs` 的 switch 里加分支 → 在 `ProjectCommands` 加一个
「调纯函数 + 定退出码」的方法 → 在 `Hmi.Tests/ProjectCliTests` 加 parity 与退出码用例 →
更新 `tools/Hmi.Cli/README.md` 的命令表与本文速查。

---

## 七、相关文档

- `tools/Hmi.Cli/README.md` —— 命令清单、输出约定、与 MCP 的分工
- `docs/AUTOMATION.md` 第六节 —— CLI 在自动化体系中的位置、就绪标记的语义
- `TODO.md`「F21 剩余部分」—— 待合并三个 CLI 工具、二次开发 SDK 样例
- `tools/Hmi.ProjectDoctor/README.md` —— 旧工程格式诊断与升级
