# 越南螺丝机 HMI 工程说明（Modbus TCP 版）

> 工程目录：`Projects/越南螺丝机/`（开发模式，已被 `.gitignore` 忽略）
> 分发包：`Projects/越南螺丝机2.hproj`
> 旧的 Easy 原生协议版本：`Projects/越南螺丝机.hproj`（保留，未覆盖）
> 生成工具：`tools/Hmi.ProjectImporter/`
> 目标设备：汇川 Easy521，PLC IP `192.168.1.88`，HMI IP `192.168.1.90`

## 1. 这次做了什么

1. **通讯协议从 Easy 原生改为 Modbus TCP**：`PlcType=Inovance`、`InovanceProtocol=InovanceTcpNet`、`InovanceSeries=Easy`、端口 `502`。
2. **标签地址从 `UB/UW` 绝对地址改写为软元件名**（`M0`/`D1500`/`R15050`/`X10`），由 HslCommunication 的 `InovanceTcpNet` 按 H5U/Easy 地址表换算成线圈/保持寄存器。
3. **按 16 张 EBpro 原版参考图（1024×600）还原画面**，替换原先按功能臆造的布局；公共骨架（顶部状态条 + 左侧竖排导航 + 底部黄色故障复位）与青绿配色对齐原版。
4. **补齐三类展开**（否则参考图上的轴/IO/产量数值全为空）：字数组（`afactPosition[0..99]`、`A0_SetPos[0..99]`）、位区打包字节（`X_In0`→`X0..X7`）、报警位数组（`Alarm_0..3`）。
5. **剔除 Modbus 不可达变量**：8,608 条落在 FB 实例数据区（轴结构体/气缸 FB/CT 记录/视觉配方），不入标签表；相关控件按参考图保留版式，数值显示「—」、按钮禁用。

## 2. 画面清单（21 张，1024×600）

| # | 画面 | 说明 |
|---|---|---|
| 1 | 首页 | 公司抬头、时间/日期、登录状态、语言、7 个磁贴导航 |
| 2 | 操作说明 | 开机顺序、手动调试、定位动作、参数修改、报警处理、安全 |
| 3 | 自动操作 | 手动/自动模式切换、自动启动/暂停/复位/停止、机器人速度滑条、实时报警、生产信息、数据监控 |
| 4–7 | 输入信号监控 X0-X37 / X40-X67、输出信号监控 Y0-Y37 / Y40-Y67 | 双列「地址 + 注释 + 状态灯」，注释取自原版截图 |
| 8–10 | 手动 · 轨道轴 / 顶升轴 / 气缸操作 | 轴卡片（使能/报警/报警代码/回零 + 位置/速度/手动速度 + 点动/连续运动/位置保存 + 点位表 + 定位触发）；气缸卡（X 感应点 + 动作按钮） |
| 11–15 | 参数 · 轴 / 位置 / 时间 / 系统 / 调机专用 | 轴参数矩阵（手动速度/自动高中低速/正负软限位/软限位启用）、位置参数（当前位置 + 各轴点位表）、时间参数、系统参数（登录/时间/IP）、调机参数（螺丝数量/Offset） |
| 16 | 配方 | 当前配方名、配方号、已下载配方号、配方调用 |
| 17 | 报警查询 | 报警历史（筛选 + 分页 + 导出）、图例 |
| 18–20 | 中层导航条（手动 / 参数 / IO 页族） | `MiddleScreenId` 指向，与 EBPro 的 Middle underlay 对齐 |
| 21 | 公共状态条（画面编号 90） | 顶部 40px 状态条（主画面跳转 / 设备状态 / 报警灯 + 查看 / 登录 / 时钟）；2–17 号页以 `TopScreenId` 共用这一份，页面内不再各画一条 |

## 3. 地址映射与通讯

AutoShop 变量表使用 `0X` 绝对地址，Modbus 模式按下表换算为软元件名（实现见 `Hmi.Core/ModbusAddressMap.cs`）：

| 分区 | 绝对地址范围 | 单位 | 示例 | 依据 |
|---|---|---|---|---|
| X | `0x000000`–`0x07FFFF` | 1 位（八进制编号） | `0X8` → `X10` | `X_In10=0X8` |
| Y | `0x080000`–`0x0FFFFF` | 1 位（八进制编号） | `0X80000` → `Y0` | `Y_Out0=0X80000` |
| M | `0x100000`–`0x17FFFF` | 1 位 | `0X100000` → `M0`、`0X10000B` → `M11` | `StartButton_HMI`、`AutoMode` |
| B | `0x200000`–`0x27FFFF` | 1 位 | `0X2003E8` → `B1000` | **待现场确认**（仅 `A*_PosOK`） |
| D | `0x400000`–`0x4FFFFF` | 16 单位 = 1 字 | `0X405DC0` → `D1500` | `总颗数`、`A颗数=D1520` |
| R | `0x500000`–`0x5FFFFF` | 16 单位 = 1 字 | `0X503E80` → `R1000` | `A0_SetPos`、`A10_SetPos=R3000` |
| — | `≥ 0x2000000` | — | 不可映射 | FB 实例数据区 |

