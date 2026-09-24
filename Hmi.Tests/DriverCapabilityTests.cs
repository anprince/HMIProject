using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Tests;

/// <summary>
/// 驱动能力声明测试：块读批上限必须按协议给出（信捷内部协议字读 120 / 位读 1920、D 区 10000 分段；
/// Modbus 规约 125 取 120 留余量），否则合并出的块会被协议层二次拆分，收益被吃掉。
/// 未做协议实测的品牌保持默认上限，不臆造数字。
/// </summary>
public class DriverCapabilityTests
{
    private static DeviceConfig Config(PlcType type) => new()
    {
        Id = "D1",
        PlcType = type,
        Host = "127.0.0.1",
        Port = 502
    };

    [Fact]
    public async Task XinJe_DeclaresProtocolBlockLimits()
    {
        await using var driver = new HslDeviceDriver(Config(PlcType.XinJE));
        var caps = driver.Capabilities;

        Assert.True(caps.SupportsBlockRead);
        Assert.Equal(120, caps.EffectiveMaxBlockWords);
        Assert.Equal(1920, caps.EffectiveMaxBlockBits);
        Assert.Equal(10000, caps.AddressBlockBoundary);
    }

    [Fact]
    public async Task ModbusAndInovance_DeclareRegisterLimit()
    {
        await using var modbus = new HslDeviceDriver(Config(PlcType.ModbusTcp));
        await using var inovance = new HslDeviceDriver(Config(PlcType.Inovance));

        Assert.Equal(120, modbus.Capabilities.EffectiveMaxBlockWords);
        Assert.Equal(120, inovance.Capabilities.EffectiveMaxBlockWords);
    }

    [Fact]
    public async Task UnverifiedPlcType_FallsBackToMaxBatchSize()
    {
        await using var driver = new HslDeviceDriver(Config(PlcType.Siemens));
        var caps = driver.Capabilities;

        Assert.Equal(caps.MaxBatchSize, caps.EffectiveMaxBlockWords);
        Assert.Equal(caps.MaxBatchSize, caps.EffectiveMaxBlockBits);
        Assert.Equal(0, caps.AddressBlockBoundary);
    }

    [Fact]
    public void SimDriver_HasNoBlockRead_AndFallsBackToMaxBatchSize()
    {
        var sim = new SimDriver("Sim1");
        var caps = sim.Capabilities;

        Assert.False(caps.SupportsBlockRead);
        Assert.Equal(caps.MaxBatchSize, caps.EffectiveMaxBlockWords);
        Assert.Equal(caps.MaxBatchSize, caps.EffectiveMaxBlockBits);
    }
}
