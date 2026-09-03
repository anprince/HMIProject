using Hmi.Core;

namespace Hmi.Drivers;

/// <summary>默认驱动工厂：外部设备走 HslDeviceDriver（内部 HmiPlcFactory 按 PlcType 分派），模拟走 SimDriver。</summary>
public sealed class DefaultDriverFactory : IDeviceDriverFactory
{
    public IDeviceDriver Create(DeviceConfig config) => new HslDeviceDriver(config);

    public IDeviceDriver CreateSimulator(string driverId) => new SimDriver(driverId);
}