旁证（两处独立来源）：PLC 自带 Modbus 从站表 `TcpModbusConfig.cfg` 中出现 `D1500..D1539`、`M11`；
PLC 全局变量表 `系统变量.gvt` 中 `Manu_Auto_HMI→D0`、`StartButton_HMI→M0`、`Alarm_0→M6000`、`lightUp→M90`。

HSL 侧换算（`InovanceHelper.PraseInovanceH5UAddress`，Easy 系列复用 H5U）：`M n→寄存器 n`、`D n→n`、`R n→12288+n`、`B n→12288+n`、`X n→63488+八进制`、`Y n→64512+八进制`。
已用 `Hmi.Tests/ModbusAddressMappingTests` 断言最终寄存器号（`M6000→6000`、`D1500→1500`、`R15050→27338`）。

`Hmi.Drivers/HmiPlcFactory.cs` 严格按显式协议创建驱动，不改写端口；协议与端口矛盾时由 `InovanceProtocolResolver` 报错。
Studio 设备对话框可直接在「Modbus TCP / Easy 原生」之间切换。

## 4. 可达性：哪些数据来自 PLC

**可达（走 M/D/R 软元件）**

- 按钮/状态位：`M0` 启动、`M1` 停止、`M2` 复位、`M3` 暂停、`M10/11` 手动/自动模式、`M13` 自动运行中、`M16` 故障中、`M90` 照明 …
- 轴接口（每轴 100 点数组）：`PowerStatus`(使能) `M2000`、`axJogForward/Backward` `M2100/2200`、`axManuHomeExecute` `M2500`、`axHomeDone` `M2700`、`axSavePosition` `M2800`、`axManualGoPos` `M2900`、`axSoftLimitEnable` `M4300`
- 轴实时数据（D 区扁平数组，每轴 1 个 Float）：`afactPosition` `D2000`、`afactVelocity` `D2200`、`afactTorque` `D2400`、`adiErrorID_AxisFB` `D3400`、`adiAxisError` `D3600`
- 轴速度/限位：`afVelocityA/B/C` `D4200/4400/4600`、`afJogVelocity` `D4800`、`Positive/NegativeSoftLimit` `D3800/D4000`、`aSetTorque` `D5600`
- 点位表：`A0..A31_SetPos` `R1000/1200/…/7200`（每轴 200 字）、`Upper/LowerDeviation` `R8600/R8800`
- 产量：`总颗数` `D1500`、`A/B/C/D颗数` `D1520/1522/1524/1526`
- 配方：`当前配方名` `R15000`（String）、`配方号` `R15050`、`下载的配方号` `D1800`、`螺丝数量` `R16000`
- IO：`X0..X136`、`Y0..Y136` 逐点线圈

**不可达（FB 实例数据区，页面上以「—」/禁用呈现）**

时间参数 5 项、气缸动作与到位（`Cylinder*`，852 个变量）、CT 记录（平均 CT/总生产时间/单次循环）、直通模式开关、产品种类、视觉/上传/机器人联机/螺丝屏蔽开关、配方下载触发位。
建议做法见 `Projects/越南螺丝机/address-checklist.md` 第 5 节（含建议镜像的 D/M 段）。

## 5. 报警与 IO 文本

- 报警文本：`Config/alarm-texts.json`，取自 PLC `系统变量.gvt` 中 `Alarm_0..3` 的逐位原文；PLC 实际只定义 12/7/4/22 位，导入器只对这 45 位生成报警定义。
- IO 注释：`Config/vietnam-screw.json` 的 `ioComments`，逐条取自原版 IO 监控截图。

## 6. 轮询策略

- 工程内变量 281 条（开启 `tags.pruneUnreferenced`：源表解析 13,443 条，画面/报警/配方没引用的 13,162 条不写入工程）。
- `Scan=Slow`（500ms）：225 条（画面引用的普通显示）。
- `Scan=Normal`（200ms）：56 条（报警位块、轴当前位置、使能、模式等）。
- `Scan=Event`：0 条（裁剪后不再有「只为当字典」的变量；如需临时读取 PLC 里的其它变量，改用直接地址或把 `pruneUnreferenced` 关掉重生成）。
- 地址可合并：报警位（45 点，PLC 只定义了这几位）按相邻间隔合成少量位读；`afactPosition[0..99]` 按 120 字上限拆 2 次；
  单轮请求从「数百个 UB/UW 独立帧」降到个位数。

