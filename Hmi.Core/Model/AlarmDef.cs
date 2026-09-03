using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>报警触发条件</summary>
public enum CompareOp { Greater, Less, GreaterEqual, LessEqual, Equal, BitOn, BitOff, RateOfChange }

/// <summary>报警定义</summary>
public sealed class AlarmDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>数据来源：变量（从工程变量表读取）或直接地址（直连PLC）</summary>
    public DataSourceType DataSource { get; set; } = DataSourceType.Variable;

    /// <summary>绑定的PLC变量名（变量模式，存储 FullName）</summary>
    public string TagName { get; set; } = "";

    /// <summary>直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为"直接地址"时生效</summary>
    public string? DirectAddress { get; set; }

    /// <summary>直接地址模式下的数据类型（默认Int16）</summary>
    public DataType? DirectDataType { get; set; }

    /// <summary>直接地址模式下的目标设备ID（不填则使用工程首个设备）</summary>
    public string? DirectDeviceId { get; set; }

    public CompareOp Condition { get; set; } = CompareOp.Greater;
    public double Threshold { get; set; }
    public int Priority { get; set; } = 1; // 1=最低, 10=最高
    public string Message { get; set; } = "";
    public bool RequiresAck { get; set; } = true;
    public string? SoundFile { get; set; }
    public string? Group { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>触发延迟（毫秒），条件持续满足超过此时间才触发报警。0=立即触发</summary>
    public int DelayMs { get; set; }

    /// <summary>回差/死区值：触发后需低于阈值减去此值才清除（避免阈值边界抖动）。0=无回差</summary>
    public double Deadband { get; set; }

    /// <summary>报警显示颜色（null=按优先级自动着色，默认红色）</summary>
    public ColorArgb? DisplayColor { get; set; } = ColorArgb.Red;

    /// <summary>位偏移（BitOn/BitOff 时指定检查第几位），null=按整值判断</summary>
    public int? BitIndex { get; set; }

    /// <summary>获取运行时缓存 Key：按 DataSource 选择器路由——变量模式返回 TagName，直接地址模式返回复合 key "deviceId|address"（DirectDeviceId 为空时退化为 address）。</summary>
    /// <remarks>与 <see cref="IHasDataBinding.GetBindingKey()"/> 语义一致，匹配 PollEngine 发布的 BatchUpdate.TagId（=tag.FullName）。
    /// 复合 key 保证相同 PLC 地址在不同设备的报警能正确评估，与虚拟 Tag 名（DeviceId 非空才加前缀）完全对齐。</remarks>
    public string? GetBindingKey()
    {
        if (DataSource == DataSourceType.DirectAddress)
        {
            if (string.IsNullOrEmpty(DirectAddress)) return null;
            return string.IsNullOrEmpty(DirectDeviceId) ? DirectAddress : $"{DirectDeviceId}|{DirectAddress}";
        }
        return !string.IsNullOrEmpty(TagName) ? TagName : null;
    }

    // ─── 派生计算属性（仅供 UI 驱动列显隐/可编辑，不参与序列化） ───

    /// <summary>数据来源是否为工程变量表（变量模式）。</summary>
    [JsonIgnore]
    public bool IsVariableSource => DataSource == DataSourceType.Variable;

    /// <summary>数据来源是否为直接 PLC 地址（直接地址模式）。</summary>
    [JsonIgnore]
    public bool IsDirectSource => DataSource == DataSourceType.DirectAddress;

    /// <summary>是否为布尔/位报警（条件为 BitOn/BitOff）。此时位偏移有效，阈值/死区无意义。</summary>
    [JsonIgnore]
    public bool IsBoolType => Condition is CompareOp.BitOn or CompareOp.BitOff;

    /// <summary>是否为数值报警（非位条件）。此时阈值/延迟/死区有效，位偏移无意义。</summary>
    [JsonIgnore]
    public bool IsNumericType => !IsBoolType;
}

/// <summary>采样组定义</summary>
public sealed class SampleGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public List<string> TagNames { get; set; } = new();
    public int PeriodMs { get; set; } = 1000;
    public int BufferSize { get; set; } = 3600; // 环形缓冲容量
    public bool Store { get; set; }
    public string? StoreTarget { get; set; } // "SQLite" / "CSV"
    public int RetentionDays { get; set; } = 30;
}
