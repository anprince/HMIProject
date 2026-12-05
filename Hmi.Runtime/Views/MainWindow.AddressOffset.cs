using System;
using System.Collections.Generic;
using System.Linq;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Runtime.Views;

/// <summary>
/// 「直接地址 + 地址偏移」的运行时接线：把每个可见控件的固定偏移 + 索引变量解析成实际 PLC 地址，
/// 地址集合变化时重建扫描组。
/// </summary>
/// <remarks>
/// 为什么必须统一在这里解析：控件的 <c>GetBindingKey()</c>、虚拟 Tag 名、写入地址三者
/// 必须来自同一个值（<see cref="IHasDataBinding.EffectiveDirectAddress"/>）。
/// 任何一处用基地址，就会出现"显示对了但写到别的寄存器"或"控件永远读不到值"。
/// </remarks>
public partial class MainWindow
{
    /// <summary>索引变化到扫描组重建之间的最小间隔：避免索引抖动时每帧重建一次扫描组。</summary>
    private static readonly TimeSpan OffsetRebuildMinInterval = TimeSpan.FromMilliseconds(300);

    /// <summary>索引抖动告警的最小间隔（持续抖动只提示一次）。</summary>
    private static readonly TimeSpan OffsetChurnWarnInterval = TimeSpan.FromSeconds(5);

    private AddressOffsetResolver? _addressOffsetResolver;

    /// <summary>已提示过的偏移错误（widgetId|error）——解析失败每个控件只记一次，避免刷日志。</summary>
    private readonly HashSet<string> _offsetErrorsReported = new(StringComparer.Ordinal);

    private DateTime _lastOffsetRebuildUtc = DateTime.MinValue;
    private bool _offsetRebuildPending;

    private DateTime _offsetChurnWindowStartUtc = DateTime.MinValue;
    private int _offsetChangesInWindow;
    private DateTime _lastOffsetChurnWarnUtc = DateTime.MinValue;

    /// <summary>工程加载/卸载时重置解析状态（上次索引值只对旧工程有意义）。</summary>
    private void ResetAddressOffsetState()
    {
        _addressOffsetResolver = null;
        _offsetErrorsReported.Clear();
        _offsetRebuildPending = false;
        _offsetChangesInWindow = 0;
        _offsetChurnWindowStartUtc = DateTime.MinValue;
        _lastOffsetChurnWarnUtc = DateTime.MinValue;
        _lastOffsetRebuildUtc = DateTime.MinValue;
    }

    private AddressOffsetResolver EnsureAddressOffsetResolver()
        => _addressOffsetResolver ??= new AddressOffsetResolver(
            ResolveCacheKey,
            key => _cache.Get(key),
            ResolvePlcTypeForWidget);

    /// <summary>当前可见画面（主画面 + Bottom/Middle/Top + 打开中的弹窗）的全部控件，含组容器子控件。</summary>
    private List<Widget> CollectVisibleWidgets() => Screen.EnumerateWidgets(VisibleScreens()).ToList();

    /// <summary>
    /// 控件目标设备的协议类型（决定西门子字节寻址等步长口径）。
    /// 与 <see cref="ResolveDeviceId(DataBoundWidget)"/> 的口径一致：显式设备优先，否则工程首个设备。
    /// </summary>
    private PlcType? ResolvePlcTypeForWidget(Widget widget)
    {
        if (widget is not IHasDataBinding binding) return null;

        var deviceId = binding.DirectDeviceId;
        if (string.IsNullOrEmpty(deviceId))
            deviceId = _project?.Devices.FirstOrDefault()?.Id;
        if (string.IsNullOrEmpty(deviceId)) return null;

        return _project?.Devices.FirstOrDefault(d => d.Id == deviceId)?.PlcType;
    }