## 7. 现场必须核对（按优先级）

1. **轴序号**：`夹紧轴=A0` 已由 `Alarm_1` 伺服报警第 1–7 位文本确证；
   轨道调宽窄轴/中间轨道/顶升轴按参数页列序推断为 `A1/A2/A3` ——
   用「手动 → 轨道轴」的点动按钮逐个确认；若不符，改 `Config/vietnam-screw.json` 的 `axes[].index` 重新生成。
2. **B 区（0x200000）**：按 `B` 处理，只影响 `A*_PosOK` 位数组（当前无画面引用）；
   若现场证实为 S 区或不可读，改 `Config/address-map.json` 的 `regions`。
3. **32 位字序**：当前按 `CDAB`（HSL 对 Inovance Modbus 的默认口径）。
   对点样本：`总颗数`(D1500)、`A颗数`(D1520)、`夹紧轴当前位置`(D2000)；若读成天文数字/负值，说明字序需改为 `ABCD`/`DCBA`。
4. **`螺丝数量[0..5]` 语义**：按 PLC 数组声明顺序推定（设定数量 / 第一面 / 第二面 / 第三面 / 正面 / 当前）。

## 8. 打开与运行

```powershell
# 单文件分发包：Studio「文件 → 打开工程」直接选它
Projects\越南螺丝机2.hproj

# 开发模式工程（目录）
Hmi.Studio\bin\Debug\net8.0-windows10.0.19041\Hmi.Studio.exe Projects\越南螺丝机

# 或直接用 Runtime 加载
Hmi.Runtime\bin\Debug\net8.0-windows10.0.19041\Hmi.Runtime.exe Projects\越南螺丝机
```

首次运行前确认：

1. PLC 的 **Modbus TCP 从站已使能**、端口 `502` 可访问（不再是 Easy 原生 12939）。
2. Studio「工程 → 设备配置」中协议为 `Modbus TCP`、系列 `Easy`、端口 `502`。
3. 手动调试前确认急停、安全门有效；首次只用点动/单步。

## 9. 重新生成

```powershell
dotnet run --project tools/Hmi.ProjectImporter/Hmi.ProjectImporter.csproj -- --dry-run
dotnet run --project tools/Hmi.ProjectImporter/Hmi.ProjectImporter.csproj -- --package Projects\越南螺丝机2.hproj
```

改配置即可调整（无需改代码）：

- `Config/vietnam-screw.json`：IP/端口/分辨率/协议、`axes`（轴名与序号）、`ioComments`（IO 注释）
- `Config/address-map.json`：`regions`（分区表）、`arrayTypes`（数组元素类型规则）、展开上限
- `Config/alarm-texts.json`：报警逐位文本

生成后建议跑：

```powershell
dotnet build -m:1
dotnet test Hmi.Tests/Hmi.Tests.csproj
```

离线审计可用 Hmi.Mcp 的 `check_project` / `analyze_layout` / `render_screen`（只读）。

## 10. 文件清单

- `Projects/越南螺丝机2.hproj`：Modbus 版单文件分发包
- `Projects/越南螺丝机.hproj`：Easy 原生版（保留，未改动）
- `Projects/越南螺丝机/project.json`：开发模式工程定义
- `Projects/越南螺丝机/address-checklist.md`：地址核对 + 需 PLC 开放清单 + 现场核对项
- `Hmi.Core/ModbusAddressMap.cs`：绝对地址 → 软元件名换算（零依赖，可单测）
- `Hmi.Tests/ModbusAddressMappingTests.cs`：换算与 HSL 报文寄存器号断言
- `tools/Hmi.ProjectImporter/`：导入工具与配置（`Config/*.json`）

## 11. 已知限制

1. **未做真机读写验证**：地址换算与寄存器号已离线断言，但「地址内容是否与当前 PLC 程序一致」需现场对点（见第 7 节）。
2. **FB 实例数据区的变量一律不可用**：轴结构体成员（`A*.A.*`）、气缸 FB（`Cylinder*`）、`CT记录.*`、视觉配方等；
   页面上相关控件按参考图保留位置但显示「—」，需要 PLC 侧把值镜像到 D/M 区后改地址。
3. **画面为按参考图重建**，非像素级复刻：字体、图标为通用实现，控件位置按截图估读。
4. **调机专用页的屏蔽开关/机器人联机**当前为禁用占位。
