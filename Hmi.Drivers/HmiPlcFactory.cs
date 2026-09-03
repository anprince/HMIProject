using HslCommunication;
using HslCommunication.Core;
using HslCommunication.ModBus;
using Hmi.Core;
using HslCommunication.Profinet.XINJE;

namespace Hmi.Drivers;

/// <summary>PLC 驱动工厂——根据 PlcType 创建 HSL IReadWriteNet 实例</summary>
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
        return net;
    }

    private static IReadWriteNet CreateSiemens(DeviceConfig c)
    {
        var series = c.SiemensSeries == "S1500"
            ? HslCommunication.Profinet.Siemens.SiemensPLCS.S1500
            : HslCommunication.Profinet.Siemens.SiemensPLCS.S1200;
        var net = new HslCommunication.Profinet.Siemens.SiemensS7Net(series, c.Host);
        net.ConnectTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateMelsecFx5u(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Melsec.MelsecMcNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateMelsecFx3u(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Melsec.MelsecA1ENet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreatePanasonic(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Panasonic.PanasonicMewtocolOverTcp(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateInovance(DeviceConfig c)
    {
        var net = new HslCommunication.Profinet.Inovance.InovanceTcpNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        return net;
    }

    private static IReadWriteNet CreateXinJE(DeviceConfig c)
    {    
        var net = new XinJEInternalNet(c.Host, c.Port);
        net.ConnectTimeOut = c.TimeoutMs;
        net.Station = (byte)(c.Options.TryGetValue("Station", out var s) && byte.TryParse(s, out var st) ? st : 1);
        return net;
    }
}
