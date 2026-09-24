using System.Collections.Concurrent;

namespace Hmi.Core;

/// <summary>
/// 事件日志内存缓冲——运行时实时收集事件日志并支持订阅刷新。
/// 纯内存、零依赖，供 EventDisplayWidget 等 UI 消费；不替代 IDataRecordRepository 的持久化落库。
/// </summary>
public sealed class EventLogBuffer
{
    private readonly ConcurrentQueue<EventLogEntry> _entries = new();
    private readonly int _capacity;
    private long _version;

    /// <summary>新事件入队时触发（UI 层可订阅以刷新列表）</summary>
    public event Action<EventLogEntry>? EntryAdded;

    /// <summary>
    /// 内容版本号：每次入队/清空自增。消费端（如 200ms 刷新的 EventDisplayWidget）
    /// 先用它判断"缓冲有没有变过"，没变就连 Snapshot() 都不必调用。
    /// </summary>
    public long Version => Volatile.Read(ref _version);

    /// <param name="capacity">内存保留的最大条数（超出后丢弃最旧），默认 200</param>
    public EventLogBuffer(int capacity = 200)
    {
        _capacity = capacity > 0 ? capacity : 200;
    }

    /// <summary>入队一条事件；超过容量时丢弃最旧；触发 EntryAdded 通知订阅方</summary>
    public void Add(EventLogEntry entry)
    {
        if (entry == null) return;
        _entries.Enqueue(entry);
        while (_entries.Count > _capacity && _entries.TryDequeue(out _)) { }
        Interlocked.Increment(ref _version);
        EntryAdded?.Invoke(entry);
    }

    /// <summary>返回当前缓冲快照（最近的在队尾），线程安全</summary>
    public IReadOnlyList<EventLogEntry> Snapshot() => _entries.ToList();

    /// <summary>清空缓冲</summary>
    public void Clear()
    {
        _entries.Clear();
        Interlocked.Increment(ref _version);
    }

    /// <summary>当前缓冲条数</summary>
    public int Count => _entries.Count;
}
