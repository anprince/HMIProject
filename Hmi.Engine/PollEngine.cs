using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>轮询引擎——按扫描类分组定时采集，结果经 Channel 管道分发给报警/趋势等下游</summary>
public sealed class PollEngine
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly DeviceManager _deviceManager;
    private readonly TagCache _tagCache;
    private readonly List<ScanGroup> _scanGroups = new();
    private readonly ConcurrentDictionary<string, (PeriodicTimer Timer, CancellationTokenSource Cts)> _timers = new();
    private volatile bool _running;

    /// <summary>BatchUpdate 主管道 —— 轮询结果发布到此 Channel</summary>
    private readonly Channel<BatchUpdate> _channel = Channel.CreateUnbounded<BatchUpdate>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    /// <summary>额外的消费者列表 —— 每个消费者获得独立拷贝</summary>
    private readonly List<Channel<BatchUpdate>> _consumerChannels = new();

    /// <summary>获取主 Channel Reader（供单一下游消费者使用）</summary>
    public ChannelReader<BatchUpdate> Reader => _channel.Reader;

    /// <summary>注册一个新的消费者 Channel，轮询结果将同时发布到此 Channel</summary>
    public ChannelReader<BatchUpdate> Subscribe()
    {
        var ch = Channel.CreateUnbounded<BatchUpdate>();
        _consumerChannels.Add(ch);
        return ch.Reader;
    }

    public PollEngine(DeviceManager deviceManager, TagCache tagCache)
    {
        _deviceManager = deviceManager;
        _tagCache = tagCache;
    }

    /// <summary>已配置的扫描组总数</summary>
    public int TagCount => _scanGroups.Sum(g => g.RefList.Count);

    /// <summary>PLC地址整段间隔（words），0=禁用合并。默认5。</summary>
    public int MergeGap { get; set; } = 5;

    /// <summary>配置扫描组（通常从 Project.Tags 通过 BuildScanGroups 生成）</summary>
    public void Configure(IReadOnlyList<ScanGroup> groups)
    {
        _scanGroups.Clear();
        _scanGroups.AddRange(groups);
    }

    /// <summary>
    /// 热切换扫描组（画面导航时调用）：取消旧定时器 → 重建 → 启动新定时器。
    /// 不操作 Channel，下游报警/趋势服务无感知继续工作。
    /// 若引擎未启动（_running=false），仅更新配置不启动定时器。
    /// </summary>
    public void RebuildScanGroups(IReadOnlyList<Tag> filteredTags)
    {
        // 1. 取消所有旧定时器并 Dispose
        foreach (var (groupId, (timer, cts)) in _timers)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { /* 已被取消，忽略 */ }
            timer.Dispose();
            cts.Dispose();
        }
        _timers.Clear();

        // 2. 重建 ScanGroup 列表
        var newGroups = BuildScanGroups(filteredTags);
        _scanGroups.Clear();
        _scanGroups.AddRange(newGroups);

        // 3. 如果引擎正在运行，启动新定时器
        if (_running)
        {
            foreach (var group in _scanGroups)
            {
                if (group.PeriodMs <= 0) continue;
                var cts = new CancellationTokenSource();
                var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(group.PeriodMs));
                _timers[group.Id] = (timer, cts);
                _ = PollLoopAsync(group, timer, cts.Token);
            }
        }

        Logger.Info("PollEngine rebuilt with {TagCount} tags in {GroupCount} groups",
            _scanGroups.Sum(g => g.RefList.Count), _timers.Count);
    }

    /// <summary>从变量定义列表按 DeviceId + ScanClass 分组生成 ScanGroup</summary>
    public static List<ScanGroup> BuildScanGroups(IReadOnlyList<Tag> tags)
    {
        var groups = new Dictionary<(string DeviceId, ScanClass Scan), List<TagRef>>();

        foreach (var tag in tags)
        {
            var key = (tag.DeviceId, tag.Scan);
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<TagRef>();
            list.Add(new TagRef(tag.FullName, tag.Address, tag.DataType));
        }

        var result = new List<ScanGroup>();
        foreach (var ((deviceId, scan), refs) in groups)
        {
            result.Add(new ScanGroup
            {
                DeviceId = deviceId,
                PeriodMs = ScanClassToMs(scan),
                RefList = refs
            });
        }

        return result;
    }

    // ─── 地址合并（对齐威纶通"PLC地址整段间隔"机制） ───

    /// <summary>
    /// 将原始 TagRef 列表按地址相邻度合并为块读取 TagRef。
    /// 同寄存器类型、地址间隔 ≤ gapThreshold 的连续地址合并为一个带 Length 的 TagRef。
    /// </summary>
    /// <param name="refs">原始 TagRef 列表</param>
    /// <param name="gapThreshold">地址整段间隔（words），0=禁用合并</param>
    /// <param name="maxBatchSize">单次合并最大长度（协议上限）</param>
    /// <returns>
    /// merged: 合并后的 TagRef 列表；
    /// origToMerged: origToMerged[i] = 合并后列表中的索引；
    /// origOffset: origOffset[i] = 在合并块内的偏移（Length=1 的项偏移为 0）
    /// </returns>
    public static (List<TagRef> Merged, int[] OrigToMerged, int[] OrigOffset)
        MergeTagRefs(IReadOnlyList<TagRef> refs, int gapThreshold, int maxBatchSize = 256)
    {
        int n = refs.Count;
        var merged = new List<TagRef>();
        var origToMerged = new int[n];
        var origOffset = new int[n];

        // 未启用合并或单条数据：全部透传
        if (gapThreshold <= 0 || n <= 1)
        {
            for (int i = 0; i < n; i++)
            {
                merged.Add(refs[i] with { Length = 1 });
                origToMerged[i] = i;
                origOffset[i] = 0;
            }
            return (merged, origToMerged, origOffset);
        }

        // 按寄存器类型分组（同设备已经在 ScanGroup 层级保证）
        var parsed = new List<(int OrigIdx, string RegType, int Offset, TagRef Ref)>();
        var unparsed = new List<(int OrigIdx, TagRef Ref)>();

        for (int i = 0; i < n; i++)
        {
            if (AddressParser.TryParse(refs[i].Address, out var rt, out var off))
                parsed.Add((i, rt, off, refs[i]));
            else
                unparsed.Add((i, refs[i]));
        }

        // 解析失败的 TagRef 作为孤立点直接追加
        int mergedIndex = 0;
        foreach (var (origIdx, rf) in unparsed)
        {
            merged.Add(rf with { Length = 1 });
            origToMerged[origIdx] = mergedIndex;
            origOffset[origIdx] = 0;
            mergedIndex++;
        }

        if (parsed.Count == 0)
            return (merged, origToMerged, origOffset);

        // 按寄存器类型分组，每组内按 offset 排序
        var groups = parsed.GroupBy(p => p.RegType, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var sorted = group.OrderBy(p => p.Offset).ToList();

            int windowStart = 0;
            while (windowStart < sorted.Count)
            {
                int windowEnd = windowStart;

                // 扩展合并窗口：相邻地址间隔 ≤ gapThreshold 且总长 ≤ maxBatchSize
                while (windowEnd + 1 < sorted.Count)
                {
                    int gap = sorted[windowEnd + 1].Offset - sorted[windowEnd].Offset;
                    int currentLen = sorted[windowEnd].Offset - sorted[windowStart].Offset + 1;
                    int nextLen = sorted[windowEnd + 1].Offset - sorted[windowStart].Offset + 1;

                    if (gap > gapThreshold + 1 || nextLen > maxBatchSize)
                        break;

                    windowEnd++;
                }

                // 创建合并后的 TagRef：DataType=Raw 让驱动进入块读分支
                int blockStart = sorted[windowStart].Offset;
                int blockLen = sorted[windowEnd].Offset - blockStart + 1;
                var anchor = sorted[windowStart].Ref;
                var mergedRef = new TagRef(
                    anchor.TagId,
                    anchor.Address,
                    DataType.Raw,
                    blockLen);

                int mi = mergedIndex;
                merged.Add(mergedRef);
                mergedIndex++;

                for (int k = windowStart; k <= windowEnd; k++)
                {
                    origToMerged[sorted[k].OrigIdx] = mi;
                    origOffset[sorted[k].OrigIdx] = sorted[k].Offset - blockStart;
                }

                windowStart = windowEnd + 1;
            }
        }

        return (merged, origToMerged, origOffset);
    }

    /// <summary>
    /// 将合并后的块读取结果拆分回原始 TagRef 粒度的 TagValue 数组。
    /// </summary>
    /// <param name="mergedResults">驱动返回的合并结果（长度 = mergedRefs.Count）</param>
    /// <param name="originalRefs">原始 TagRef 列表（长度 = 原始变量数）</param>
    /// <param name="origToMerged">原始索引 → 合并后索引映射</param>
    /// <param name="origOffset">原始索引在合并块内的偏移</param>
    public static TagValue[] ExpandResults(
        TagValue[] mergedResults,
        IReadOnlyList<TagRef> originalRefs,
        int[] origToMerged,
        int[] origOffset)
    {
        int n = originalRefs.Count;
        var results = new TagValue[n];

        // 预计算每个原始 ref 在其所属合并块内的字节偏移
        var byteOffsets = new int[n];
        var groupMembers = new Dictionary<int, List<(int OrigIdx, int VarOffset)>>();
        for (int i = 0; i < n; i++)
        {
            int mi = origToMerged[i];
            if (!groupMembers.ContainsKey(mi))
                groupMembers[mi] = new List<(int, int)>();
            groupMembers[mi].Add((i, origOffset[i]));
        }
        foreach (var (_, members) in groupMembers)
        {
            var sorted = members.OrderBy(m => m.VarOffset).ToList();
            int cumBytes = 0;
            foreach (var (origIdx, _) in sorted)
            {
                byteOffsets[origIdx] = cumBytes;
                cumBytes += DataTypeByteSize(originalRefs[origIdx].DataType);
            }
        }

        for (int i = 0; i < n; i++)
        {
            int mi = origToMerged[i];
            var mr = mergedResults[mi];
            var origRef = originalRefs[i];

            if (mr.Raw is byte[] bytes)
            {
                // HslDeviceDriver 块读返回 byte[]
                int bo = byteOffsets[i];
                object value = ReadTypedFromBytes(bytes, bo, origRef.DataType);
                results[i] = new TagValue(origRef.TagId, origRef.DataType, value, mr.Quality, mr.Timestamp);
            }
            else if (mr.Raw is object[] block && origOffset[i] < block.Length)
            {
                // SimDriver 返回 object[]（兼容保留）
                results[i] = new TagValue(
                    origRef.TagId,
                    origRef.DataType,
                    block[origOffset[i]],
                    mr.Quality,
                    mr.Timestamp);
            }
            else
            {
                // Length=1 直接透传（TagId 可能不同，需重新构造）
                results[i] = new TagValue(
                    origRef.TagId,
                    origRef.DataType,
                    mr.Raw,
                    mr.Quality,
                    mr.Timestamp);
            }
        }

        return results;
    }

    /// <summary>DataType → 字节数（PLC word-oriented，Int16=2 字节为基准）</summary>
    private static int DataTypeByteSize(DataType dt) => dt switch
    {
        DataType.Bool   or DataType.Byte   => 2, // PLC 中 Bool/Byte 通常占 1 字
        DataType.Int16  or DataType.UInt16 => 2,
        DataType.Int32  or DataType.UInt32
                        or DataType.Float  => 4,
        DataType.Int64  or DataType.UInt64
                        or DataType.Double => 8,
        DataType.String => 32, // 默认 32 字节
        _ => 2
    };

    /// <summary>从字节数组中按偏移量读取指定类型的值</summary>
    private static object ReadTypedFromBytes(byte[] bytes, int byteOffset, DataType dt)
    {
        if (byteOffset < 0 || byteOffset >= bytes.Length)
            return 0;
        int remain = bytes.Length - byteOffset;
        return dt switch
        {
            DataType.Bool   => remain >= 2 ? BitConverter.ToInt16(bytes, byteOffset) != 0 : false,
            DataType.Byte   => bytes[byteOffset],
            DataType.Int16  => remain >= 2 ? BitConverter.ToInt16(bytes, byteOffset) : (short)0,
            DataType.UInt16 => remain >= 2 ? BitConverter.ToUInt16(bytes, byteOffset) : (ushort)0,
            DataType.Int32  => remain >= 4 ? BitConverter.ToInt32(bytes, byteOffset) : 0,
            DataType.UInt32 => remain >= 4 ? BitConverter.ToUInt32(bytes, byteOffset) : 0U,
            DataType.Int64  => remain >= 8 ? BitConverter.ToInt64(bytes, byteOffset) : 0L,
            DataType.UInt64 => remain >= 8 ? BitConverter.ToUInt64(bytes, byteOffset) : 0UL,
            DataType.Float  => remain >= 4 ? BitConverter.ToSingle(bytes, byteOffset) : 0f,
            DataType.Double => remain >= 8 ? BitConverter.ToDouble(bytes, byteOffset) : 0.0,
            // String/Raw 回退为 0
            _ => 0
        };
    }

    private const int FastScanMs = 100;
    private const int NormalScanMs = 200;
    private const int SlowScanMs = 500;

    private static int ScanClassToMs(ScanClass scan) => scan switch
    {
        ScanClass.Fast => FastScanMs,
        ScanClass.Normal => NormalScanMs,
        ScanClass.Slow => SlowScanMs,
        ScanClass.Event => 0, // Event = 不扫描
        _ => NormalScanMs
    };

    /// <summary>把批量更新发布到主管道 + 所有消费者 Channel（非阻塞写入）。</summary>
    private void Publish(IEnumerable<BatchUpdate> updates)
    {
        foreach (var update in updates)
        {
            _channel.Writer.TryWrite(update);
            foreach (var consumer in _consumerChannels)
                consumer.Writer.TryWrite(update);
        }
    }

    /// <summary>启动所有扫描组</summary>
    public void Start()
    {
        _running = true;
        foreach (var group in _scanGroups)
        {
            if (group.PeriodMs <= 0) continue; // 跳过 Event 类扫描组
            var cts = new CancellationTokenSource();
            var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(group.PeriodMs));
            _timers[group.Id] = (timer, cts);
            _ = PollLoopAsync(group, timer, cts.Token);
        }
        Logger.Info("PollEngine started with {Count} scan groups", _timers.Count);
    }

    /// <summary>停止所有扫描并关闭所有 Channel</summary>
    public void Stop()
    {
        _running = false;
        foreach (var (_, (timer, cts)) in _timers)
        {
            cts.Cancel();
            timer.Dispose();
            cts.Dispose();
        }
        _timers.Clear();
        _channel.Writer.TryComplete();
        foreach (var consumer in _consumerChannels)
            consumer.Writer.TryComplete();
        _consumerChannels.Clear();
        Logger.Info("PollEngine stopped");
    }

    private async Task PollLoopAsync(ScanGroup group, PeriodicTimer timer, CancellationToken ct)
    {
        while (_running)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct))
                    break;
            }
            catch (OperationCanceledException) { break; }
            var driver = _deviceManager.Get(group.DeviceId);
            if (driver == null)
            {
                Logger.Warn("Device {DeviceId} not found for scan group {GroupId}, will retry",
                    group.DeviceId, group.Id);
                continue; // 跳过本轮，等待设备延迟创建（异步重连）
            }

            try
            {
                var originalRefs = group.RefList;
                int maxBatch = driver.Capabilities.MaxBatchSize;

                // 1. 地址合并：仅对外部 PLC（SupportsBlockRead=true）合并相邻地址以减少网络往返；
                //    本机内存驱动（ModbusPro，SupportsBlockRead=false）地址读写在内存中为 O(1)，
                //    合并无收益反而徒增整段读取开销，故逐条透传。
                List<TagRef> mergedRefs;
                int[] origToMerged, origOffset;
                if (driver.Capabilities.SupportsBlockRead)
                {
                    (mergedRefs, origToMerged, origOffset) = MergeTagRefs(
                        originalRefs, MergeGap, maxBatch);
                }
                else
                {
                    mergedRefs = new List<TagRef>(originalRefs.Count);
                    origToMerged = new int[originalRefs.Count];
                    origOffset = new int[originalRefs.Count];
                    for (int i = 0; i < originalRefs.Count; i++)
                    {
                        mergedRefs.Add(originalRefs[i] with { Length = 1 });
                        origToMerged[i] = i;
                        origOffset[i] = 0;
                    }
                }

                // 2. 下发读取请求（本机内存按原始 DataType 逐条读取标量）
                var mergedResults = await driver.ReadBatchAsync(mergedRefs.ToArray(), ct);

                // 3. 拆分回原始粒度
                var expandedResults = ExpandResults(mergedResults, originalRefs, origToMerged, origOffset);

                // 3.5 过滤掉处于写入抑制窗口的 Tag（保留乐观写入的值不变）
                var filteredResults = expandedResults
                    .Where(tv => !_tagCache.IsSuppressed(tv.TagId))
                    .ToArray();

                // 4. 更新缓存并获取 BatchUpdate 列表（含工程量变换）
                var updates = _tagCache.UpdateBatch(filteredResults);

                // 5. 发布到主管道 + 所有消费者 Channel（非阻塞写入）
                Publish(updates);

                // 检测断线并触发重连
                _deviceManager.CheckAndReconnect(group.DeviceId, driver);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Poll error: Device={DeviceId}, Group={GroupId}", group.DeviceId, group.Id);
                // Mark all tags in this group as CommError（按原始 TagRef 粒度标记）
                var errorValues = group.RefList.Select(r => TagValue.CommError(r.TagId)).ToArray();
                var errorUpdates = _tagCache.UpdateBatch(errorValues);
                Publish(errorUpdates);

                _deviceManager.CheckAndReconnect(group.DeviceId, driver);
            }
        }
    }
}
