namespace Hmi.Core;

/// <summary>驱动工厂——宿主只依赖本接口，具体驱动类型由 Hmi.Drivers 实现并提供。</summary>
public interface IDeviceDriverFactory
{
    /// <summary>按设备配置创建外部 PLC 驱动（ModbusTcp/Siemens/三菱/信捷/汇川/松下）。</summary>
    IDeviceDriver Create(DeviceConfig config);

    /// <summary>创建离线模拟驱动（Demo/开发模式）。</summary>
    IDeviceDriver CreateSimulator(string driverId);
}
