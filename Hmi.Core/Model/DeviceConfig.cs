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
}
