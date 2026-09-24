using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Channels;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>
/// 块读合并参数。
/// <para>
/// 字区（D/FD/HD…）与位区（X/Y/M…）必须分开约束：PLC 协议对两者的单次读取上限不同
/// （信捷内部协议：字 120、位 1920），且位区只能走位读。地址边界用于拒绝跨协议分段的合并
/// （信捷 D 寄存器在 10000 处换编码段）。
/// </para>
/// </summary>
/// <param name="GapThreshold">地址整段间隔（字/点），0 = 禁用合并（全透传）</param>
/// <param name="MaxWords">单个字块的最大字数</param>
/// <param name="MaxBits">单个位块的最大点数</param>
/// <param name="AddressBoundary">地址边界：跨越该数值的地址不并入同一块（0 = 无边界）</param>
public readonly record struct MergeOptions(
    int GapThreshold = 0,
    int MaxWords = 256,
    int MaxBits = 256,
    int AddressBoundary = 0);

/// <summary>轮询引擎——按扫描类分组定时采集，结果经 Channel 管道分发给报警/趋势等下游</summary>
public sealed class PollEngine
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly DeviceManager _deviceManager;
    private readonly TagCache _tagCache;
    private readonly List<ScanGroup> _scanGroups = new();
    private readonly ConcurrentDictionary<string, (PeriodicTimer Timer, CancellationTokenSource Cts)> _timers = new();
    /// <summary>每个扫描组的轮询循环任务（Stop/Rebuild 限时等待旧循环退出用，防新旧组并存双发 BatchUpdate）</summary>
    private readonly ConcurrentDictionary<string, Task> _loopTasks = new();
    private volatile bool _running;

    /// <summary>
    /// 扫描组代次：RebuildScanGroups / Stop 时自增。
    /// 每个轮询循环记住自己启动时的代次，读回结果后先比对——代次不符说明本循环已被换掉，
    /// 它读到的是上一代画面的数据，既不能写缓存也不能发布（否则报警重复触发、趋势重复采样）。
    /// 有了它，重建就不必在 UI 线程限时等待旧循环退出。
    /// </summary>
    private int _generation;

    /// <summary>
    /// BatchUpdate 主管道 —— <b>懒创建</b>：只有真正访问过 <see cref="Reader"/> 才分配。
    /// 运行端只用 Subscribe() 的独立通道，主通道若无人读取却仍在发布，会随轮询无上限堆积。
    /// </summary>
    private Channel<BatchUpdate>? _channel;

    /// <summary>额外的消费者列表 —— 每个消费者获得独立拷贝</summary>
    private readonly List<Channel<BatchUpdate>> _consumerChannels = new();
    private readonly object _consumerLock = new();

    /// <summary>
    /// 每个消费者通道的容量上限（超出后丢弃最旧更新）。
    /// 消费者停滞（如订阅后从未 Start）时积压被限制在此，避免运行端长时间运行内存无上限增长；
    /// 实时数据丢弃最旧更新不影响状态判读——报警与界面只关心最新值。需在 Subscribe()/Reader 之前设置。
    /// </summary>
    public int ConsumerChannelCapacity { get; set; } = 4096;

    /// <summary>获取主 Channel Reader（供单一下游消费者使用）</summary>
    public ChannelReader<BatchUpdate> Reader => LazyInitializer.EnsureInitialized(ref _channel, CreateChannel).Reader;

    /// <summary>注册一个新的消费者 Channel，轮询结果将同时发布到此 Channel</summary>
    public ChannelReader<BatchUpdate> Subscribe()
    {
        var ch = CreateChannel();
        lock (_consumerLock)
            _consumerChannels.Add(ch);
        return ch.Reader;
    }

    /// <summary>
    /// 创建一条有界更新通道：容量 <see cref="ConsumerChannelCapacity"/>，满时丢弃最旧更新。
    /// 用有界通道兜底消费者停滞场景（订阅后未消费 / 消费线程卡住）——无界通道会让积压无限增长直至 OOM。
    /// </summary>
    private Channel<BatchUpdate> CreateChannel() =>
        Channel.CreateBounded<BatchUpdate>(new BoundedChannelOptions(Math.Max(1, ConsumerChannelCapacity))
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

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
        // 0. 先推进代次：此刻起，任何旧循环读回结果都会被判定为过期并丢弃。
        //    （本方法在 UI 线程执行，不能限时等待慢速读——见下方说明。）
        Interlocked.Increment(ref _generation);

        // 1. 取消所有旧轮询循环。timer/cts 由各循环任务自己在 finally 中释放——
        //    旧实现在这里提前 Dispose，正在 await WaitForNextTickAsync / 使用 ct 读 PLC 的循环
        //    会抛 ObjectDisposedException 逃逸成未观察异常，扫描组静默死亡且无任何告警。
        foreach (var (_, (_, cts)) in _timers)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { /* 已释放，忽略 */ }
            catch (AggregateException ex) { Logger.Warn(ex, "重建时取消旧轮询循环的回调抛异常（已忽略）"); }
        }

        // 2. 不再限时等待旧循环退出：这里跑在 UI 线程（画面导航），旧循环若卡在一次慢速 PLC 读上，
        //    等待会直接变成 250ms 界面卡顿。旧循环迟到的问题已由代次守卫（步骤 0）解决，
        //    它读回结果后会自弃，不会与新一代循环形成 BatchUpdate 双发。
        //    注意：旧循环**保留登记**（各自的 group.Id 唯一，不会与新循环冲突），由循环自己在 finally
        //    中注销——否则 Stop() 看不见这些仍在途的循环，退出时会出现"驱动已释放、读还在飞"的噪音崩溃。

        // 3. 重建 ScanGroup 列表
        var newGroups = BuildScanGroups(filteredTags);
        _scanGroups.Clear();
        _scanGroups.AddRange(newGroups);

        // 4. 如果引擎正在运行，启动新定时器（新循环记录当前代次）
        if (_running)
        {
            foreach (var group in _scanGroups)
                StartLoop(group);
        }

        Logger.Info("PollEngine rebuilt with {TagCount} tags in {GroupCount} groups",
            _scanGroups.Sum(g => g.RefList.Count), _scanGroups.Count);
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
        MergeTagRefs(IReadOnlyList<TagRef> refs, MergeOptions options)
    {
        int n = refs.Count;
        var merged = new List<TagRef>();
        var origToMerged = new int[n];
        var origOffset = new int[n];

        // 未启用合并或单条数据：全部透传
        if (options.GapThreshold <= 0 || n <= 1)
        {
            for (int i = 0; i < n; i++)
            {
                merged.Add(refs[i] with { Length = 1 });
                origToMerged[i] = i;
                origOffset[i] = 0;
            }
            return (merged, origToMerged, origOffset);
        }

        // 按寄存器类型 + 位/字区分类（同设备已经在 ScanGroup 层级保证）。
        // 位区（X/Y/M）必须单独成组并走位读：并入字块后用字读读位区，语义与协议都不成立。
        var parsed = new List<(int OrigIdx, string RegType, int Offset, TagRef Ref, bool BitArea)>();
        var unparsed = new List<(int OrigIdx, TagRef Ref)>();

        for (int i = 0; i < n; i++)
        {
            if (AddressParser.TryParse(refs[i].Address, out var rt, out var off))
            {
                bool bitArea = AddressParser.IsBitArea(refs[i].Address) && refs[i].DataType == DataType.Bool;
                parsed.Add((i, rt, off, refs[i], bitArea));
            }
            else
            {
                unparsed.Add((i, refs[i]));
            }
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

        // 按（寄存器类型, 位/字区）分组，每组内按 offset 排序
        var groups = parsed.GroupBy(p => (p.RegType, p.BitArea));

        foreach (var group in groups)
        {
            bool bitArea = group.Key.BitArea;
            int maxLength = Math.Max(1, bitArea ? options.MaxBits : options.MaxWords);
            var sorted = group.OrderBy(p => p.Offset).ToList();

            int windowStart = 0;
            while (windowStart < sorted.Count)
            {
                int windowEnd = windowStart;

                // 扩展合并窗口：相邻地址间隔 ≤ gapThreshold、总长 ≤ 该区批上限、且不跨地址边界
                while (windowEnd + 1 < sorted.Count)
                {
                    int gap = sorted[windowEnd + 1].Offset - sorted[windowEnd].Offset;
                    // 块长按"最末成员地址 + 该成员自身字宽"计算：Int32/Double 占多字，
                    // 只按地址算会把块截短，导致这些成员读到块外的字节（值恒为 0）。
                    int nextLen = sorted[windowEnd + 1].Offset + DataTypeWordWidth(sorted[windowEnd + 1].Ref.DataType)
                                  - sorted[windowStart].Offset;

                    if (gap > options.GapThreshold + 1 || nextLen > maxLength)
                        break;

                    // 地址边界：跨协议分段（如信捷 D 区 10000 处换编码段）不并入同一块
                    if (options.AddressBoundary > 0
                        && sorted[windowStart].Offset / options.AddressBoundary != sorted[windowEnd + 1].Offset / options.AddressBoundary)
                        break;

                    windowEnd++;
                }

                // 位区块：DataType=Bool、Length= 点数（驱动走位读）
                // 字区块：DataType=Raw、Length= 字数（驱动走块读）
                // 单成员"块"不构成块：保留成员自身类型走常规类型读，
                // 否则驱动会按 Raw 走原始字读（String 等类型会被读错，且依赖驱动的 Raw 分支实现）。
                int blockStart = sorted[windowStart].Offset;
                int blockLen = sorted[windowEnd].Offset + DataTypeWordWidth(sorted[windowEnd].Ref.DataType) - blockStart;
                var anchor = sorted[windowStart].Ref;
                var mergedRef = blockLen <= 1
                    ? anchor with { Length = 1 }
                    : new TagRef(
                        anchor.TagId,
                        anchor.Address,
                        bitArea ? DataType.Bool : DataType.Raw,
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

    /// <summary>兼容旧签名（不区分位/字批上限与地址边界）。</summary>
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
    /// <param name="wordOrder">原始字节的字序（取驱动声明的协议口径，见 <see cref="DriverCapabilities.WordOrder"/>）</param>
    public static TagValue[] ExpandResults(
        TagValue[] mergedResults,
        IReadOnlyList<TagRef> originalRefs,
        int[] origToMerged,
        int[] origOffset,
        WordOrder wordOrder)
    {
        int n = originalRefs.Count;
        var results = new TagValue[n];

        for (int i = 0; i < n; i++)
        {
            int mi = origToMerged[i];
            var mr = mergedResults[mi];
            var origRef = originalRefs[i];

            if (mr.Raw is byte[] bytes)
            {
                // HslDeviceDriver 块读按字返回：字节偏移 = 块内字偏移 × 2。
                // 绝不能用"成员紧密排布"累加字节——地址有间隔时（默认 AddressMergeGap=5 的常见形态）
                // 后续成员会被算到错误位置，读回的是别的寄存器的值。
                int bo = origOffset[i] * 2;
                object value = ReadTypedFromBytes(bytes, bo, origRef.DataType, wordOrder);
                results[i] = new TagValue(origRef.TagId, origRef.DataType, value, mr.Quality, mr.Timestamp);
            }
            else if (mr.Raw is bool[] bits && origOffset[i] < bits.Length)
            {
                // 位区块（信捷/三菱等位区）：每个点 1 个 bool
                results[i] = new TagValue(
                    origRef.TagId,
                    origRef.DataType,
                    bits[origOffset[i]],
                    mr.Quality,
                    mr.Timestamp);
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

    /// <summary>
    /// DataType 占几个 16 位字（PLC 字寻址）：Bool/Byte/Int16/UInt16/Raw = 1，Int32/UInt32/Float = 2，
    /// Int64/UInt64/Double = 4，String = 16（按 32 字节约定）。用于块长与批上限计算。
    /// </summary>
    internal static int DataTypeWordWidth(DataType dt) => dt switch
    {
        DataType.Int32 or DataType.UInt32 or DataType.Float => 2,
        DataType.Int64 or DataType.UInt64 or DataType.Double => 4,
        DataType.String => 16,
        _ => 1
    };

    /// <summary>从字节数组中按偏移量读取指定类型的值（字序按协议口径）</summary>
    private static object ReadTypedFromBytes(byte[] bytes, int byteOffset, DataType dt, WordOrder order)
    {
        if (byteOffset < 0 || byteOffset >= bytes.Length)
            return 0;
        int remain = bytes.Length - byteOffset;
        return dt switch
        {
            DataType.Bool   => remain >= 2 ? RawWordCodec.ToInt16(bytes, byteOffset, order) != 0 : false,
            DataType.Byte   => bytes[byteOffset],
            DataType.Int16  => remain >= 2 ? RawWordCodec.ToInt16(bytes, byteOffset, order) : (short)0,
            DataType.UInt16 => remain >= 2 ? RawWordCodec.ToUInt16(bytes, byteOffset, order) : (ushort)0,
            DataType.Int32  => remain >= 4 ? RawWordCodec.ToInt32(bytes, byteOffset, order) : 0,
            DataType.UInt32 => remain >= 4 ? RawWordCodec.ToUInt32(bytes, byteOffset, order) : 0U,
            DataType.Int64  => remain >= 8 ? RawWordCodec.ToInt64(bytes, byteOffset, order) : 0L,
            DataType.UInt64 => remain >= 8 ? RawWordCodec.ToUInt64(bytes, byteOffset, order) : 0UL,
            DataType.Float  => remain >= 4 ? RawWordCodec.ToSingle(bytes, byteOffset, order) : 0f,
            DataType.Double => remain >= 8 ? RawWordCodec.ToDouble(bytes, byteOffset, order) : 0.0,
            // String/Raw 回退为 0
            _ => 0
        };
    }

    private const int FastScanMs = 100;
    private const int NormalScanMs = 200;
    private const int SlowScanMs = 500;

    /// <summary>扫描类 → 周期（ms）；Event=0 表示非周期采集。估算器复用同一份映射。</summary>
    internal static int ScanClassToMs(ScanClass scan) => scan switch
    {
        ScanClass.Fast => FastScanMs,
        ScanClass.Normal => NormalScanMs,
        ScanClass.Slow => SlowScanMs,
        ScanClass.Event => 0, // Event = 不扫描
        _ => NormalScanMs
    };

    /// <summary>
    /// 外部（操作员操作控件）写入后注入一条更新。
    /// 轮询结果之外，人工写入也必须进通道——否则报警评估、脚本 OnTagChange、趋势缓冲
    /// 完全看不到操作员写入：写了不触发报警、不触发脚本。
    /// </summary>
    public void PublishValue(BatchUpdate update) => Publish(new[] { update });

    /// <summary>把批量更新发布到主管道 + 所有消费者 Channel（非阻塞写入）。</summary>
    private void Publish(IEnumerable<BatchUpdate> updates)
    {
        // 消费者列表取快照：Subscribe() 可能来自其他线程（例如运行期才启动的趋势缓冲），
        // 直接 foreach 迭代会与 Add 竞争。
        Channel<BatchUpdate>[] consumers;
        lock (_consumerLock)
            consumers = _consumerChannels.ToArray();

        var main = _channel; // 未被读取时保持 null：不分配通道自然也不会堆积
        foreach (var update in updates)
        {
            main?.Writer.TryWrite(update);
            foreach (var consumer in consumers)
                consumer.Writer.TryWrite(update);
        }
    }

    /// <summary>启动所有扫描组</summary>
    public void Start()
    {
        _running = true;
        foreach (var group in _scanGroups)
            StartLoop(group);
        Logger.Info("PollEngine started with {Count} scan groups", _timers.Count);
    }

    /// <summary>
    /// 为单个扫描组启动轮询循环并登记任务。
    /// 循环结束后（含取消/异常路径）由任务自己在 finally 中释放 timer 与 cts；
    /// 调用方（Start/RebuildScanGroups/Stop）只负责 Cancel，绝不提前 Dispose —— 防 ODE 释放竞态。
    /// </summary>
    private void StartLoop(ScanGroup group)
    {
        if (group.PeriodMs <= 0) return; // 跳过 Event 类扫描组
        var generation = Volatile.Read(ref _generation); // 本循环所属代次：被 Rebuild/Stop 换掉后必须自弃
        var cts = new CancellationTokenSource();
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(group.PeriodMs));
        _timers[group.Id] = (timer, cts);
        var task = PollLoopAsync(group, timer, cts, generation, group.Id);
        _loopTasks[group.Id] = task;
        // 收尾：移除登记（仅当登记的仍是本任务，防 Rebuild 后同 Id 新任务被误删）；
        // 循环若意外崩溃记 Error 日志而非静默——这是"扫描组静默死亡"的最后防线。
        _ = task.ContinueWith(
            t =>
            {
                _loopTasks.TryRemove(new KeyValuePair<string, Task>(group.Id, task));
                if (t.IsFaulted)
                    Logger.Error(t.Exception, "Poll loop crashed: Device={DeviceId}, Group={GroupId}",
                        group.DeviceId, group.Id);
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>停止所有扫描并关闭所有 Channel</summary>
    public void Stop()
    {
        _running = false;

        // 推进代次：已在途的读回结果将自弃，不再写缓存/发布
        Interlocked.Increment(ref _generation);

        // 取消可能抛异常：Cancel() 会同步执行所有已注册的回调，回调抛出的异常会被聚合后从 Cancel() 抛出
        // （HslDeviceDriver 等会注册取消回调）。这里必须逐条兜住——一旦中断，
        // 下面的通道 Complete 会被跳过，下游 ReadAllAsync 永不结束。
        try
        {
            foreach (var (_, (_, cts)) in _timers)
            {
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { /* 循环已自行释放，忽略 */ }
                catch (AggregateException ex) { Logger.Warn(ex, "停止时取消轮询循环的回调抛异常（已忽略）"); }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "停止时取消轮询循环失败（继续收尾）");
        }

        // 限时等待所有轮询循环退出（timer/cts 由循环自身在 finally 中释放，不再提前 Dispose）。
        // 扫描周期最长 Slow=500ms，1s 足够；超时则剩余循环自然收尾，不阻塞调用线程。
        try { Task.WhenAll(_loopTasks.Values.ToArray()).Wait(TimeSpan.FromSeconds(1)); }
        catch { /* 循环内的取消异常已就地处理，此处兜底 */ }

        _timers.Clear();
        _loopTasks.Clear();
        _channel?.Writer.TryComplete();

        Channel<BatchUpdate>[] consumers;
        lock (_consumerLock)
        {
            consumers = _consumerChannels.ToArray();
            _consumerChannels.Clear();
        }
        foreach (var consumer in consumers)
            consumer.Writer.TryComplete();
        Logger.Info("PollEngine stopped");
    }

    /// <summary>
    /// 轮询循环外壳：保证无论以何种方式退出（正常/取消/异常），timer 与 cts 都在 finally 中释放，
    /// 并把登记项注销掉（仅当登记的仍是自己，防 Rebuild 后同 key 新循环被误删）。
    /// 自注销是"重建不再清表"的前提：旧循环留在登记里，Stop() 才能取消并等待它退出。
    /// </summary>
    private async Task PollLoopAsync(ScanGroup group, PeriodicTimer timer, CancellationTokenSource cts,
        int generation, string key)
    {
        try
        {
            await RunPollLoopAsync(group, timer, cts.Token, generation).ConfigureAwait(false);
        }
        finally
        {
            timer.Dispose();
            cts.Dispose();
            _timers.TryRemove(new KeyValuePair<string, (PeriodicTimer, CancellationTokenSource)>(key, (timer, cts)));
        }
    }

    private async Task RunPollLoopAsync(ScanGroup group, PeriodicTimer timer, CancellationToken ct, int generation)
    {
        while (_running)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    break;
            }
            // Stop/Rebuild 的 Cancel 与定时器释放都会到这里；必须安静退出——
            // 否则异常逃逸 fire-and-forget 任务成为未观察异常，扫描组静默死亡。
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            { break; }

            // 代次守卫：本循环已被 Rebuild/Stop 换掉时不必再发起新的 PLC 读
            if (Volatile.Read(ref _generation) != generation)
                break;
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
                var caps = driver.Capabilities;

                // 1. 地址合并：仅对外部 PLC（SupportsBlockRead=true）合并相邻地址以减少网络往返；
                //    本机内存驱动（ModbusPro，SupportsBlockRead=false）地址读写在内存中为 O(1)，
                //    合并无收益反而徒增整段读取开销，故逐条透传。
                List<TagRef> mergedRefs;
                int[] origToMerged, origOffset;
                if (caps.SupportsBlockRead)
                {
                    // 批上限按驱动声明的协议能力取（字/位分开、含地址分段边界），
                    // 避免把 256 字的块交给单次读上限只有 120 字的协议层再拆一次
                    (mergedRefs, origToMerged, origOffset) = MergeTagRefs(
                        originalRefs,
                        new MergeOptions(MergeGap, caps.EffectiveMaxBlockWords, caps.EffectiveMaxBlockBits, caps.AddressBlockBoundary));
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
                var readStartUtc = DateTime.UtcNow; // 读序基准：用于识别"读期间发生写入"的偏旧读数
                var mergedResults = await driver.ReadBatchAsync(mergedRefs.ToArray(), ct);

                // 2.5 代次守卫（关键）：这次读可能跨越了一次画面导航——Rebuild/Stop 已推进代次，
                //     说明本轮数据属于上一代画面。必须丢弃而不是发布，否则与新一代循环形成双发：
                //     报警重复触发、趋势重复采样、旧画面数值覆盖新画面。
                if (Volatile.Read(ref _generation) != generation)
                    break;

                // 3. 拆分回原始粒度
                var expandedResults = ExpandResults(mergedResults, originalRefs, origToMerged, origOffset, driver.Capabilities.WordOrder);

                // 4. 更新缓存并获取 BatchUpdate 列表（含工程量变换）。
                //    写入抑制窗口内、以及"读开始后才发生写入"的偏旧读数由 TagCache 在**落值临界区内**
                //    判定并丢弃（见 TagCache.UpdateBatch(values, readStartUtc)）：这里不再预先过滤——
                //    预过滤与落值之间仍可能插入一次写入，那样偏旧值会落到写入之后、覆盖乐观值。
                var updates = _tagCache.UpdateBatch(expandedResults, readStartUtc);

                // 5. 发布到主管道 + 所有消费者 Channel（非阻塞写入）
                Publish(updates);

                // 检测断线并触发重连
                _deviceManager.CheckAndReconnect(group.DeviceId, driver);
            }
            // 轮询主体内的取消/释放异常交给外壳安静收尾（finally 释放资源），不标 CommError 制造噪音
            catch (Exception ex) when (ex is not (OperationCanceledException or ObjectDisposedException))
            {
                // 过期循环的失败也不该上报：否则一次画面导航会把新画面的变量误标成 CommError
                if (Volatile.Read(ref _generation) != generation)
                    break;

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
