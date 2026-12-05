using System.IO;
using System.Text;
using Hmi.Core;

namespace Hmi.ProjectGeneration.Services;

/// <summary>生成现场地址校验清单：映射规则、不可达分类统计、需 PLC 开放清单、待现场确认项。</summary>
public static class ChecklistWriter
{
    public static async Task WriteAsync(string path, Project project, TagImportResult import,
        IReadOnlyCollection<string> missingTags, ImportOptions options, InovanceProtocol protocol,
        IAbsoluteAddressMapper mapper)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var device = project.Devices.FirstOrDefault();
        var tags = project.AllTags.ToList();
        var sb = new StringBuilder();

        sb.AppendLine($"# {project.Name} 地址校验清单");
        sb.AppendLine();
        sb.AppendLine($"> 生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"> 工程：{project.Name}（{project.BaseResolution.Width:F0}×{project.BaseResolution.Height:F0}）");
        // 开启变量裁剪时，工程里的变量数少于源表解析数：现场核对需要用「工程变量」口径
        var pruned = import.Tags.Count - tags.Count;
        sb.AppendLine($"> 变量：{tags.Count} 条；报警：{project.AllAlarms.Count()} 条；画面：{project.Screens.Count} 张");
        if (pruned > 0)
            sb.AppendLine($"> 变量裁剪：源表解析 {import.Tags.Count} 条，未被画面/报警/配方引用的 {pruned} 条未写入工程");
        sb.AppendLine();

        sb.AppendLine("## 1. 通讯配置");
        sb.AppendLine();
        sb.AppendLine($"- 设备：{device?.Name}（`{device?.Id}`）");
        sb.AppendLine($"- PlcType：`{device?.PlcType}`");
        sb.AppendLine($"- 协议：`{protocol}`（系列 `{options.Device.Series}`）");
        sb.AppendLine($"- IP / 端口：`{device?.Host}` / `{device?.Port}`");
        sb.AppendLine($"- 超时：`{device?.TimeoutMs}` ms");
        sb.AppendLine(protocol == InovanceProtocol.InovanceTcpNet
            ? "- 驱动：`HslCommunication.Profinet.Inovance.InovanceTcpNet`（Series=Easy，按 H5U/Easy 地址表换算为线圈/保持寄存器）"
            : "- 驱动：`HslCommunication.Profinet.Inovance.InovanceEasyNet`（Easy 原生协议，UB/UW 绝对地址）");
        sb.AppendLine();

        sb.AppendLine("## 2. 地址映射规则");
        sb.AppendLine();
        sb.AppendLine(mapper.Describe());
        sb.AppendLine();
        sb.AppendLine("| 分区 | 绝对地址范围 | 单位 | 输出示例 | 依据 |");
        sb.AppendLine("|---|---|---|---|---|");
        sb.AppendLine("| X | `0x000000`–`0x07FFFF` | 1 位 | `0X0` → `X0`、`0X8` → `X10` | 八进制编号（`X_In10=0X8`） |");
        sb.AppendLine("| Y | `0x080000`–`0x0FFFFF` | 1 位 | `0X80000` → `Y0` | 同上 |");
        sb.AppendLine("| M | `0x100000`–`0x17FFFF` | 1 位 | `0X100000` → `M0`、`0X10000B` → `M11` | `StartButton_HMI`、`AutoMode` |");
        sb.AppendLine("| B | `0x200000`–`0x27FFFF` | 1 位 | `0X2003E8` → `B1000` | **待现场确认**（仅 A*_PosOK 位数组） |");
        sb.AppendLine("| D | `0x400000`–`0x4FFFFF` | 16 单位=1 字 | `0X405DC0` → `D1500` | `总颗数`、`A颗数=D1520` |");
        sb.AppendLine("| R | `0x500000`–`0x5FFFFF` | 16 单位=1 字 | `0X503E80` → `R1000` | `A0_SetPos`、`A10_SetPos=R3000` |");
        sb.AppendLine("| — | `≥ 0x2000000` | — | 不可映射 | FB 实例数据区，Modbus 无对应软元件 |");
        sb.AppendLine();
        sb.AppendLine("旁证：PLC 自带 Modbus 从站表 `TcpModbusConfig.cfg` 中出现 `D1500..D1539`、`M11`；");
        sb.AppendLine("PLC 全局变量表 `系统变量.gvt` 中 `Manu_Auto_HMI→D0`、`StartButton_HMI→M0`、`Alarm_0→M6000`、`lightUp→M90`，与本表一致。");
        sb.AppendLine();

        sb.AppendLine("## 3. 数据源说明");
        sb.AppendLine();
        sb.AppendLine("- **主数据源**：`PLC/越南螺丝机/VarNameAndAddr.csv`（AutoShop PLC 变量表：名称 / 0X 绝对地址 / 注释 / 位宽）。");
        sb.AppendLine("- **报警文本**：`Config/alarm-texts.json`，取自 PLC `系统变量.gvt` 中 `Alarm_0..3` 报警数组的逐位原文。");
        sb.AppendLine("- **IO 注释**：`Config/vietnam-screw.json` 的 `ioComments`，取自 EBpro 原版 IO 监控画面。");
        sb.AppendLine("- `HMI/HMI变量_new.csv`（34,271 条）属于 `ASD厂NV自动收板设备`，仅用于同名变量类型补充，**不是螺丝机变量清单**。");
        sb.AppendLine();

        sb.AppendLine("## 4. 不可达变量（已剔除）");
        sb.AppendLine();
        sb.AppendLine($"合计跳过 {import.Skipped.Count} 条（残片行另计 {import.MalformedRows} 条）。按原因分类：");
        sb.AppendLine();
        sb.AppendLine("| 分类 | 数量 | 说明 |");
        sb.AppendLine("|---|---|---|");
        foreach (var pair in import.SkippedByCategory.OrderByDescending(p => p.Value))
        {
            sb.AppendLine($"| {pair.Key} | {pair.Value} | {DescribeCategory(pair.Key)} |");
        }
        sb.AppendLine();

        if (import.Skipped.Count > 0)
        {
            sb.AppendLine("前 20 条样例：");
            sb.AppendLine();
            sb.AppendLine("| 变量 | 绝对地址 | 位宽 | 分类 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var item in import.Skipped.Take(20))
                sb.AppendLine($"| `{Escape(item.Name)}` | `{item.AbsoluteAddress}` | {item.BitWidth} | {item.Category} |");
            sb.AppendLine();
        }

        sb.AppendLine("## 5. 需 PLC 侧开放（画面已保留版式，数值显示「—」/按钮禁用）");
        sb.AppendLine();
        sb.AppendLine("| 画面 | 项目 | PLC 侧原位置 | 建议 |");
        sb.AppendLine("|---|---|---|---|");
        sb.AppendLine("| 时间参数 | 轨道进料防呆/到位时间、进出料超时、出料延时、安全门关延时 | FB 实例数据区 | 镜像到 `D` 区空闲段（如 D7000 起），HMI 改地址即可 |");
        sb.AppendLine("| 气缸操作 | 气缸动作按钮（下降/上升、缩回/伸出、真空） | `Cylinder*.ib_*`（0x2100000 区） | 把 `ib_气缸原点触发/动点触发` 与复位按钮镜像到 M 区 |");
        sb.AppendLine("| 气缸操作 | 模组动作（对接/一段/三段/皮带轨道、正反转、电批拧紧、电批自由旋转） | FB 实例数据区 | 同上，镜像为 M 位 |");
        sb.AppendLine("| 自动操作 | 直通模式开关 `ThroughMode_HMI`、蜂鸣器 | `0x2100000`（FB） | 读状态可用 `Throughing`(M14)；写入需镜像 M 位 |");
        sb.AppendLine("| 自动操作 | 上轮 CT / 当前 CT | `CT记录.*`（0x2000800 区） | 镜像到 D 区；产量已改用 `总颗数` D1500 |");
        sb.AppendLine("| 调机专用 | 视觉屏蔽 ×3、机器人扫码屏蔽、机器人联机 | FB 实例数据区 | 镜像为 M 位 |");
        sb.AppendLine("| 配方 | 下载/上传触发、1#/2# 配方选择 | FB 实例数据区 | 镜像为 M 位；配方号读写已可用（R15050 / D1800） |");
        sb.AppendLine();

        sb.AppendLine("## 6. 画面中缺失的绑定变量");
        sb.AppendLine();
        if (missingTags.Count == 0)
        {
            sb.AppendLine("无。所有画面绑定均在变量表中找到。");
        }
        else
        {
            sb.AppendLine($"共 {missingTags.Count} 个（多为上一节「需 PLC 开放」项，已在画面上以「—」占位）：");
            sb.AppendLine();
            foreach (var name in missingTags.OrderBy(x => x))
                sb.AppendLine($"- `{name}`");
        }
        sb.AppendLine();

        sb.AppendLine("## 7. 现场必须核对（按优先级）");
        sb.AppendLine();
        sb.AppendLine("1. **轴序号**：`夹紧轴=A0` 已由 `Alarm_1` 伺服报警第 1–7 位文本确证；");
        sb.AppendLine("   轨道调宽窄轴 / 中间轨道 / 顶升轴 按参数页列序推断为 A1 / A2 / A3，");
        sb.AppendLine("   请用「手动 → 轨道轴」页的点动按钮逐个确认轴动作方向与页面对应关系；");
        sb.AppendLine("   若不符，改 `Config/vietnam-screw.json` 的 `axes[].index` 重新生成即可。");
        sb.AppendLine("2. **B 区（0x200000）**：目前按 `B` 处理，只影响 `A*_PosOK` 位数组（当前无画面引用）；");
        sb.AppendLine("   若现场证实为 S 区或不可读，改 `Config/address-map.json` 的 `regions` 重新生成。");
        sb.AppendLine("3. **32 位字序**：当前按 `CDAB`（HSL 对 Inovance Modbus 的默认口径）。对点样本：");
        sb.AppendLine("   `总颗数`(D1500)、`A颗数`(D1520)、`夹紧轴当前位置`(D2000) —— 若读成天文数字或负值，");
        sb.AppendLine("   说明字序应为 `ABCD`/`DCBA`，需在 `PlcProtocolLimits` 里调整该设备的 `WordOrder`。");
        sb.AppendLine("4. **调机专用页 `螺丝数量` 索引**：当前按 `螺丝数量[0..5]` 依次对应「设定数量 / 第一面 / 第二面 / 第三面 / 正面 / 当前」，");
        sb.AppendLine("   属按 PLC 数组声明顺序推定，需现场对点确认。");
        sb.AppendLine();

        sb.AppendLine("## 8. 轮询策略");
        sb.AppendLine();
        sb.AppendLine($"- 默认：`Scan=Event`（不轮询），共 {tags.Count(t => t.Scan == ScanClass.Event)} 条。");
        sb.AppendLine($"- 画面/报警引用：`Scan=Slow`（500ms），共 {tags.Count(t => t.Scan == ScanClass.Slow)} 条。");
        sb.AppendLine($"- 关键状态：`Scan=Normal`（200ms），共 {tags.Count(t => t.Scan == ScanClass.Normal)} 条。");
        sb.AppendLine("- 位区与字区地址由轮询引擎按「寄存器类型 + 位/字区」自动合并成块读；");
        sb.AppendLine("  Modbus 单次读上限按 120 字 / 1920 位控制。");
        sb.AppendLine();

        sb.AppendLine("## 9. 现场校验步骤");
        sb.AppendLine();
        sb.AppendLine("1. 确认 PLC 的 Modbus TCP 从站已使能、端口 `502` 可访问（不是 Easy 原生 12939）。");
        sb.AppendLine("2. 在 Studio 打开工程，核对设备属性：协议 `Modbus TCP`、系列 `Easy`、端口 `502`。");
        sb.AppendLine("3. 运行 Runtime，先看顶部状态条 `设备状态`（`MachineState1` D2）与 `报警消息` 灯是否刷新。");
        sb.AppendLine("4. 打开「IO 查询」页，对照实物确认 X/Y 点灯与注释一致（八进制编号，注意 X8/X9 不存在）。");
        sb.AppendLine("5. 手动页逐个点动确认轴序号；确认前不要按压「定位触发」。");
        sb.AppendLine("6. 参数页写入前确认设备停止；写入后回读核对。");
        sb.AppendLine("7. 任何写入操作前确认设备处于安全状态；本工具不会主动连接或写入 PLC。");
        sb.AppendLine();

        sb.AppendLine("## 10. 已知限制");
        sb.AppendLine();
        sb.AppendLine("- 报警数组按 100 位展开；`Alarm_0` 用 12 位、`Alarm_1` 用 7 位、`Alarm_2` 用 4 位、`Alarm_3` 用 22 位，其余未定义位已在 Studio 中标注为占位文本，可按需禁用。");
        sb.AppendLine("- 轴结构体（`A*.A.*`）、气缸 FB（`Cylinder*`）、`CT记录.*`、视觉/机器人相关变量均在 FB 实例数据区，Modbus 不可寻址。");
        sb.AppendLine("- 未做真机读写验证：地址换算与报文寄存器号已用 HSL 的 `TranslateToModbusAddress` 离线断言，但「地址内容是否与当前 PLC 程序一致」需现场对点。");

        await File.WriteAllTextAsync(path, sb.ToString(), Encoding.UTF8);
    }

    private static string DescribeCategory(string category) => category switch
    {
        SkipCategories.FbRegion => "FB 实例数据区（轴结构体 / 气缸 FB / CT 记录 / 视觉配方等），Modbus 无软元件可寻址",
        SkipCategories.UnknownRegion => "绝对地址不在已定义分区（多为结构体内部偏移）",
        SkipCategories.Unaligned => "字区地址未按 16 个单位对齐，无法定位寄存器",
        SkipCategories.PackedBit => "位区打包变量，展开失败",
        SkipCategories.Aggregate => "超出展开上限的复合结构/字符串数组",
        SkipCategories.Malformed => "地址字段不是 0X 绝对地址",
        _ => "其它"
    };

    private static string Escape(string text)
        => text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
