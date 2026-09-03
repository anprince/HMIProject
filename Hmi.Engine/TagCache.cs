using System.Collections.Concurrent;
using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>变量缓存——存储最新值和质量，变更时触发 INotifyPropertyChanged 以支持 WPF 绑定</summary>
public sealed class TagCache : INotifyPropertyChanged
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

    /// <summary>批量更新（来自轮询结果），应用 Scale/Offset 工程量变换</summary>
    public List<BatchUpdate> UpdateBatch(TagValue[] values)
    {
        var updates = new List<BatchUpdate>(values.Length);
        foreach (var tv in values)
        {
            _cache[tv.TagId] = tv;

            // 工程量变换：Scale * Raw + Offset
            double transformed = ConvertRawToDouble(tv.Raw);
            if (_tagDefs != null && _tagDefs.TryGetValue(tv.TagId, out var def))
                transformed = transformed * def.Scale + def.Offset;

            updates.Add(new BatchUpdate(tv.TagId, tv.DataType, tv.Raw, transformed, tv.Quality, tv.Timestamp));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tv.TagId}]"));
        }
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

    /// <summary>单点写入（用于控件写回值更新缓存）</summary>
    public void Set(string tagId, object value)
    {
        var tv = new TagValue(tagId, DataType.Int32, value, Quality.Good, DateTime.UtcNow);
        _cache[tagId] = tv;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{tagId}]"));
    }

    // ─── 写入抑制窗口 ───

    /// <summary>写入抑制字典：TagId → 过期 UTC 时间</summary>
    private readonly ConcurrentDictionary<string, DateTime> _suppressedUntil = new();

    /// <summary>标记 Tag 进入写入抑制窗口</summary>
    public void SuppressTag(string tagId, TimeSpan window)
    {
        if (window <= TimeSpan.Zero) return;
        _suppressedUntil[tagId] = DateTime.UtcNow + window;
    }

    /// <summary>检查 Tag 是否处于写入抑制期（过期自动清理）</summary>
    public bool IsSuppressed(string tagId)
    {
        if (_suppressedUntil.TryGetValue(tagId, out var expiry))
        {
            if (DateTime.UtcNow < expiry) return true;
            _suppressedUntil.TryRemove(tagId, out _); // 过期清理
        }
        return false;
    }

    /// <summary>乐观写入 + 启动抑制窗口（便捷组合方法）</summary>
    public void SetWithSuppress(string tagId, object value, TimeSpan suppressWindow)
    {
        Set(tagId, value);
        SuppressTag(tagId, suppressWindow);
    }

    /// <summary>获取所有缓存值</summary>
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
