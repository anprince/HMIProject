using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Tests;

public class DriverFactoryTests
{
    [Fact]
    public void Create_ModbusTcp_ReturnsHslDriver()
    {
        var f = new DefaultDriverFactory();
        var d = f.Create(new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp });
        Assert.Equal("PLC1", d.DriverId);
        Assert.IsType<HslDeviceDriver>(d);
    }

    [Theory]
    [InlineData(PlcType.Siemens)]
    [InlineData(PlcType.MelsecFx5u)]
    [InlineData(PlcType.Inovance)]
    public void Create_EachPlcType_ReturnsConnectedCapableDriver(PlcType plcType)
    {
        var f = new DefaultDriverFactory();
        var d = f.Create(new DeviceConfig { Id = "UT", PlcType = plcType, Host = "127.0.0.1" });
        Assert.Equal("UT", d.DriverId);
        Assert.True(d.Capabilities.SupportsBatchRead);
    }

    [Fact]
    public void CreateSimulator_ReturnsSimDriver()
    {
        var f = new DefaultDriverFactory();
        var d = f.CreateSimulator("Sim1");
        Assert.IsType<SimDriver>(d);
        Assert.Equal("Sim1", d.DriverId);
    }
}
