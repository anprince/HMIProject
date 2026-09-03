namespace Hmi.Core;

/// <summary>
/// SHModbusPro 内存区间配置（纯数据模型，放 Core 以消除循环依赖）。
/// 与 SHModbusPro Server 解耦——Server 构造时接收端口/站号，不内置配置逻辑。
/// 每个 HMI 工程默认带一个内存区间（Runtime 本机 Tag 通过本地驱动读写，始终启用），
/// <see cref="Enabled"/> 仅控制是否开放端口供外部主站访问。
/// 区间长度固定：X/Y 位区各 1M（1,048,576）、M 位区与 D 字区 24 位满量程（16,777,216），
/// X/Y 采用八进制，均在 HSL 扩展内固定，不进配置。
/// </summary>
public sealed class ModbusProSettings
{
    /// <summary>
    /// 是否开放端口供外部主站访问。默认 true。
    /// 内存区间始终启用（Runtime 本机读写）；此开关控制是否监听端口供 PLC/上位机访问。
    /// 设为 false 时仅本机读写，不监听端口、不接受外部连接。
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>监听端口。默认 502（标准 Modbus TCP 端口）。</summary>
    public int Port { get; set; } = 502;

    /// <summary>Modbus 站号。默认 1。</summary>
    public byte Station { get; set; } = 1;
}
