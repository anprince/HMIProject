namespace Hmi.Core;

/// <summary>
/// 设备连接配置。
/// <para>注：原 <c>RetryCount</c> 属性已移除——它从未被驱动读取（UI 能改、实际不生效），
/// 现已从 Studio 设备对话框与运行端系统控制台一并摘除。旧工程文件里多出的该字段在反序列化时被忽略。</para>
/// </summary>
public sealed class DeviceConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public PlcType PlcType { get; set; } = PlcType.ModbusTcp;
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;

    /// <summary>
    /// 读写超时（毫秒）：同时作为连接超时、接收超时（HmiPlcFactory 统一设置）。
    /// 它也是断线发现延迟的主要项——实测首个通信错误 ≈ TimeoutMs + 1.1s
    /// （3000→4.1s，1000→2.1s）。现场如需更快发现断线，可下调到 1000~1500，
    /// 代价是网络抖动时更容易出现单帧失败（失败隔离会把影响限制在单帧）。
    /// </summary>
    public int TimeoutMs { get; set; } = 3000;

    public Dictionary<string, string> Options { get; set; } = new();

    /// <summary>B22: Siemens 系列型号，S1200=默认，S1500=1500 系列</summary>
    public string? SiemensSeries { get; set; }

    /// <summary>
    /// 汇川协议显式选择（<see cref="PlcType.Inovance"/> 时生效）。
    /// <para>
    /// 这里选什么，<c>HmiPlcFactory</c> 就创建什么客户端，不会按系列静默切换。
    /// 旧工程没有该字段（null）时，依次回退到 <c>Options["Protocol"]</c>、
    /// <c>Options["Series"]</c>（Easy → 原生协议），最后按历史默认 Modbus。
    /// </para>
    /// </summary>
    public InovanceProtocol? InovanceProtocol { get; set; }

    /// <summary>
    /// 汇川系列档位（AM/H3U/H5U/Easy），对应 HSL <c>InovanceTcpNet.Series</c> 的地址映射表。
    /// <para>仅显式 Easy 原生协议时要求为 Easy（可留空，默认 Easy）；Modbus 协议允许任意档位。</para>
    /// </summary>
    public string? InovanceSeries { get; set; }
}
