using System.Text.Json;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 汇川协议选择契约：显式选择是唯一事实来源，冲突/端口矛盾必须报错。
/// 旧工程写在 <c>options.Series/Protocol</c> 里的历史键**不再被运行时读取**——
/// 迁移职责在 Hmi.ProjectDoctor 的 FixRules（见 ProjectDoctorTests）。
/// </summary>
public class InovanceProtocolSelectionTests
{
    private static DeviceConfig Config(
        int port = 502,
        InovanceProtocol? protocol = null,
        string? series = null,
        string? legacySeries = null,
        string? legacyProtocol = null)
    {
        var config = new DeviceConfig
        {
            Id = "plc-ut",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = port,
            InovanceProtocol = protocol,
            InovanceSeries = series
        };
        if (legacySeries != null) config.Options["Series"] = legacySeries;
        if (legacyProtocol != null) config.Options["Protocol"] = legacyProtocol;
        return config;
    }

    [Fact]
    public void ExplicitEasyProtocol_ResolvesEasyNet()
        => Assert.Equal(InovanceProtocol.InovanceEasyNet,
            InovanceProtocolResolver.ResolveProtocol(Config(protocol: InovanceProtocol.InovanceEasyNet)));

    [Fact]
    public void ExplicitModbusProtocol_ResolvesTcpNet()
        => Assert.Equal(InovanceProtocol.InovanceTcpNet,
            InovanceProtocolResolver.ResolveProtocol(Config(protocol: InovanceProtocol.InovanceTcpNet)));

    [Fact]
    public void NoExplicitProtocol_DefaultsToModbus()
        => Assert.Equal(InovanceProtocol.InovanceTcpNet,
            InovanceProtocolResolver.ResolveProtocol(Config()));

    /// <summary>
    /// 这一条是"运行时不读旧格式"的守门测试：旧键留在 options 里也不影响解析结果。
    /// 若有人再往 ResolveProtocol 里加回退分支，这里会立刻红。
    /// </summary>
    [Fact]
    public void LegacyOptionsKeys_AreIgnoredByRuntime()
    {
        var config = Config(port: 502, legacySeries: "Easy", legacyProtocol: "InovanceEasyNet");

        Assert.Equal(InovanceProtocol.InovanceTcpNet, InovanceProtocolResolver.ResolveProtocol(config));
        Assert.Null(InovanceProtocolResolver.ResolveSeries(config, InovanceProtocol.InovanceTcpNet));
    }

    [Fact]
    public void EasyProtocol_DefaultsSeriesToEasy()
        => Assert.Equal("Easy", InovanceProtocolResolver.ResolveSeries(
            Config(protocol: InovanceProtocol.InovanceEasyNet), InovanceProtocol.InovanceEasyNet));

    [Fact]
    public void EasyProtocol_WithNonEasySeries_Throws()
        => Assert.Throws<InvalidOperationException>(() => InovanceProtocolResolver.ResolveSeries(
            Config(series: "H5U", protocol: InovanceProtocol.InovanceEasyNet),
            InovanceProtocol.InovanceEasyNet));

    [Fact]
    public void ModbusProtocol_WithEasySeries_IsAllowed()
        => Assert.Equal("Easy", InovanceProtocolResolver.ResolveSeries(
            Config(series: "Easy", protocol: InovanceProtocol.InovanceTcpNet),
            InovanceProtocol.InovanceTcpNet));

    [Fact]
    public void UnknownSeries_Throws()
        => Assert.Throws<InvalidOperationException>(() => InovanceProtocolResolver.ResolveSeries(
            Config(series: "XYZ", protocol: InovanceProtocol.InovanceTcpNet),
            InovanceProtocol.InovanceTcpNet));

    [Fact]
    public void EasyProtocol_OnModbusPort_Throws()
        => Assert.Throws<InvalidOperationException>(() => InovanceProtocolResolver.ValidatePort(
            Config(port: 502, protocol: InovanceProtocol.InovanceEasyNet),
            InovanceProtocol.InovanceEasyNet));

    [Fact]
    public void ModbusProtocol_OnEasyPort_Throws()
        => Assert.Throws<InvalidOperationException>(() => InovanceProtocolResolver.ValidatePort(
            Config(port: 12939, protocol: InovanceProtocol.InovanceTcpNet),
            InovanceProtocol.InovanceTcpNet));

    [Fact]
    public void EasyProtocol_OnEasyPort_Passes()
        => InovanceProtocolResolver.ValidatePort(
            Config(port: 12939, protocol: InovanceProtocol.InovanceEasyNet),
            InovanceProtocol.InovanceEasyNet);

    [Fact]
    public void ModbusProtocol_OnModbusPort_Passes()
        => InovanceProtocolResolver.ValidatePort(
            Config(port: 502, protocol: InovanceProtocol.InovanceTcpNet),
            InovanceProtocol.InovanceTcpNet);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(70000)]
    public void InvalidPort_Throws(int port)
        => Assert.Throws<InvalidOperationException>(() => InovanceProtocolResolver.ValidatePort(
            Config(port: port), InovanceProtocol.InovanceTcpNet));

    [Fact]
    public void ForDevice_EasyProtocol_UsesLittleEndianWordOrder()
    {
        var caps = PlcProtocolLimits.ForDevice(
            Config(port: 12939, protocol: InovanceProtocol.InovanceEasyNet));

        Assert.Equal(WordOrder.DCBA, caps.WordOrder);
        Assert.Equal(120, caps.EffectiveMaxBlockWords);
    }

    [Fact]
    public void ForDevice_ModbusProtocol_UsesCdabWordOrder()
    {
        var caps = PlcProtocolLimits.ForDevice(
            Config(port: 502, protocol: InovanceProtocol.InovanceTcpNet));

        Assert.Equal(WordOrder.CDAB, caps.WordOrder);
        Assert.Equal(120, caps.EffectiveMaxBlockWords);
    }

    [Fact]
    public void DeviceConfig_ProtocolRoundTripsThroughJson()
    {
        var config = Config(
            port: 12939,
            protocol: InovanceProtocol.InovanceEasyNet,
            series: "Easy");

        var json = JsonSerializer.Serialize(config);
        var copy = JsonSerializer.Deserialize<DeviceConfig>(json);

        Assert.NotNull(copy);
        Assert.Equal(InovanceProtocol.InovanceEasyNet, copy.InovanceProtocol);
        Assert.Equal("Easy", copy.InovanceSeries);
    }
}
