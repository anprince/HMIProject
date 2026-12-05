using Hmi.Core;

namespace Hmi.Engine;

/// <summary>
/// 把控件配置的「直接地址偏移 + 索引变量」解析成运行时生效地址，写回控件的
/// <see cref="IHasDataBinding.SetResolvedDirectAddress"/>。
/// </summary>
/// <remarks>
/// 刻意不依赖 WPF / 控件具体类型：只吃 <see cref="IHasDataBinding"/> 与三个委托，
/// 因此 Runtime 与单测可以共用同一份解析逻辑（偏移算错一个元素就会读写到别的寄存器，
/// 这条链路必须有测试守着）。
/// <para>
/// 索引值的取用口径：质量非 <see cref="Quality.Good"/>、变量表里找不到、解析失败 →
/// **沿用该控件上次的有效索引**（首次为 0）。否则一次通讯抖动就会把整屏控件弹回数组首元素，
/// 现场表现为"画面自己跳回第一页"。
/// </para>
/// </remarks>
public sealed class AddressOffsetResolver
{
    private readonly Func<string, string?> _resolveCacheKey;
    private readonly Func<string, TagValue> _readValue;
    private readonly Func<Widget, PlcType?> _resolvePlcType;

    /// <summary>控件 Id → 上次有效索引值（保持住，避免质量抖动导致地址跳动）。</summary>
    private readonly Dictionary<string, int> _lastIndexByWidget = new(StringComparer.Ordinal);

    /// <summary>索引值的合理范围：防止异常大值把地址算到 PLC 量程外。</summary>
    public const int MaxIndexMagnitude = 100_000;

    /// <param name="resolveCacheKey">用户填的变量名 → 运行时缓存键（变量全名）；找不到返回 null</param>
    /// <param name="readValue">按缓存键读当前值</param>
    /// <param name="resolvePlcType">控件目标设备的协议类型（决定西门子字节寻址等步长口径）</param>
    public AddressOffsetResolver(
        Func<string, string?> resolveCacheKey,
        Func<string, TagValue> readValue,
        Func<Widget, PlcType?> resolvePlcType)
    {
        _resolveCacheKey = resolveCacheKey;
        _readValue = readValue;
        _resolvePlcType = resolvePlcType;
    }

    /// <summary>
    /// 解析单个控件的生效地址。返回生效地址是否发生变化（调用方据此决定要不要重建扫描组）。
    /// </summary>
    /// <param name="widget">目标控件（非数据绑定控件直接返回 false）</param>
    /// <param name="error">地址不可偏移时的原因；成功为 null</param>
    public bool Apply(Widget widget, out string? error)
    {
        error = null;
        if (widget is not IHasDataBinding binding) return false;

        // 变量模式 / 未配置偏移：清掉解析结果，回到基地址（也覆盖"用户删掉了偏移"的场景）
        if (binding.DataSource != DataSourceType.DirectAddress ||
            (binding.DirectAddressOffset == 0 && string.IsNullOrEmpty(binding.DirectAddressOffsetTag)))
        {
            return ClearResolved(widget, binding);
        }

        var baseAddress = binding.DirectAddress;
        if (string.IsNullOrEmpty(baseAddress)) return ClearResolved(widget, binding);

        var index = string.IsNullOrEmpty(binding.DirectAddressOffsetTag)
            ? 0
            : ReadIndex(widget, binding.DirectAddressOffsetTag);

        var shift = (long)binding.DirectAddressOffset + index;
        // 极端配置（手改 JSON / 索引异常大）不该算出天文地址：夹到可用范围再换算
        shift = Math.Clamp(shift, -MaxIndexMagnitude * 2, MaxIndexMagnitude * 2);

        var type = binding.DirectDataType ?? AddressParser.DefaultDataType(baseAddress);
        if (!PlcAddressOffset.TryApply(baseAddress, (int)shift, type, _resolvePlcType(widget),
                out var resolved, out error))
        {
            // 解析失败：退回基地址（至少读得到值），错误交给调用方去重后提示
            return ClearResolved(widget, binding);
        }

        var changed = !string.Equals(binding.EffectiveDirectAddress, resolved, StringComparison.Ordinal);
        binding.SetResolvedDirectAddress(resolved);
        return changed;
    }

    /// <summary>清空解析结果；返回是否真的从"已偏移"退回"基地址"。</summary>
    private bool ClearResolved(Widget widget, IHasDataBinding binding)
    {
        var wasResolved = !string.Equals(binding.EffectiveDirectAddress, binding.DirectAddress, StringComparison.Ordinal);
        binding.SetResolvedDirectAddress(null);
        _lastIndexByWidget.Remove(widget.Id);
        return wasResolved;
    }

    /// <summary>读索引变量；不可用时沿用上次有效值（首次 0）。</summary>
    private int ReadIndex(Widget widget, string typedTagName)
    {
        if (_lastIndexByWidget.TryGetValue(widget.Id, out var last) is false) last = 0;

        var key = _resolveCacheKey(typedTagName);
        if (string.IsNullOrEmpty(key)) return last;

        var value = _readValue(key);
        if (value.Quality != Quality.Good) return last;

        var index = RawValue.ToInt(value.Raw);
        index = Math.Clamp(index, -MaxIndexMagnitude, MaxIndexMagnitude);
        _lastIndexByWidget[widget.Id] = index;
        return index;
    }
}
