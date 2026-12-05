using Hmi.Core;

namespace Hmi.Engine;

/// <summary>单个（设备 × 扫描类）的负载估算结果</summary>
public sealed record ScanBudgetItem(
    string DeviceId,
    ScanClass Scan,
    int TagCount,
    int BlockCount,
    int SingleCount,
    double EstimatedMs,
    double BudgetMs,
    bool OverBudget,
    IReadOnlyList<string> Suggestions)
{
    /// <summary>预估每轮协议往返数（块读 1 次 + 逐条读各 1 次）</summary>
    public int EstimatedRequests => BlockCount + SingleCount;
}

/// <summary>负载估算汇总（供 Studio 日志与提示展示）</summary>
public sealed record ScanBudgetReport(IReadOnlyList<ScanBudgetItem> Items)
{
    public bool HasOverBudget => Items.Any(i => i.OverBudget);

    public IEnumerable<ScanBudgetItem> OverBudgetItems => Items.Where(i => i.OverBudget);

    /// <summary>一行一条的摘要文本（设备 / 扫描类 / 变量数 / 预估往返与耗时 / 建议）</summary>
    public string ToSummaryText()
    {
        if (Items.Count == 0)
            return "（无变量）";

        return string.Join(Environment.NewLine, Items.Select(i =>
            $"{i.DeviceId} [{i.Scan}] 变量 {i.TagCount}：块 {i.BlockCount} + 单点 {i.SingleCount} " +
            $"→ 预估 {i.EstimatedRequests} 次往返 / {i.EstimatedMs:F0} ms（预算 {i.BudgetMs:F0} ms）" +
            (i.OverBudget ? "  ⚠ 超预算" : "")));
    }
}

/// <summary>
/// 扫描类负载估算（配置期，仅提示、不改变运行时行为）。
/// <para>
/// 关键设计：<b>块数直接复用 <see cref="PollEngine.MergeTagRefs"/></b> 计算，与运行时合并逻辑同一份实现，
/// 避免"估算一套、运行另一套"的漂移；协议上限来自 <see cref="PlcProtocolLimits"/>（与驱动同一份）。
/// </para>
/// <para>
/// 单次往返耗时默认取真机实测值（127.0.0.1:502 信捷内部协议：1000 变量逐条读 165 ms → 0.17 ms/请求；
/// 块读约 0.45 ms/块），可在调用处覆盖（例如用设备对话框里的实测值）。
/// </para>
/// </summary>
public static class ScanBudgetAdvisor
{
    /// <summary>单次逐条读耗时（ms），实测基线</summary>
    public const double DefaultRequestMs = 0.17;

    /// <summary>单次块读耗时（ms），实测基线</summary>
    public const double DefaultBlockMs = 0.45;

    /// <summary>预算安全系数：预估耗时超过"周期 × 该系数"即视为超预算（留调度与发布余量）</summary>
    public const double BudgetSafetyFactor = 0.7;

    /// <summary>按工程估算（合并间隔取运行时设置 <c>RuntimeSettings.AddressMergeGap</c>）</summary>
    public static ScanBudgetReport ForProject(
        Project project,
        double requestMs = DefaultRequestMs,
        double blockMs = DefaultBlockMs)
        => Analyze(project.AllTags, project.Devices, project.Runtime.AddressMergeGap, requestMs, blockMs);

    public static ScanBudgetReport Analyze(
        IEnumerable<Tag> tags,
        IEnumerable<DeviceConfig> devices,
        int gapThreshold,
        double requestMs = DefaultRequestMs,
        double blockMs = DefaultBlockMs)
    {
        // 单台设备的协议配置错误不应阻断整份负载提示：连接时 HmiPlcFactory 会给出带设备 ID 的
        // 明确异常，这里只跳过该设备的估算条目。
        var capabilities = new Dictionary<string, DriverCapabilities>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            try
            {
                capabilities[device.Id] = PlcProtocolLimits.ForDevice(device);
            }
            catch (InvalidOperationException)
            {
                // 配置期静默跳过，错误留给实际建立连接时暴露。
            }
        }

        var items = new List<ScanBudgetItem>();

        foreach (var group in tags.GroupBy(t => (t.DeviceId, t.Scan)))
        {
            // 未在设备表中的绑定（本机内存 ModbusPro / 虚拟变量）读写是内存访问，不产生协议往返，
            // 纳入预算会得出虚高的警告，故整组跳过。
            if (!capabilities.TryGetValue(group.Key.DeviceId, out var caps))
                continue;

            var groupTags = group.ToList();
            var refs = groupTags.Select(t => new TagRef(t.FullName, t.Address, t.DataType)).ToArray();

            var merged = caps.SupportsBlockRead
                ? PollEngine.MergeTagRefs(
                    refs,
                    new MergeOptions(gapThreshold, caps.EffectiveMaxBlockWords, caps.EffectiveMaxBlockBits, caps.AddressBlockBoundary)).Merged
                : refs.Select(r => r with { Length = 1 }).ToList();

            int blocks = merged.Count(r => r.Length > 1);
            int singles = merged.Count - blocks;
            double estimatedMs = blocks * blockMs + singles * requestMs;

            int periodMs = PollEngine.ScanClassToMs(group.Key.Scan);
            double budgetMs = periodMs * BudgetSafetyFactor;
            bool overBudget = periodMs > 0 && estimatedMs > budgetMs;

            items.Add(new ScanBudgetItem(
                group.Key.DeviceId,
                group.Key.Scan,
                groupTags.Count,
                blocks,
                singles,
                estimatedMs,
                budgetMs,
                overBudget,
                BuildSuggestions(overBudget, blocks, singles, refs.Length, gapThreshold, group.Key.Scan, estimatedMs, periodMs)));
        }

        return new ScanBudgetReport(items.OrderByDescending(i => i.EstimatedMs).ThenBy(i => i.DeviceId).ToList());
    }

    private static IReadOnlyList<string> BuildSuggestions(
        bool overBudget, int blocks, int singles, int tagCount, int gapThreshold,
        ScanClass scan, double estimatedMs, int periodMs)
    {
        var suggestions = new List<string>();

        if (overBudget)
        {
            var slower = scan switch
            {
                ScanClass.Fast => "Normal",
                ScanClass.Normal => "Slow",
                _ => null
            };

            if (slower == null)
            {
                suggestions.Add(
                    $"预估 {estimatedMs:F0} ms/轮 已超 {periodMs} ms 周期（预算 {periodMs * BudgetSafetyFactor:F0} ms）：" +
                    "已无可降的扫描类，需拆分到多台设备或减少变量");
            }
            else
            {
                var movable = (int)Math.Ceiling((1 - periodMs * BudgetSafetyFactor / estimatedMs) * 100);
                suggestions.Add(
                    $"预估 {estimatedMs:F0} ms/轮 超 {periodMs} ms 周期（预算 {periodMs * BudgetSafetyFactor:F0} ms）：" +
                    $"建议把约 {Math.Clamp(movable, 1, 99)}% 的变量改到 {slower} 扫描类，或按地址连续性启用合并");
            }
        }

        if (blocks == 0 && tagCount >= 10)
        {
            suggestions.Add(
                $"地址完全无法合并（当前\"地址整段间隔\"={gapThreshold}）：每轮需 {tagCount} 次往返，" +
                "若地址跳距更大请调大该设置");
        }
        else if (blocks > 0 && singles > tagCount / 2)
        {
            suggestions.Add($"{singles} 个变量落在离散地址上未能并入块，可检查地址表连续性");
        }

        if (suggestions.Count == 0)
            suggestions.Add("负载在预算内");

        return suggestions;
    }
}
