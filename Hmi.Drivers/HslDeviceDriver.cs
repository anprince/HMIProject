using System.Threading;
using Hmi.Core;
using HslCommunication;
using HslCommunication.Core;
using HslCommunication.Core.Device;
using HslCommunication.Core.Net;
using NLog;

namespace Hmi.Drivers;

public sealed class HslDeviceDriver : IDeviceDriver
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly IReadWriteNet _plc;
    private readonly DeviceTcpNet? _netBase;
    private readonly DeviceConfig _config;
    private volatile bool _connected;
    private volatile string? _lastError;
    private int _batchFailureCount;
    private const int MaxBatchFailures = 2;

    public string DriverId => _config.Id;
    public bool IsConnected => _connected;
    public string? LastError => _lastError;
    public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false);

    public HslDeviceDriver(DeviceConfig config)
    {
        _config = config;
        _plc = HmiPlcFactory.Create(config);
        _netBase = _plc as DeviceTcpNet;

        if (_netBase == null)
            Logger.Error("[{DriverId}] PLC type {PlcType} does not inherit NetworkDoubleBase, TCP connection unavailable",
                config.Id, config.PlcType);
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (_netBase == null)
        {
            _connected = false;
            _lastError = $"PLC type {_config.PlcType} does not support TCP connection";
            Logger.Error("[{DriverId}] {Error}", _config.Id, _lastError);
            return;
        }

        try
        {
            var result = await _netBase.ConnectServerAsync();
            _connected = result.IsSuccess;
            if (!result.IsSuccess)
            {
                _lastError = $"Connect failed: {result.Message}";
                Logger.Warn("[{DriverId}] Connect failed: {Message}", _config.Id, result.Message);
            }
            else
            {
                _batchFailureCount = 0;
                _lastError = null;
                Logger.Info("[{DriverId}] Connected to {Host}:{Port}",
                    _config.Id, _config.Host, _config.Port);
            }
        }
        catch (Exception ex)
        {
            _connected = false;
            _lastError = $"Connect exception: {ex.Message}";
            Logger.Error(ex, "[{DriverId}] Connect exception", _config.Id);
        }
    }

    public Task DisconnectAsync()
    {
        _netBase?.ConnectClose();
        _connected = false;
        _lastError = null;
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
    }

    public async Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
    {
        try
        {
            return type switch
            {
                DataType.Bool   => (await _plc.ReadBoolAsync(address)).Content,
                DataType.Byte   => Convert.ToByte((await _plc.ReadInt16Async(address)).Content),
                DataType.Int16  => (await _plc.ReadInt16Async(address)).Content,
                DataType.UInt16 => (await _plc.ReadUInt16Async(address)).Content,
                DataType.Int32  => (await _plc.ReadInt32Async(address)).Content,
                DataType.UInt32 => (await _plc.ReadUInt32Async(address)).Content,
                DataType.Int64  => (await _plc.ReadInt64Async(address)).Content,
                DataType.UInt64 => Convert.ToUInt64((await _plc.ReadInt64Async(address)).Content),
                DataType.Float  => (await _plc.ReadFloatAsync(address)).Content,
                DataType.Double => (await _plc.ReadDoubleAsync(address)).Content,
                DataType.String => (await _plc.ReadStringAsync(address, 128)).Content,
                DataType.Raw    => (await _plc.ReadInt16Async(address)).Content, // 底层原始读取
                _ => null
            };
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[{DriverId}] ReadAsync failed for {Address} ({Type})", _config.Id, address, type);
            return null;
        }
    }

    public async Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
    {
        // 未连接时直接返回 CommError，不浪费网络资源
        if (!_connected)
        {
            var commErrors = new TagValue[refs.Length];
            for (int i = 0; i < refs.Length; i++)
                commErrors[i] = TagValue.CommError(refs[i].TagId);
            return commErrors;
        }

        var results = new TagValue[refs.Length];
        bool anySucceeded = false;
        for (int i = 0; i < refs.Length; i++)
        {
            var r = refs[i];
            try
            {
                results[i] = r.DataType switch
                {
                    DataType.Bool   => FromResult(r, await _plc.ReadBoolAsync(r.Address)),
                    DataType.Int16  => FromResult(r, await _plc.ReadInt16Async(r.Address)),
                    DataType.UInt16 => FromResult(r, await _plc.ReadUInt16Async(r.Address)),
                    DataType.Int32  => FromResult(r, await _plc.ReadInt32Async(r.Address)),
                    DataType.UInt32 => FromResult(r, await _plc.ReadUInt32Async(r.Address)),
                    DataType.Int64  => FromResult(r, await _plc.ReadInt64Async(r.Address)),
                    DataType.UInt64 => UInt64FromInt64(r, await _plc.ReadInt64Async(r.Address)),
                    DataType.Float  => FromResult(r, await _plc.ReadFloatAsync(r.Address)),
                    DataType.Double => FromResult(r, await _plc.ReadDoubleAsync(r.Address)),
                    DataType.Byte   => FromByteResult(r, await _plc.ReadInt16Async(r.Address)),
                    DataType.String => FromStringResult(r, await _plc.ReadStringAsync(r.Address, 32)),
                    DataType.Raw    => FromRawResult(r, await _plc.ReadAsync(r.Address, (ushort)r.Length)),
                    _ => TagValue.Bad(r.TagId)
                };
                anySucceeded = true;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[{DriverId}] ReadBatch item failed: {Address}", _config.Id, r.Address);
                results[i] = TagValue.CommError(r.TagId);
            }
        }

        // 连续整批失败检测：全部失败 → 累加计数器；超过阈值 → 判定断线
        if (!anySucceeded && refs.Length > 0)
        {
            int fc = Interlocked.Increment(ref _batchFailureCount);
            if (fc >= MaxBatchFailures)
            {
                _connected = false;
                _lastError = $"连续 {fc} 次整批读取全部失败，判定连接断开";
                Logger.Warn("[{DriverId}] {LastError}", _config.Id, _lastError);
            }
        }
        else if (anySucceeded)
        {
            Interlocked.Exchange(ref _batchFailureCount, 0);
        }

        return results;
    }

    public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
    {
        try
        {
            var ok = type switch
            {
                DataType.Bool   => _plc.Write(address, Convert.ToBoolean(value)).IsSuccess,
                DataType.Int16  => _plc.Write(address, Convert.ToInt16(value)).IsSuccess,
                DataType.UInt16 => _plc.Write(address, Convert.ToUInt16(value)).IsSuccess,
                DataType.Int32  => _plc.Write(address, Convert.ToInt32(value)).IsSuccess,
                DataType.UInt32 => _plc.Write(address, Convert.ToUInt32(value)).IsSuccess,
                DataType.Int64  => _plc.Write(address, Convert.ToInt64(value)).IsSuccess,
                DataType.Float  => _plc.Write(address, Convert.ToSingle(value)).IsSuccess,
                DataType.Double => _plc.Write(address, Convert.ToDouble(value)).IsSuccess,
                DataType.String => _plc.Write(address, value.ToString() ?? "").IsSuccess,
                _ => _plc.Write(address, Convert.ToInt16(value)).IsSuccess
            };
            return Task.FromResult(ok);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[{DriverId}] WriteAsync failed for {Address} ({Type})", _config.Id, address, type);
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

    private static TagValue FromResult<T>(TagRef r, OperateResult<T> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.Bad(r.TagId);

    private static TagValue FromStringResult(TagRef r, OperateResult<string> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.Bad(r.TagId);

    private static TagValue FromByteResult(TagRef r, OperateResult<short> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, (byte)(op.Content & 0xFF), Quality.Good, DateTime.UtcNow)
            : TagValue.Bad(r.TagId);

    private static TagValue UInt64FromInt64(TagRef r, OperateResult<long> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, (ulong)op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.Bad(r.TagId);

    private static TagValue FromRawResult(TagRef r, OperateResult<byte[]> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.Bad(r.TagId);
}
