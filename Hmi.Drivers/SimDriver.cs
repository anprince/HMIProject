using System.Collections.Concurrent;
using Hmi.Core;

namespace Hmi.Drivers;

/// <summary>离线模拟驱动——五种自动行为 + 跨标签联动</summary>
public sealed class SimDriver : IDeviceDriver
{
    private readonly ConcurrentDictionary<string, (object Value, SimBehavior Behavior)> _store = new();
    private readonly List<SimLink> _links = new();
    private readonly Random _rng = new();
    private volatile bool _connected;

    public string DriverId { get; }
    public bool IsConnected => _connected;
    public string? LastError => null; // SimDriver 无连接错误
    public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: false, SupportsSubscription: false);

    public SimDriver(string driverId) => DriverId = driverId;

    public Task ConnectAsync(CancellationToken ct = default)
    {
        _connected = true;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync() { _connected = false; return Task.CompletedTask; }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        _store.Clear();
        _links.Clear();
        return ValueTask.CompletedTask;
    }

    /// <summary>单点读取</summary>
    public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
    {
        if (_store.TryGetValue(address, out var entry))
            return Task.FromResult<object?>(entry.Value);
        return Task.FromResult<object?>(null);
    }

    /// <summary>注册模拟变量并设置行为</summary>
    public void Register(string name, object initialValue, SimBehavior? behavior = null)
    {
        _store[name] = (initialValue, behavior ?? new FixedBehavior(initialValue));
    }

    /// <summary>注册跨标签联动规则</summary>
    public void AddLink(SimLink link) => _links.Add(link);

    /// <summary>单步推进（由引擎定期调用，如每 100ms）</summary>
    public void Tick()
    {
        // Step 1: Evaluate all behaviors
        foreach (var kv in _store)
        {
            var (current, behavior) = kv.Value;
            var next = behavior.NextValue(current, _rng);
            _store[kv.Key] = (next, behavior);
        }

        // Step 2: Apply linkages
        foreach (var link in _links)
            link.Apply(_store);
    }

    public Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
    {
        var results = new TagValue[refs.Length];
        for (int i = 0; i < refs.Length; i++)
        {
            var rf = refs[i];

            if (rf.Length > 1 && rf.DataType == DataType.Raw)
            {
                // 合并块读：返回原始字节数组（模拟 HslCommunication ReadAsync 行为）
                // 每 2 字节为一个字，填充模拟值
                var blockBytes = new byte[rf.Length * 2];
                for (int j = 0; j < rf.Length; j++)
                {
                    // 用模拟值填充每个字（小端序）
                    short simVal = (short)(j * 10 + 1);
                    blockBytes[j * 2] = (byte)(simVal & 0xFF);
                    blockBytes[j * 2 + 1] = (byte)((simVal >> 8) & 0xFF);
                }
                results[i] = new TagValue(rf.TagId, rf.DataType, blockBytes, Quality.Good, DateTime.UtcNow);
            }
            else if (rf.Length > 1)
            {
                // 块读取：返回 Length 个模拟值组成的数组（非 Raw 类型兼容保留）
                var blockValues = new object[rf.Length];
                for (int j = 0; j < rf.Length; j++)
                {
                    var blockAddr = $"{rf.Address}.{j}";
                    if (_store.TryGetValue(blockAddr, out var entry))
                        blockValues[j] = entry.Value;
                    else
                        blockValues[j] = 0;
                }
                results[i] = new TagValue(rf.TagId, rf.DataType, blockValues, Quality.Good, DateTime.UtcNow);
            }
            else
            {
                if (_store.TryGetValue(rf.TagId, out var entry))
                    results[i] = new TagValue(rf.TagId, rf.DataType, entry.Value, Quality.Good, DateTime.UtcNow);
                else
                    results[i] = TagValue.Bad(rf.TagId);
            }
        }
        return Task.FromResult(results);
    }

    public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
    {
        if (_store.TryGetValue(address, out var entry))
        {
            _store[address] = (value, entry.Behavior);
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
    {
        int count = 0;
        for (int i = 0; i < refs.Length; i++)
        {
            if (WriteAsync(refs[i].Address, values[i], refs[i].DataType, ct).Result) count++;
        }
        return Task.FromResult(count);
    }
}

/// <summary>模拟行为基类</summary>
public abstract class SimBehavior
{
    public abstract object NextValue(object current, Random rng);
}

public sealed class FixedBehavior(object value) : SimBehavior
{
    public override object NextValue(object current, Random rng) => value;
}

public sealed class RandomWalkBehavior(double min, double max, double step) : SimBehavior
{
    public override object NextValue(object current, Random rng)
    {
        double v = Convert.ToDouble(current);
        v += (rng.NextDouble() - 0.5) * step * 2;
        return Math.Clamp(v, min, max);
    }
}

public sealed class IncrementBehavior(double step, double max) : SimBehavior
{
    public override object NextValue(object current, Random rng)
    {
        double v = Convert.ToDouble(current) + step;
        return v > max ? 0.0 : v;
    }
}

public sealed class ToggleBehavior(int periodTicks) : SimBehavior
{
    private int _tick;
    public override object NextValue(object current, Random rng)
    {
        _tick++;
        return _tick % periodTicks < periodTicks / 2 ? 1 : 0;
    }
}

public sealed class SineBehavior(double amplitude, double period, double offset) : SimBehavior
{
    private int _tick;
    public override object NextValue(object current, Random rng)
    {
        _tick++;
        return offset + amplitude * Math.Sin(2 * Math.PI * _tick / period);
    }
}

/// <summary>跨标签联动规则</summary>
public sealed class SimLink
{
    public string SourceTag { get; set; } = "";
    public Dictionary<string, object> Targets { get; set; } = new(); // targetTag→fixedValue
    public Func<object, Dictionary<string, object>>? Expression { get; set; }

    public void Apply(ConcurrentDictionary<string, (object Value, SimBehavior Behavior)> store)
    {
        if (!store.TryGetValue(SourceTag, out var src)) return;
        double sourceVal = Convert.ToDouble(src.Value);

        if (Expression != null)
        {
            foreach (var kv in Expression(src.Value))
            {
                if (store.TryGetValue(kv.Key, out var entry))
                    store[kv.Key] = (kv.Value, entry.Behavior);
            }
        }
        else
        {
            foreach (var target in Targets)
            {
                if (store.TryGetValue(target.Key, out var entry))
                    store[target.Key] = (target.Value, entry.Behavior);
            }
        }
    }
}
