namespace Hmi.Core;

/// <summary>
/// SHModbusPro 生命周期服务：内存数据池 + 本地驱动（恒注册）+ 外部 ModbusTCP Server（可选）。
/// 本地驱动与外部主站共享同一数据池，Tag 地址（X/Y/M/D）即内存区间地址。
/// 接口放 Core（ModbusProSettings 下沉先例），实现由 Hmi.Drivers 提供，宿主只依赖本接口。
/// </summary>
public interface IShModbusProService
{
    /// <summary>降级提示（如外部端口被占用），由宿主决定如何呈现给用户（弹窗/日志）。</summary>
    event Action<string>? Degraded;

    /// <summary>
    /// 建 pool → 从 dataDir 恢复持久化 → registerDriver 注册本地驱动（恒启用）→
    /// settings.Enabled=true 时启动外部 Server（失败只降级为仅本地内存，绝不释放 pool）。
    /// dataDir 为 null 时不读写持久化文件（Demo 模式）。
    /// </summary>
    void Start(ModbusProSettings settings, string? dataDir, Action<IDeviceDriver> registerDriver);

    /// <summary>幂等：停 Server → 全量落盘（写基线+清空 delta）→ 释放 pool。</summary>
    void Stop();
}
