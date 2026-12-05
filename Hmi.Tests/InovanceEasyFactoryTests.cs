using Hmi.Core;
using Hmi.Drivers;
using HslCommunication.Profinet.Inovance;

namespace Hmi.Tests;

public class InovanceEasyFactoryTests
{
    private static DeviceConfig EasyConfig(int port = 12939) => new()
    {
        Id = "plc-easy",
        PlcType = PlcType.Inovance,
        Host = "192.168.1.88",
        Port = port,
        InovanceProtocol = InovanceProtocol.InovanceEasyNet,
        InovanceSeries = "Easy"
    };

    [Fact]
    public void Create_ExplicitEasyProtocol_UsesEasyNetAndKeepsPort()
    {
        var easy = Assert.IsType<InovanceEasyNet>(HmiPlcFactory.Create(EasyConfig()));

        Assert.Equal(12939, easy.Port);
    }

    [Fact]
    public void Create_EasyProtocolOnModbusPort_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => HmiPlcFactory.Create(EasyConfig(502)));

        Assert.Contains("502", ex.Message);
    }

    [Fact]
    public void Create_ExplicitModbusProtocol_WithEasySeries_StaysTcpNet()
    {
        var config = new DeviceConfig
        {
            Id = "plc-easy-modbus",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 502,
            InovanceProtocol = InovanceProtocol.InovanceTcpNet,
            InovanceSeries = "Easy"
        };

        var net = Assert.IsType<InovanceTcpNet>(HmiPlcFactory.Create(config));

        Assert.Equal(InovanceSeries.Easy, net.Series);
        Assert.Equal(502, net.Port);
    }

    [Fact]
    public void Create_UnknownProtocolOption_IsIgnored()
    {
        // 旧键不再参与解析：运行时只认强类型字段（迁移由 Hmi.ProjectDoctor 负责）
        var config = new DeviceConfig
        {
            Id = "plc-bad",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 502
        };
        config.Options["Protocol"] = "ModbusRtu";

        Assert.IsType<InovanceTcpNet>(HmiPlcFactory.Create(config));
    }

    [Fact]
    public void Create_LegacyEasySeries_IsNoLongerInferred()
    {
        // 只有 options.Series=Easy、没有强类型字段 → 按默认 Modbus 解析；
        // 端口 12939 与 Modbus 冲突 → 直接报错（而不是猜成 Easy 原生协议）。
        var config = new DeviceConfig
        {
            Id = "plc-legacy",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 12939
        };
        config.Options["Series"] = "Easy";

        Assert.Throws<InvalidOperationException>(() => HmiPlcFactory.Create(config));
    }

    [Fact]
    public void Create_DefaultInovance_StaysAmModbus()
    {
        var config = new DeviceConfig
        {
            Id = "plc-am",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 502
        };

        var net = Assert.IsType<InovanceTcpNet>(HmiPlcFactory.Create(config));

        Assert.Equal(InovanceSeries.AM, net.Series);
        Assert.Equal(502, net.Port);
    }

    [Fact]
    public void Create_ExplicitH5U_KeepsModbusAndSwitchesSeries()
    {
        // 系列只认强类型字段；Options["Series"] 已不再被运行时读取
        var config = new DeviceConfig
        {
            Id = "plc-h5u",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 502,
            InovanceSeries = "H5U"
        };

        var net = Assert.IsType<InovanceTcpNet>(HmiPlcFactory.Create(config));

        Assert.Equal(InovanceSeries.H5U, net.Series);
    }

    [Theory]
    [InlineData("UB2100006")]
    [InlineData("UB0101770")]
    [InlineData("UW2101020")]
    [InlineData("UW0400DC0")]
    public void EasyProtocol_AcceptsAutoShopUbUwAddresses(string address)
    {
        var result = InovanceEasyNet.AnalysisAddressBytes(address);

        Assert.True(result.IsSuccess, result.Message);
        Assert.NotNull(result.Content);
    }
}
