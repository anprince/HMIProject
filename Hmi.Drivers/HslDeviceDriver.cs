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
    private readonly DriverCapabilities _capabilities;
    private volatile bool _connected;
    private volatile string? _lastError;
    private int _batchFailureCount;

    /// <summary>
    /// 连续整批（全部点位）读取失败多少次判定连接断开。
    /// 取 1：断线时首帧就会失败，再等第二整批只会白拖一个批次的时间（每帧要等 HSL 的重连尝试）。
    /// 判定断开后后续读走"未连接"快速路径立即返回 CommError，连接恢复由 DeviceManager 的后台重连负责。
    /// </summary>
    private const int MaxBatchFailures = 1;

    /// <summary>
    /// 单帧耗时超过该值且读取失败 → 判定链路异常（正常单帧 &lt;3ms，链路故障时会走 HSL 重连尝试的 1~2s）。
    /// 用于批内快速中止：否则断线时每一帧都要等一次重连，整批能把断线发现延迟拖到 10 秒级。
    /// 健康链路下的坏地址仍是"快速失败"（PLC 会回错误响应，耗时正常），不会触发中止。
    /// </summary>
    private const int LinkSuspectFrameMs = 500;

    /// <summary>批内快速中止次数（诊断用：断线时应 ≥1，健康运行时恒为 0）</summary>
    private long _failFastAborts;

    /// <summary>批内快速中止累计次数——断线时每批最多一次；长期为 0 说明没有发生链路级失败</summary>
    public long FailFastAborts => Interlocked.Read(ref _failFastAborts);

    public string DriverId => _config.Id;
    public bool IsConnected => _connected;
    public string? LastError => _lastError;
    public DriverCapabilities Capabilities => _capabilities;

    public HslDeviceDriver(DeviceConfig config)
    {
        _config = config;
        // 协议上限来自 Hmi.Core 的唯一事实来源（估算器与 Studio 提示共用同一份数字）；
        // 汇川按显式协议区分字序，故走 ForDevice 而不是只看 PlcType。
        _capabilities = PlcProtocolLimits.ForDevice(config);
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
            var frameSw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                results[i] = r.DataType switch
                {
                    // 位区块（Length>1）必须走位读：信捷/三菱等位区不支持用字读读取
                    DataType.Bool   => r.Length > 1
                        ? FromBoolArrayResult(r, await _plc.ReadBoolAsync(r.Address, (ushort)r.Length))
                        : FromResult(r, await _plc.ReadBoolAsync(r.Address)),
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
                    DataType.Raw    => FromRawResult(r, await _plc.ReadAsync(r.Address, RawReadLength(r))),
                    // 数据类型不支持：请求根本没发出去，属定义问题 → Bad（与"通信取不到值"的 CommError 区分开）
                    _ => TagValue.Bad(r.TagId)
                };

                // 只有真正读到 Good 才算成功：HSL 在协议层失败时返回 IsSuccess=false 而非抛异常，
                // 若这里无条件置 true，下面"连续整批失败 → 判定断线"的检测永远不会触发（断线后
                // IsConnected 一直为 true，重连逻辑也就不会被唤醒）。
                if (results[i].Quality == Quality.Good)
                    anySucceeded = true;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[{DriverId}] ReadBatch item failed: {Address}", _config.Id, r.Address);
                results[i] = TagValue.CommError(r.TagId);
            }
            frameSw.Stop();

            // 批内快速中止：该帧失败且耗时异常长（走了一次 HSL 重连尝试）→ 判定链路异常，
            // 剩余点直接标 CommError，不再逐帧等待重连尝试。断线发现延迟由此从"整批 × 每帧 1~2s"
            // 降到"一两帧"。健康链路上的坏地址不会触发（耗时为正常的毫秒级）。
            if (results[i].Quality != Quality.Good && frameSw.ElapsedMilliseconds >= LinkSuspectFrameMs)
            {
                if (i + 1 < refs.Length)
                {
                    for (int j = i + 1; j < refs.Length; j++)
                        results[j] = TagValue.CommError(refs[j].TagId);

                    Interlocked.Increment(ref _failFastAborts);
                    Logger.Warn("[{DriverId}] 单帧耗时 {Ms}ms 且失败（{Address}），判定链路异常：本批剩余 {Rest} 点直接标 CommError",
                        _config.Id, frameSw.ElapsedMilliseconds, r.Address, refs.Length - i - 1);
                }
                break;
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

    /// <summary>
    /// 异步写入 PLC（真异步：await 期间不阻塞调用线程）。失败返回 false（不抛异常，保持"失败隔离"契约）；
    /// ct 取消同样返回 false。
    /// </summary>
    public async Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return false;
        try
        {
            OperateResult op = type switch
            {
                DataType.Bool   => await _plc.WriteAsync(address, Convert.ToBoolean(value)).ConfigureAwait(false),
                DataType.Int16  => await _plc.WriteAsync(address, Convert.ToInt16(value)).ConfigureAwait(false),
                DataType.UInt16 => await _plc.WriteAsync(address, Convert.ToUInt16(value)).ConfigureAwait(false),
                DataType.Int32  => await _plc.WriteAsync(address, Convert.ToInt32(value)).ConfigureAwait(false),
                DataType.UInt32 => await _plc.WriteAsync(address, Convert.ToUInt32(value)).ConfigureAwait(false),
                DataType.Int64  => await _plc.WriteAsync(address, Convert.ToInt64(value)).ConfigureAwait(false),
                DataType.Float  => await _plc.WriteAsync(address, Convert.ToSingle(value)).ConfigureAwait(false),
                DataType.Double => await _plc.WriteAsync(address, Convert.ToDouble(value)).ConfigureAwait(false),
                DataType.String => await _plc.WriteAsync(address, value.ToString() ?? "").ConfigureAwait(false),
                _ => await _plc.WriteAsync(address, Convert.ToInt16(value)).ConfigureAwait(false)
            };
            return op.IsSuccess;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[{DriverId}] WriteAsync failed for {Address} ({Type})", _config.Id, address, type);
            return false;
        }
    }

    public async Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
    {
        int count = 0;
        for (int i = 0; i < refs.Length; i++)
        {
            if (ct.IsCancellationRequested) break; // 取消时立即停止剩余写入
            if (await WriteAsync(refs[i].Address, values[i], refs[i].DataType, ct).ConfigureAwait(false))
                count++;
        }
        return count;
    }

    // ─── 读数 → TagValue 映射 ───
    // 质量位语义（统一口径）：
    //   · 请求已下发但没拿到可用数据（断线 / 超时 / 无响应 / 响应非法）→ CommError：「通信取不到值」；
    //   · 请求根本没发出（数据类型不支持等定义问题，见 ReadBatchAsync 的默认分支）→ Bad：「定义本身不可用」。
    // 曾经的写法是：协议失败分支给 Bad、未连接/异常分支给 CommError，
    // 于是同一次断线会先出现 Bad，等连续整批失败把 _connected 置 false 之后才变 CommError ——
    // 语义随断线进程漂移（现场表现为"先显示坏值，数秒后才报通信错误"）。
    private static TagValue FromResult<T>(TagRef r, OperateResult<T> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);

    private static TagValue FromStringResult(TagRef r, OperateResult<string> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);

    /// <summary>位区块读结果：Raw 放 bool[]，由引擎按块内偏移逐位展开</summary>
    private static TagValue FromBoolArrayResult(TagRef r, OperateResult<bool[]> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);

    private static TagValue FromByteResult(TagRef r, OperateResult<short> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, (byte)(op.Content & 0xFF), Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);

    private static TagValue UInt64FromInt64(TagRef r, OperateResult<long> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, (ulong)op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);

    /// <summary>
    /// Raw 块读的长度单位换算：引擎按「字」传 <see cref="TagRef.Length"/>。
    /// 信捷/三菱等字寻址协议的字读长度就是字数；西门子 S7 的 <c>ReadAsync</c> 按**字节**计数，需 ×2——
    /// 不换算就只读到一半字节，块内后段变量全被解成 0（探针的块长断言会当场暴露）。
    /// </summary>
    private ushort RawReadLength(TagRef r)
        => _config.PlcType == PlcType.Siemens
            ? (ushort)(r.Length * 2)
            : (ushort)r.Length;

    private static TagValue FromRawResult(TagRef r, OperateResult<byte[]> op)
        => op.IsSuccess
            ? new TagValue(r.TagId, r.DataType, op.Content, Quality.Good, DateTime.UtcNow)
            : TagValue.CommError(r.TagId);
}
