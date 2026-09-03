namespace Hmi.Core;

/// <summary>统一驱动接口——所有 PLC/模拟驱动必须实现（与技术方案 §4.1 对齐）</summary>
public interface IDeviceDriver : IAsyncDisposable
{
    /// <summary>驱动唯一标识</summary>
    string DriverId { get; }

    /// <summary>连接 PLC/设备</summary>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>断开连接</summary>
    Task DisconnectAsync();

    /// <summary>当前连接状态</summary>
    bool IsConnected { get; }

    /// <summary>最后一次连接错误信息（null = 无错误）</summary>
    string? LastError { get; }

    /// <summary>驱动能力声明</summary>
    DriverCapabilities Capabilities { get; }

    /// <summary>单点读取变量</summary>
    Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default);

    /// <summary>批量读取变量（并发最优实现）</summary>
    Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default);

    /// <summary>单点写入</summary>
    Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default);

    /// <summary>批量写入</summary>
    Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default);
}
