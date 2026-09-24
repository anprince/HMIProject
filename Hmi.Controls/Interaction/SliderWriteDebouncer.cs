namespace Hmi.Controls;

/// <summary>
/// 滑块写入防抖暂存区：拖动过程中的每次 ValueChanged 先暂存，防抖窗口结束后一次性下发 PLC。
/// <para>
/// 按变量名（BindingKey）分别暂存——若只保留「最后一个待写入项」这一个槽位，
/// 两个滑块在同一个防抖窗口内先后变化时，前一个滑块的写入会被覆盖丢失。
/// </para>
/// </summary>
public sealed class SliderWriteDebouncer
{
    /// <summary>一条待下发的滑块写入</summary>
    public readonly record struct PendingWrite(string BindingKey, SliderWidget Widget, double Value);

    private readonly Dictionary<string, PendingWrite> _pending = new(StringComparer.Ordinal);

    /// <summary>是否存在待下发的写入</summary>
    public bool HasPending
    {
        get { lock (_pending) return _pending.Count > 0; }
    }

    /// <summary>暂存一次滑块写入（同一变量只保留最新值）</summary>
    public void Stage(string bindingKey, SliderWidget widget, double value)
    {
        lock (_pending)
            _pending[bindingKey] = new PendingWrite(bindingKey, widget, value);
    }

    /// <summary>取出并清空全部待下发写入</summary>
    public IReadOnlyList<PendingWrite> TakeAll()
    {
        lock (_pending)
        {
            if (_pending.Count == 0) return Array.Empty<PendingWrite>();
            var all = _pending.Values.ToArray();
            _pending.Clear();
            return all;
        }
    }
}
