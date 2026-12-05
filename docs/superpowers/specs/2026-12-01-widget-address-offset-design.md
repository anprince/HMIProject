# 控件直接地址偏移（固定偏移 + 索引变量）

- 日期：2026-12-01
- 范围：`Hmi.Core`（地址算术 / 绑定契约 / 画面引用收集）、`Hmi.Controls`（`DataBoundWidget` / 属性面板）、`Hmi.Engine`（运行时解析 / 静态检查）、`Hmi.Runtime`（轮询与读写接线）、`Hmi.Studio`（保存校验）、`Hmi.Tests`
- 不改：工程文件格式版本（仅新增可缺省字段）、报警与配方、变量模式语义

## 1. 背景

控件的「数据」只有两种来源：变量（`TagName`）或直接地址（`DirectAddress`，运行时自动合成虚拟 Tag 轮询）。
做数组 / 多工位画面时，一组同构控件必须逐个改地址或逐个建变量，无法复用；主流 HMI（威纶通等）都有
「地址偏移」，配合索引寄存器让整屏控件跟着一个索引移动。

本方案给 `DirectAddress` 模式加两级偏移，并保证**读、写、轮询、缓存键、静态检查走同一条地址解析链**。

## 2. 语义

| 属性 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `DirectAddressOffset` | `int` | `0` | 设计期固定元素偏移 |
| `DirectAddressOffsetTag` | `string?` | `null` | 索引变量（变量表 FullName），运行时取其整数值 |

- 最终元素偏移 = `DirectAddressOffset + 索引变量当前值`（取不到按 0）。
- 最终地址 = 基地址按「元素宽度 × 元素偏移」移动；`DataSource != DirectAddress` 时两个属性被忽略。
- `EffectiveDirectAddress = 解析结果 ?? 基地址`，`GetBindingKey()`、`Screen.GetAllReferencedTagNames`、
  写入路径统一用它——任一处用基地址就会出现"显示对了但写到别的寄存器"。

### 2.1 元素宽度（`Hmi.Core/PlcAddressOffset`）

| DataType | 字区步长 |
|---|---|
| `Bool` | 位区 1 位；字区 1 字 |
| `Byte` | 1 字（西门子 1 字节） |
| `Int16` / `UInt16` | 1 |
| `Int32` / `UInt32` / `Float` | 2 |
| `Int64` / `UInt64` / `Double` | 4 |
| `String` / `Raw` | 1（长度未知，按 1 字） |

- 位区（`X/Y/M/B/S`）步长恒为 1，与类型无关；
- `X`/`Y` 按八进制进位（`X7 + 1 → X10`），其余十进制；
- 西门子地址数字是字节偏移：字类 ×2（`MW100 + 1×Int16 → MW102`），`Byte` ×1；
- 明确报错、不猜测：点位地址（`M0.0` / `D100.5`）、无尾随数字的地址、偏移后为负、非法八进制；
- `AddressParser.DefaultDataType(address)` 统一"位区 → Bool、其余 → Int16"的默认类型口径。

## 3. 运行时

```
DirectAddress=D100 + Offset=1 + OffsetTag=参数.索引
  → AddressOffsetResolver（200ms / 每次重建扫描组前）读索引 → SetResolvedDirectAddress("D101")
  → GetBindingKey() = "设备|D101"
  → Screen.GetAllReferencedTagNames 收集 D101 + 索引变量名
  → ResolveVisibleTags 建虚拟 Tag → PollEngine 轮询 → 刷新/写入同一地址
```

- 索引质量非 `Good`、变量解析不到 → **沿用上次有效索引**（首次 0），避免通讯抖动把整屏弹回数组首元素。
- 只有生效地址集合真的变化才 `RebuildScanGroups`，且 ≥300ms 节流；1 秒内多次变化提示一次（索引绑了每周期都变的变量是误用）。
- 索引变量本身必须进入轮询集合，否则永远拿不到值。
- 写路径先刷新该控件的偏移再取 key；滑块防抖在落笔时刻重算地址。
- 顺带修复：直接地址元数据收集改为递归 `GroupContainer`（此前组内直接地址控件会被兜底成默认设备/Int16）。

## 4. Studio / 静态检查

- 属性面板：两行仅在「数据来源=直接地址」时显示（`DataSourceVisibilityMap`）；索引用 TagPicker。
- 保存前校验（不阻断）：变量模式误配偏移、索引变量不在变量表、基地址不可偏移；`DeleteTag` 把索引变量计入引用。
- `ProjectChecker`：同类问题输出 Warning（索引变量不存在 / 变量模式偏移不生效 / 地址不可偏移）。

## 5. 不做

- 变量模式偏移、报警 / 配方偏移、批量递增或"复制并递增"工具、点位地址（`M0.0`）偏移、
  动态索引的 TagCache 裁剪（旧索引键会残留，数量受访问过的索引值上限约束）。

## 6. 验证

- 单测：`Hmi.Tests/PlcAddressOffsetTests`（各类型步长 / 八进制 / 西门子 / 错误分支）、
  `AddressOffsetResolverTests`（静态偏移、索引叠加、质量保持、不可偏移回退 + 端到端读路径轮询）、
  `DirectAddressBindingTests`（有效地址 → 绑定 key / 收集口径 / 克隆）、`ProjectCheckTests`（静态检查）。
- 手工：本机内存工程放两个同基址控件（偏移 0 / 1）+ 一个索引变量控件，运行端确认分别读不同地址、
  改索引后地址跟随即时生效、写入落在偏移后的地址；旧工程打开后偏移为 0、行为不变。
