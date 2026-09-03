namespace Hmi.Core;

/// <summary>设备连接配置</summary>
public sealed class DeviceConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public PlcType PlcType { get; set; } = PlcType.ModbusTcp;
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public int TimeoutMs { get; set; } = 3000;
    public int RetryCount { get; set; } = 3;
    public Dictionary<string, string> Options { get; set; } = new();

    /// <summary>B22: Siemens 系列型号，S1200=默认，S1500=1500 系列</summary>
    public string? SiemensSeries { get; set; }
}