    /// <summary>
    /// 重新解析可见控件的地址偏移。
    /// </summary>
    /// <param name="rebuildIfChanged">
    /// true：地址变化且超过节流间隔时重建扫描组（UI 定时器路径）；
    /// false：只解析不重建（由调用方自己重建，如 <c>RebuildPolling</c>）。
    /// </param>
    private void SyncAddressOffsets(bool rebuildIfChanged = true)
    {
        if (_project == null) return;

        var resolver = EnsureAddressOffsetResolver();
        var changed = false;

        foreach (var widget in CollectVisibleWidgets())
        {
            if (widget is not IHasDataBinding) continue;

            if (resolver.Apply(widget, out var error))
                changed = true;

            ReportOffsetError(widget, error);
        }

        if (changed)
        {
            _offsetRebuildPending = true;
            TrackOffsetChurn();
        }

        // 注意：节流导致的"本次不重建"必须保留 pending —— 下一秒 tick 通常已经没有变化，
        // 若把 pending 判断挂在 changed 分支里，这次地址切换就永远等不到扫描组重建
        // （现象：控件停在 Bad/空值，直到索引再次变化）。
        if (!rebuildIfChanged || !_offsetRebuildPending) return;

        var now = DateTime.UtcNow;
        if (now - _lastOffsetRebuildUtc < OffsetRebuildMinInterval) return;

        _offsetRebuildPending = false;
        _lastOffsetRebuildUtc = now;
        RebuildPollingCore();
    }

    /// <summary>
    /// 写入前刷新目标控件的偏移解析，返回应写入的 PLC 地址（非直接地址模式返回 null）。
    /// </summary>
    /// <remarks>
    /// 索引可能在两次 UI 定时器之间变化，直接用上次解析的地址会把值写到旧地址。
    /// 这里的变化不立即重建扫描组（写路径在 UI 线程），只挂起重建标记，由下一次 tick 完成。
    /// </remarks>
    private string? EffectiveDirectAddressFor(Widget widget)
    {
        if (widget is not IHasDataBinding binding || binding.DataSource != DataSourceType.DirectAddress)
            return null;

        if (_project != null)
        {
            var resolver = EnsureAddressOffsetResolver();
            if (resolver.Apply(widget, out var error))
                _offsetRebuildPending = true;
            ReportOffsetError(widget, error);
        }

        return binding.EffectiveDirectAddress;
    }

    /// <summary>偏移解析失败提示：同一控件的同一条错误只记一次。</summary>
    private void ReportOffsetError(Widget widget, string? error)
    {
        if (string.IsNullOrEmpty(error)) return;
        if (!_offsetErrorsReported.Add($"{widget.Id}|{error}")) return;

        var name = string.IsNullOrEmpty(widget.Name) ? widget.GetType().Name : widget.Name;
        Logger.Warn("[Offset] 控件 {Widget}（{Id}）地址偏移不可用：{Error}；已退回基地址，请检查该控件的直接地址/数据类型/偏移配置",
            name, widget.Id, error);
    }

    /// <summary>
    /// 索引短时间内反复变化时提示一次：现场最常见的误用是绑了一个每周期都在变的计数变量，
    /// 结果扫描组被反复重建、画面闪烁。
    /// </summary>
    private void TrackOffsetChurn()
    {
        var now = DateTime.UtcNow;
        if ((now - _offsetChurnWindowStartUtc).TotalSeconds >= 1)
        {
            if (_offsetChangesInWindow > 2 && now - _lastOffsetChurnWarnUtc >= OffsetChurnWarnInterval)
            {
                _lastOffsetChurnWarnUtc = now;
                Logger.Warn("[Offset] 索引变量在 1 秒内变化 {Count} 次，扫描组重建已按 {Interval}ms 节流；" +
                            "若索引每个扫描周期都在变，应改用固定偏移或让索引只在切换工位时变化",
                    _offsetChangesInWindow, OffsetRebuildMinInterval.TotalMilliseconds);
            }
            _offsetChurnWindowStartUtc = now;
            _offsetChangesInWindow = 0;
        }
        _offsetChangesInWindow++;
    }
}
