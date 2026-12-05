# Hmi.ProjectImporter

把 PLC 变量表（CSV/INI）与工艺资料转换成 HMIProject 的开发模式工程，可同时打包成单文件 `.hproj`。

仓库自带的 `Config/example.json` 是**占位示例**：路径、IP、轴名、IO 注释全为通用假数据，直接运行会报「源表不存在」。请复制成 `Config/other-machine.json` 后按自己的 PLC 工程填写。

支持两套通讯协议，由配置的 `device.protocol` 显式选择：

| 协议 | 地址形态 | 端口 | 说明 |
|---|---|---|---|
| `InovanceEasyNet`（Easy 原生） | `UB/UW` + 7 位十六进制 | 12939 | 绝对地址直读，能访问全部变量 |
| `InovanceTcpNet`（Modbus，当前默认） | `M0`/`D1500`/`R15050`/`X10` | 502 | 只能访问 M/B/X/Y/D/R 软元件；FB 实例数据区不可寻址 |

## 用法

```powershell
# 从仓库根目录执行：生成开发目录 + 打包单文件分发件
dotnet run --project tools/Hmi.ProjectImporter/Hmi.ProjectImporter.csproj -- `
    --config tools/Hmi.ProjectImporter/Config/other-machine.json `
    --package Projects\示例产线.hproj
```

产物：

- `Projects/示例产线/project.json`（开发模式工程，`Projects/` 已被 `.gitignore` 忽略）
- `Projects/示例产线/address-checklist.md`（现场地址核对清单 + 需 PLC 开放清单）
- `Projects/示例产线.hproj`（`--package` 指定的分发包）

常用参数：

| 参数 | 说明 |
|---|---|
| `--config <path>` | 指定配置；缺省为输出目录下的 `Config/example.json` |
| `--dry-run` | 只解析与统计，不写工程 |
| `--extract-text` | 额外从 `.emtp` 提取 UTF-16 可读串 |
| `--package <path.hproj>` | 同时打包成单文件 `.hproj` 分发包 |

生成逻辑位于 `Hmi.ProjectGeneration` 类库；本项目只是命令行外壳。Studio 的 MCP 生成工具调用同一个 `ProjectGenerationService`，不会出现两套生成规则。

## 在 Studio 里生成并继续修改

开启 Studio 的「自动化服务(MCP)」并授予 `WriteProject` 后，可以直接让 AI 调用：

```text
generate_project_from_config(
  configPath = "<仓库>/tools/Hmi.ProjectImporter/Config/other-machine.json",
  outputPath = "<仓库>/Projects/示例产线/示例产线.hproj",   # 可选；目录会自动拼工程名
  openAfterGenerate = true,                                   # 默认 true
  overwrite = false                                           # 已存在时必须显式 true
)
```

生成成功后会立即在 Studio 打开。之后继续修改走当前工程，**不要重跑生成器**：

```text
get_screen / list_tags / analyze_layout / render_screen
→ add_widget / update_widget / move_widget
→ save_project
```

如果 Studio 没有打开工程，先用 `open_project(path)` 打开已有 `.hproj`。当前工程有未保存改动时，`open_project` 和 `generate_project_from_config` 的打开阶段都会拒绝，避免覆盖手改。

## 新增其他项目

优先只新增配置，不复制 C# 项目：

1. 在 `Config/` 新建 `other-machine.json`，改数据源、设备协议、工程名、输出目录、轴与 IO 注释；
2. 地址规则不同则调整 `address-map.json`（或新增一份映射配置）；
3. 画面/报警规则不同时，在 `Hmi.ProjectGeneration/Profiles/` 增加 profile，并在配置里把 `project.profile` 指向它；
4. 用 `--config` 指定新配置生成。

内置 profile 名为 `vietnam-screw`（历史命名，未随开源改名），对应 21 屏「导航 + 状态条 + 手动/参数/IO 页族」版式，负责报警/配方和关键扫描变量判定。后续若需要「零代码新增版式」，再单独把 `ScreenBuilder` 模板化为布局 DSL。

## 数据源

| 文件 | 用途 |
|---|---|
| `PLC/VarNameAndAddr.csv` | **主数据源**：变量名、`0X` 绝对地址、注释、位宽（UTF-16） |
| `PLC/config.ini` | PLC 连接参数（IP/端口） |
| `PLC/系统变量.gvt` | 报警数组 `Alarm_0..3` 的逐位文本（填到 `*alarm-texts.json`） |
| `HMI/Pic/*.png` | 原 HMI 画面参考图：IO 点注释、画面版式与字段来源（填到配置的 `ioComments`） |
| `HMI/HMI变量.csv` | 辅助：补充轴/气缸变量数据类型、按地址补报警文本 |
| `HMI/*.emtp` / `.exob` | 第三方组态软件专有二进制；仅做可读串参考，不做像素级还原 |

## 地址映射

