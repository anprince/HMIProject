using System;
using System.Threading;
using System.Threading.Tasks;
using Hmi.Core;
using HslCommunication;
using HslCommunication.Core;
using HslCommunication.ShModbusPro;
using NLog;

namespace Hmi.Drivers;

/// <summary>
/// SHModbusPro 本地驱动：包装共享 <see cref="ShModbusProDataPool"/>，把 Tag 的 X/Y/M/D 地址映射到内存池读写。
/// 这样 HMI 工程变量与外部主站读写的是同一块内存，实现双向互通。
/// 本地内存驱动，连接恒为可用（ConnectAsync 仅置位标志）。
/// </summary>
public sealed class ModbusProDriver : IDeviceDriver
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly ShModbusProDataPool _pool;
    private readonly IByteTransform _byteTransform;
    private volatile bool _connected;

    /// <summary>驱动唯一标识（用于 DeviceManager 注册）</summary>
    public string DriverId { get; }

    public bool IsConnected => _connected;
    public string? LastError { get; private set; }

    public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: false, SupportsSubscription: false);

    /// <summary>实例化本地驱动。</summary>
    /// <param name="pool">共享数据池（与 SHModbusPro Server 共用）</param>
    /// <param name="driverId">驱动 ID，默认 "ModbusPro"</param>
    public ModbusProDriver(ShModbusProDataPool pool, string driverId = "ModbusPro")
    {
        _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        DriverId = driverId;
        // 与 server 保持一致的字节序（CDAB），保证字数据读写一致
        _byteTransform = new RegularByteTransform(DataFormat.CDAB);
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        _connected = true;
        LastError = null;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync()
    {
        _connected = false;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        // 数据池生命周期由调用方（Runtime）管理，此处不释放
        return ValueTask.CompletedTask;
    }

    public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
    {
        try
        {
            return Task.FromResult(ReadValueByType(address, type));
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[{DriverId}] ReadAsync failed for {Address} ({Type})", DriverId, address, type);
            return Task.FromResult<object?>(null);
        }
    }

    public Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
    {
        var results = new TagValue[refs.Length];
        for (int i = 0; i < refs.Length; i++)
        {
            var r = refs[i];
            try
            {
                object? value = ReadValueByType(r.Address, r.DataType);
                results[i] = value != null
                    ? new TagValue(r.TagId, r.DataType, value, Quality.Good, DateTime.UtcNow)
                    : TagValue.Bad(r.TagId);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[{DriverId}] ReadBatch item failed: {Address}", DriverId, r.Address);
                results[i] = TagValue.CommError(r.TagId);
            }
        }
        return Task.FromResult(results);
    }

    public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
    {
        try
        {
            bool ok = type switch
            {
                DataType.Bool => _pool.TryWriteBool(address, new[] { Convert.ToBoolean(value) }),
                DataType.Byte => WriteWordValue(address, new byte[] { Convert.ToByte(value) }),
                DataType.Int16 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToInt16(value))),
                DataType.UInt16 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToUInt16(value))),
                DataType.Int32 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToInt32(value))),
                DataType.UInt32 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToUInt32(value))),
                DataType.Int64 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToInt64(value))),
                DataType.UInt64 => WriteWordValue(address, _byteTransform.TransByte(Convert.ToUInt64(value))),
                DataType.Float => WriteWordValue(address, _byteTransform.TransByte(Convert.ToSingle(value))),
                DataType.Double => WriteWordValue(address, _byteTransform.TransByte(Convert.ToDouble(value))),
                DataType.Raw when value is byte[] raw => _pool.TryWriteBytes(address, raw),
                _ => false,
            };
            return Task.FromResult(ok);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[{DriverId}] WriteAsync failed for {Address} ({Type})", DriverId, address, type);
            return Task.FromResult(false);
        }
    }

    public async Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
    {
        int count = 0;
        for (int i = 0; i < refs.Length; i++)
        {
            if (await WriteAsync(refs[i].Address, values[i], refs[i].DataType, ct))
                count++;
        }
        return count;
    }

    // ───────────── 读取实现 ─────────────

    /// <summary>按 DataType 分派读取单个地址的值（ReadAsync / ReadBatchAsync 共用）。</summary>
    private object? ReadValueByType(string address, DataType type) => type switch
    {
        DataType.Bool => ReadBoolValue(address),
        DataType.Byte => ReadDValue(address, DataType.Byte),
        DataType.Int16 => ReadDValue(address, DataType.Int16),
        DataType.UInt16 => ReadDValue(address, DataType.UInt16),
        DataType.Int32 => ReadDValue(address, DataType.Int32),
        DataType.UInt32 => ReadDValue(address, DataType.UInt32),
        DataType.Int64 => ReadDValue(address, DataType.Int64),
        DataType.UInt64 => ReadDValue(address, DataType.UInt64),
        DataType.Float => ReadDValue(address, DataType.Float),
        DataType.Double => ReadDValue(address, DataType.Double),
        DataType.Raw => ReadRawValue(address),
        _ => null,
    };

    private object? ReadBoolValue(string address)
    {
        // X/Y/M 位区：按位读取；D 区按字读取后取最高位（与信捷 word 位访问一致）
        if (ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
        {
            if (area == ShModbusProArea.D)
            {
                var data = _pool.D.GetBytes(offset * 2, 2);
                return (data[0] & 0x80) != 0; // 字最高位
            }
            return ReadBoolFromBuffer(area, offset);
        }
        return null;
    }

    private bool ReadBoolFromBuffer(ShModbusProArea area, int offset)
    {
        return area switch
        {
            ShModbusProArea.X => _pool.X.GetBool(offset),
            ShModbusProArea.Y => _pool.Y.GetBool(offset),
            ShModbusProArea.M => _pool.M.GetBool(offset),
            _ => false,
        };
    }

    private object? ReadDValue(string address, DataType type)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return null;
        if (area != ShModbusProArea.D)
            return null;

        return type switch
        {
            DataType.Byte => _pool.D.GetByte(offset * 2),
            DataType.Int16 => _byteTransform.TransInt16(_pool.D.GetBytes(offset * 2, 2), 0),
            DataType.UInt16 => _byteTransform.TransUInt16(_pool.D.GetBytes(offset * 2, 2), 0),
            DataType.Int32 => _byteTransform.TransInt32(_pool.D.GetBytes(offset * 2, 4), 0),
            DataType.UInt32 => _byteTransform.TransUInt32(_pool.D.GetBytes(offset * 2, 4), 0),
            DataType.Int64 => _byteTransform.TransInt64(_pool.D.GetBytes(offset * 2, 8), 0),
            DataType.UInt64 => _byteTransform.TransUInt64(_pool.D.GetBytes(offset * 2, 8), 0),
            DataType.Float => _byteTransform.TransSingle(_pool.D.GetBytes(offset * 2, 4), 0),
            DataType.Double => _byteTransform.TransDouble(_pool.D.GetBytes(offset * 2, 8), 0),
            _ => null,
        };
    }

    private object? ReadRawValue(string address)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return null;
        if (area != ShModbusProArea.D)
            return null;
        return _pool.D.GetBytes(offset * 2, 256); // 原始字节
    }

    private bool WriteWordValue(string address, byte[] data)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return false;
        if (area != ShModbusProArea.D || data == null)
            return false;
        if (offset * 2 + data.Length > _pool.D.Capacity)
            return false;
        _pool.D.SetBytes(data, offset * 2);
        return true;
    }
}
