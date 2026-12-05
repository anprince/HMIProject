namespace Hmi.Core;

/// <summary>
/// 汇川以太网协议选择。显式选择是唯一事实来源：选哪个就创建哪个 HSL 客户端，
/// 不允许按系列或其他条件静默切换。
/// <para>
/// 序列化约定：本枚举按数字写入 .hproj（<c>ProjectService</c> 未启用
/// <c>JsonStringEnumConverter</c>），只允许在末尾追加新值。
/// </para>
/// </summary>
public enum InovanceProtocol
{
    /// <summary>Modbus TCP（HSL <c>InovanceTcpNet</c>，默认 502）：仅 X/Y/S/B/M/D/R 软元件。</summary>
    InovanceTcpNet = 0,

    /// <summary>Easy 原生协议（HSL <c>InovanceEasyNet</c>，默认 12939）：支持 UB/UW 等 AutoShop 变量地址。</summary>
    InovanceEasyNet = 1,
}