### Modbus（InovanceTcpNet）

换算逻辑在 `Hmi.Core/ModbusAddressMap.cs`（零依赖、可单测），导入器只做配置桥接：

| 分区 | 绝对地址范围 | 单位 | 示例 |
|---|---|---|---|
| X | `0x000000`–`0x07FFFF` | 1 位（八进制编号） | `0X8` → `X10` |
| Y | `0x080000`–`0x0FFFFF` | 1 位（八进制编号） | `0X80000` → `Y0` |
| M | `0x100000`–`0x17FFFF` | 1 位 | `0X10000B` → `M11` |
| B | `0x200000`–`0x27FFFF` | 1 位（**待现场确认**） | `0X2003E8` → `B1000` |
| D | `0x400000`–`0x4FFFFF` | 16 单位 = 1 字 | `0X405DC0` → `D1500` |
| R | `0x500000`–`0x5FFFFF` | 16 单位 = 1 字 | `0X503E80` → `R1000` |
| — | `≥ 0x2000000` | — | FB 实例数据区，不可映射 → 整条变量跳过 |

分区表可用 `Config/address-map.json` 的 `regions` 覆盖（现场修正 B/S 区不必改代码）。
字区内位宽 1 的变量输出 `D{n}.{bit}`（HSL 支持 `D100.5` 形式）。

### Easy 原生（InovanceEasyNet）

- `0X2100006`（1 位）→ `UB2100006`
- `0X2101020`（32 位）→ `UW2101020`
- `0X100000`（1 位）→ `UB0100000`

## 数组与位展开（Modbus 模式的关键）

| 场景 | 处理 | 例子 |
|---|---|---|
| 字数组（轴实时数据/点位表/产量表） | 按元素展开为 `name[i]`，元素类型由 `arrayTypes` 前缀规则决定 | `afactPosition`（3200 位）→ `afactPosition[0..99]`（Float，D2000 起） |
| 位区打包字节 | 逐点展开为软元件名，注释取 `ioComments` | `X_In0`（8 位）→ `X0`..`X7` |
| 报警位数组 | 按 `expandAlarmArrayElements`（默认 100）逐位展开 | `Alarm_0[0]` → `M6000` |

元素类型规则（`address-map.json` → `arrayTypes`，未命中按命名习惯）：

- `A{轴}_SetPos`、`af*`、`aSetTorque`、`Speed_*_Ratio`、`PositiveSoftLimit`/`NegativeSoftLimit`、`Upper`/`LowerDeviation` → **Float**
- `adi*` → **Int32**；`ai*` → **Int16**；其余 → `defaultWordArrayType`（默认 Int16）
- 展开上限 `maxWordArrayElements`（默认 200），超出按「复合结构」跳过，避免误拆结构体

## 生成策略

- 位宽 1：Bool；8：Byte；16：Int16；32：按变量名/注释推断 Float 或 Int32；大于 32 走上面的数组展开，字符串保留 String，其余复合结构跳过。
- 报警：`Alarm_0..3` 逐位文本取 `*alarm-texts.json`（PLC 实际定义了多少位就生成多少条，未定义位不生成报警定义）。
- 默认 `Scan=Event`（不轮询）；画面/报警引用设 `Slow`（500ms），关键状态（报警位、轴当前位置、使能、模式）设 `Normal`（200ms）。
- 变量裁剪：`tags.pruneUnreferenced=true` 时，画面/报警/配方/取样组都没引用的变量（含数组的未用元素）不写进工程，整组被清空的变量表一并移除。实测某工程开启后由 13443 条降到 281 条（源表照旧全量解析，统计与清单仍报「源表/工程」两个口径）。
- 画面（1024×600，21 张）：首页、操作说明、自动操作、输入信号监控 ×2、输出信号监控 ×2、手动（轨道轴/顶升轴/气缸操作）、参数（轴/位置/时间/系统/调机专用）、配方、报警查询，另加 3 条中层导航条（手动/参数/IO 页族）和 1 张顶层公共状态条（2–17 号页共用）。
- 变量表里没有的绑定不会建控件（`ScreenBuilder.Resolve` 返回 null），需要保留版式的位置用「—」占位或禁用按钮。

## 配置项速查（`Config/example.json`）

| 段 | 关键字段 |
|---|---|
| `device` | `protocol`、`port`、`host`、`series` |
| `project` | `width`/`height`（1024×600）、`startScreenId`、`hmiIp`、`profile`（默认 `vietnam-screw`） |
| `axes` | 画面轴名 ↔ PLC 轴序号、点位名表 |
| `ioComments` | X/Y 逐点中文注释（来自参考图） |
| `source.alarmTextsJson` | 报警文本文件（相对 `Config/`） |
| `tags` | `pruneUnreferenced`（默认 `false`）：只把被画面/报警/配方/取样组引用的变量写进工程；`keepGroups`：整组保留的变量表名（如 `["报警"]`） |
