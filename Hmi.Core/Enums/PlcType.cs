namespace Hmi.Core;

/// <summary>支持的 PLC 协议类型</summary>
public enum PlcType
{
    /// <summary>信捷网口</summary>
    XinJE,
    /// <summary>汇川网口（默认 ModbusTCP；Easy 系列在 Options["Series"]="Easy" 时走原生协议 12939）</summary>
    Inovance,
    /// <summary>三菱 FX3U（MC A-1E 帧）</summary>
    MelsecFx3u,
    /// <summary>三菱 FX5U（MC 协议）</summary>
    MelsecFx5u,
    /// <summary>松下 MEWTOCOL</summary>
    Panasonic,
    /// <summary>西门子 S7</summary>
    Siemens,
    /// <summary>Modbus TCP</summary>
    ModbusTcp,
}
