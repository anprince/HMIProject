using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>
/// 变量缓存——存储最新值和质量，变更时触发 INotifyPropertyChanged 以支持 WPF 绑定。
/// <para>
/// 同时实现 <see cref="IReadOnlyDictionary{TKey,TValue}"/> 只读视图：运行端 200ms 刷新原先每帧
/// <see cref="Snapshot"/> 整表拷贝（5000 变量下每秒 5 次全量字典分配），改走视图后按需查值、零拷贝。
/// </para>
/// </summary>
public sealed class TagCache : INotifyPropertyChanged, IReadOnlyDictionary<string, TagValue>
{
    private readonly ConcurrentDictionary<string, TagValue> _cache = new();

    /// <summary>Tag 定义表，用于 Scale/Offset 工程量变换（可选）</summary>
    private readonly ConcurrentDictionary<string, Tag>? _tagDefs;

    public TagCache(IDictionary<string, Tag>? tagDefs = null)
    {
        if (tagDefs != null)
            _tagDefs = new ConcurrentDictionary<string, Tag>(tagDefs);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>按 TagId 索引缓存值（用于 WPF 绑定路径 "TagCache[TagId]"）</summary>
    public TagValue? this[string tagId]
    {
        get => _cache.TryGetValue(tagId, out var v) ? v : null;
        set
        {
            if (value.HasValue)
            {
                _cache[tagId] = value.Value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tagId}]"));
            }
        }
    }

    /// <summary>
    /// 批量更新（来自轮询结果），应用 Scale/Offset 工程量变换。
    /// <para>
    /// 传入 <paramref name="readStartUtc"/>（本次轮询开始读 PLC 的时刻）时，会在**落值临界区内**
    /// 再做一次 <see cref="ShouldDiscardPollResult"/> 判定并丢弃偏旧读数：调用方（轮询循环）的预过滤
    /// 与这里的落值之间可能刚好发生一次操作员写入，只依赖预过滤结果会把偏旧值落到写入之后、覆盖乐观值。
    /// </para>
    /// </summary>
    public List<BatchUpdate> UpdateBatch(TagValue[] values, DateTime? readStartUtc = null)
    {
        var updates = new List<BatchUpdate>(values.Length);
        var changedTags = new List<string>(values.Length);

        lock (_writeSync)
        {
            foreach (var tv in values)
            {
                if (readStartUtc is { } readStart && ShouldDiscardPollResult(tv.TagId, readStart))
                    continue; // 写入抑制窗口内 / 读开始后才发生的写入 → 这个值偏旧

                _cache[tv.TagId] = tv;

                // 工程量变换：Scale * Raw + Offset
                double transformed = ConvertRawToDouble(tv.Raw);
                if (_tagDefs != null && _tagDefs.TryGetValue(tv.TagId, out var def))
                    transformed = transformed * def.Scale + def.Offset;

                updates.Add(new BatchUpdate(tv.TagId, tv.DataType, tv.Raw, transformed, tv.Quality, tv.Timestamp));
                changedTags.Add(tv.TagId);
            }
        }

        // 事件在锁外触发：UI 绑定回调可能重入缓存（如回填控件触发写入），持锁回调会死锁
        foreach (var tagId in changedTags)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tagId}]"));

        return updates;
    }

    /// <summary>获取单个变量最新值</summary>
    public TagValue Get(string tagId)
        => _cache.TryGetValue(tagId, out var v) ? v : TagValue.Bad(tagId);

    /// <summary>获取工程变换后的值</summary>
    public double GetTransformed(string tagId)
    {
        var tv = Get(tagId);
        double raw = ConvertRawToDouble(tv.Raw);
        if (_tagDefs != null && _tagDefs.TryGetValue(tagId, out var def))
            return raw * def.Scale + def.Offset;
        return raw;
    }

    /// <summary>
    /// 单点写入（用于控件写回值更新缓存）。
    /// 数据类型/质量必须由调用方按变量定义传入——原先固定 Int32/Good，
    /// 会让温度计、仪表盘等按 DataType 决定小数位的控件在写入后短暂跳成 0 位。
    /// </summary>
    public void Set(string tagId, object value, DataType dataType = DataType.Int32, Quality quality = Quality.Good)
    {
        var now = DateTime.UtcNow;
        var tv = new TagValue(tagId, dataType, value, quality, now);
        lock (_writeSync)
        {
            _lastWriteUtc[tagId] = now; // 先记写序，再落值：与 UpdateBatch 的判定顺序配合（见 UpdateBatch）
            _cache[tagId] = tv;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tagId}]"));
    }

    // ─── 写入抑制窗口 ───

    /// <summary>抑制记录：设置时刻 + 过期时刻（设置时刻用于判定"轮询读发生在写入之前"）</summary>
    private readonly record struct SuppressEntry(DateTime SetAtUtc, DateTime ExpiryUtc);

    /// <summary>写入抑制字典：TagId → 抑制记录</summary>
    private readonly ConcurrentDictionary<string, SuppressEntry> _suppressedUntil = new();

    /// <summary>
    /// 写序标记：TagId → 最近一次写入时刻。与抑制窗口无关——
    /// 工程把 <c>WriteSuppressWindowMs</c> 配成 0 时没有抑制窗口，但"读开始早于写入"的偏旧读数
    /// 仍然必须丢弃，否则这次读完会把乐观值覆盖回 PLC 旧值（界面写完立刻跳回）。
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTime> _lastWriteUtc = new();

    /// <summary>
    /// 写路径（Set/SetWithSuppress）与轮询落值（UpdateBatch）的互斥锁。
    /// 两者必须互斥才能保证"落值时的写序判定"与"写入的抑制+落值"不会互相穿插：
    /// 否则轮询可能恰好落在"已判定可接受、尚未落值"的窗口里，把一个偏旧读数写到写入之后（覆盖乐观值）。
    /// 竞争极低（写少、落值每周期一次），持锁区只做字典写入，事件在锁外触发。
    /// </summary>
    private readonly object _writeSync = new();

    /// <summary>标记 Tag 进入写入抑制窗口</summary>
    public void SuppressTag(string tagId, TimeSpan window)
    {
        if (window <= TimeSpan.Zero) return;
        var now = DateTime.UtcNow;
        _suppressedUntil[tagId] = new SuppressEntry(now, now + window);
    }

    /// <summary>检查 Tag 是否处于写入抑制期（过期自动清理）</summary>
    public bool IsSuppressed(string tagId)
    {
        if (_suppressedUntil.TryGetValue(tagId, out var entry))
        {
            if (DateTime.UtcNow < entry.ExpiryUtc) return true;
            _suppressedUntil.TryRemove(tagId, out _); // 过期清理
        }
        return false;
    }

    /// <summary>
    /// 判断某次轮询读回的结果是否应丢弃——比 <see cref="IsSuppressed"/> 多一层"读序"判断。
    /// <para>
    /// 轮询读一次 PLC 可能耗时几十~几百毫秒：读期间操作员写入时，读完时抑制窗口可能已经过期，
    /// 仅看 IsSuppressed 会把"写入前的旧值"写进缓存、覆盖掉乐观值（界面表现为写完立刻跳回旧值）。
    /// 这里用「抑制设置时刻 ≥ 本次读开始时刻」把这种情况兜住。
    /// </para>
    /// </summary>
    /// <param name="tagId">变量名</param>
    /// <param name="readStartUtc">本次轮询读取的开始时刻（UTC）</param>
    public bool ShouldDiscardPollResult(string tagId, DateTime readStartUtc)
    {
        if (_suppressedUntil.TryGetValue(tagId, out var entry))
        {
            if (DateTime.UtcNow < entry.ExpiryUtc) return true;   // 仍在抑制窗口内
            if (entry.SetAtUtc >= readStartUtc) return true;      // 窗口已过期，但写入晚于本次读的开始 → 该读值偏旧

            _suppressedUntil.TryRemove(tagId, out _);             // 彻底过期，顺手清理
        }

        // 写序兜底：覆盖"抑制窗口=0"的配置——没有窗口，但读开始早于最近一次写入时该值必然偏旧
        if (_lastWriteUtc.TryGetValue(tagId, out var writeAt))
        {
            if (writeAt >= readStartUtc) return true;
            _lastWriteUtc.TryRemove(tagId, out _);                // 已被后续读覆盖，清理（标记不会粘住）
        }

        return false;
    }

    /// <summary>
    /// 立即解除写入抑制。写入失败回滚用：不必等窗口自然过期，下一次轮询就能把 PLC 真实值读回，
    /// 避免「界面显示已写入、实际未生效」的乐观值一直挂在界面上。
    /// </summary>
    public void ClearSuppress(string tagId)
    {
        _suppressedUntil.TryRemove(tagId, out _);
        _lastWriteUtc.TryRemove(tagId, out _); // 写序标记一并清除：失败后必须让下一次轮询把真实值读回
    }

    /// <summary>
    /// 乐观写入 + 启动抑制窗口（便捷组合方法）。
    /// 顺序是"先挂抑制、再写值"：反过来则两步之间轮询可能刚好读回旧值，
    /// 而这个旧值因为抑制还没生效会被正常写进缓存。
    /// </summary>
    public void SetWithSuppress(string tagId, object value, TimeSpan suppressWindow,
        DataType dataType = DataType.Int32, Quality quality = Quality.Good)
    {
        // 抑制与落值在同一临界区内完成：原先分两步（先 SuppressTag 再 Set），
        // 轮询可能落在两步之间，把"读开始早于写入"的偏旧值落进缓存，覆盖掉乐观值。
        var now = DateTime.UtcNow;
        var tv = new TagValue(tagId, dataType, value, quality, now);
        lock (_writeSync)
        {
            if (suppressWindow > TimeSpan.Zero)
                _suppressedUntil[tagId] = new SuppressEntry(now, now + suppressWindow);
            _lastWriteUtc[tagId] = now;
            _cache[tagId] = tv;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tagId}]"));
    }

    // ─── IReadOnlyDictionary 只读视图（热路径按需查值，避免整表拷贝） ───

    TagValue IReadOnlyDictionary<string, TagValue>.this[string key] => Get(key);

    /// <summary>当前已缓存的变量数</summary>
    public int Count => _cache.Count;

    public IEnumerable<string> Keys => _cache.Keys;

    public IEnumerable<TagValue> Values => _cache.Values;

    public bool ContainsKey(string key) => _cache.ContainsKey(key);

    public bool TryGetValue(string key, out TagValue value) => _cache.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<string, TagValue>> GetEnumerator() => _cache.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _cache.GetEnumerator();

    /// <summary>获取所有缓存值（一次性拷贝；热路径请用只读字典视图，不要每帧调用本方法）</summary>
    public IReadOnlyDictionary<string, TagValue> Snapshot() => new Dictionary<string, TagValue>(_cache);

    /// <summary>将 Raw 值安全转换为 double</summary>
    public static double ConvertRawToDouble(object? raw) => raw switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        byte b => b,
        short s => s,
        ushort us => us,
        int i => i,
        uint ui => ui,
        long l => l,
        ulong ul => (double)ul,
        float f => f,
        double d => d,
        string s => double.TryParse(s, out var r) ? r : 0,
        _ => 0
    };

    internal ConcurrentDictionary<string, TagValue> Raw => _cache;
}
