using HslCommunication;
using HslCommunication.Core;
using HslCommunication.ModBus;
using Hmi.Core;
using HslCommunication.Profinet.XINJE;

namespace Hmi.Drivers;

/// <summary>
/// PLC 驱动工厂——根据 PlcType 创建 HSL IReadWriteNet 实例。
/// <para>
/// 超时口径：连接超时与**接收超时**都取 <see cref="DeviceConfig.TimeoutMs"/>。
/// 接收超时必须显式设置——HSL 默认 5000ms，不设的话断线时一次读要等满 5s 才报失败，
/// 断线发现延迟会远超设备配置里的"超时(ms)"（实测掐线后首个失败读数耗时 8.2s）。
/// </para>
/// </summary>
public static class HmiPlcFactory
{
    public static IReadWriteNet Create(DeviceConfig config)
    {
        return config.PlcType switch
        {
            PlcType.ModbusTcp => CreateModbus(config),
            PlcType.Siemens   => CreateSiemens(config),
            PlcType.MelsecFx5u => CreateMelsecFx5u(config),
            PlcType.MelsecFx3u => CreateMelsecFx3u(config),
            PlcType.Panasonic  => CreatePanasonic(config),
            PlcType.Inovance   => CreateInovance(config),
            PlcType.XinJE      => CreateXinJE(config),
            _ => throw new NotSupportedException($"PlcType {config.PlcType} is not supported yet")
        };
    }

    private static IReadWriteNet CreateModbus(DeviceConfig c)
    {
        var net = new ModbusTcpNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateSiemens(DeviceConfig c)
    {
        var series = c.SiemensSeries == "S1500"
            ? HslCommunication.Profinet.Siemens.SiemensPLCS.S1500
            : HslCommunication.Profinet.Siemens.SiemensPLCS.S1200;
        var net = new HslCommunication.Profinet.Siemens.SiemensS7Net(series, c.Host);
        // HSL 的 S7 客户端构造只收 IP（默认端口 102）；配置里显式给了端口就必须覆盖，
        // 否则连到 102 去（现象：连接被拒），非 102 端口的设备/虚拟端点都连不上。
        if (c.Port > 0) net.Port = c.Port;
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateMelsecFx5u(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Melsec.MelsecMcNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateMelsecFx3u(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Melsec.MelsecA1ENet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreatePanasonic(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Panasonic.PanasonicMewtocolOverTcp(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateInovance(DeviceConfig c)
    {
        // 汇川有两套以太网协议，这里严格按显式选择创建：
        //   - InovanceTcpNet（Modbus，默认 502）：只覆盖 X/Y/S/B/M/D/R 标准软元件；
        //   - InovanceEasyNet（Easy 原生，默认 12939）：支持 UB/UW 等 AutoShop 变量地址。
        // 不再按 Series 猜协议、不再替用户改写端口；配置矛盾由 InovanceProtocolResolver 报错。
        var protocol = InovanceProtocolResolver.ResolveProtocol(c);
        var series = InovanceProtocolResolver.ResolveSeries(c, protocol);
        InovanceProtocolResolver.ValidatePort(c, protocol);

        if (protocol == InovanceProtocol.InovanceEasyNet)
        {
            var easy = new HslCommunication.Profinet.Inovance.InovanceEasyNet(c.Host, c.Port);
            easy.ConnectTimeOut = c.TimeoutMs;
            easy.ReceiveTimeOut = c.TimeoutMs;
            return easy;
        }

        var net = new HslCommunication.Profinet.Inovance.InovanceTcpNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;

        // 显式指定 AM/H3U/H5U/Easy 时切换 HSL 的地址映射表；未指定时保持 HSL 默认 AM。
        if (series != null &&
            Enum.TryParse<HslCommunication.Profinet.Inovance.InovanceSeries>(series, true, out var hslSeries))
            net.Series = hslSeries;

        return net;
    }

    private static IReadWriteNet CreateXinJE(DeviceConfig c)
    {    
        var net = new XinJEInternalNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.ReceiveTimeOut = c.TimeoutMs;
        net.Station = (byte)(c.Options.TryGetValue("Station", out var s) && byte.TryParse(s, out var st) ? st : 1);
        return net;
    }
}
