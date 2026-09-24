using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 配置期负载估算测试：估算必须与运行时合并逻辑同源（直接对比 MergeTagRefs 结果），
/// 并对"超预算""地址无法合并""地址离散"给出可执行建议。
/// </summary>
public class ScanBudgetAdvisorTests
{
    private static DeviceConfig XinJe(string id = "D1") => new() { Id = id, PlcType = PlcType.XinJE };

    private static List<Tag> DenseTags(int count, string deviceId = "D1", ScanClass scan = ScanClass.Normal, int stride = 1)
    {
        var tags = new List<Tag>(count);
        for (int i = 0; i < count; i++)
        {
            var address = i * stride;
            tags.Add(new Tag
            {
                Name = $"D{address}",
                DeviceId = deviceId,
                Address = $"D{address}",
                DataType = DataType.Int16,
                Scan = scan
            });
        }
        return tags;
    }

    [Fact]
    public void ContinuousTags_ReuseRuntimeMergeLogic()
    {
        var tags = DenseTags(1000);
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 5);

        var item = Assert.Single(report.Items);

        // 与运行时合并结果直接对比：1000 个连续 Int16、字批上限 120 → 9 个块（8×120 + 40）
        var (expected, _, _) = PollEngine.MergeTagRefs(
            tags.Select(t => new TagRef(t.FullName, t.Address, t.DataType)).ToArray(),
            new MergeOptions(5, 120, 1920, 10000));

        Assert.Equal(expected.Count(r => r.Length > 1), item.BlockCount);
        Assert.Equal(9, item.BlockCount);
        Assert.Equal(9, item.EstimatedRequests); // 与真机实测的"请求/轮 = 9"一致
        Assert.False(item.OverBudget);
    }

    [Fact]
    public void SpacedTags_WithSmallGap_ReportsUnmergeable()
    {
        var tags = DenseTags(500, stride: 4); // 跳距 4 字，间隔设置 1 无法覆盖
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 1);

        var item = Assert.Single(report.Items);

        Assert.Equal(0, item.BlockCount);
        Assert.Equal(500, item.EstimatedRequests);
        Assert.Contains(item.Suggestions, s => s.Contains("地址整段间隔"));
    }

    [Fact]
    public void SpacedTags_WithEnoughGap_Merges()
    {
        var tags = DenseTags(500, stride: 4);
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 5);

        var item = Assert.Single(report.Items);

        Assert.True(item.BlockCount > 0);
        Assert.True(item.BlockCount < 20, $"跳距 4 字、批上限 120 字时应合并成少量块，实际 {item.BlockCount}");
    }

    [Fact]
    public void ManyTags_WithoutMerge_ReportsOverBudget_AndSuggestsSlowerScan()
    {
        // 1000 个 200ms 类变量且不合并：1000 × 0.17ms = 170ms > 200 × 0.7 = 140ms
        var tags = DenseTags(1000);
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 0);

        var item = Assert.Single(report.Items);

        Assert.True(item.OverBudget);
        Assert.Contains(item.Suggestions, s => s.Contains("Slow"));
        Assert.Contains("⚠ 超预算", report.ToSummaryText());
    }

    [Fact]
    public void FastScanClass_HasTighterBudget()
    {
        var tags = DenseTags(300, scan: ScanClass.Fast); // 300 × 0.17 = 51ms > 100 × 0.7 = 70ms? 否 → 不超
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 0);

        var item = Assert.Single(report.Items);

        Assert.Equal(70, item.BudgetMs, 3);
        Assert.False(item.OverBudget);

        // 600 个就会超（600 × 0.17 = 102ms > 70ms）
        var heavier = ScanBudgetAdvisor.Analyze(DenseTags(600, scan: ScanClass.Fast), new[] { XinJe() }, gapThreshold: 0);
        Assert.True(Assert.Single(heavier.Items).OverBudget);
    }

    [Fact]
    public void EventScanClass_HasNoPeriodBudget()
    {
        var tags = DenseTags(1000, scan: ScanClass.Event);
        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 0);

        var item = Assert.Single(report.Items);

        Assert.Equal(0, item.BudgetMs, 3);
        Assert.False(item.OverBudget); // 非周期采集，不做预算判定
    }

    [Fact]
    public void BitAreaTags_UseBitBatchLimit()
    {
        var tags = new List<Tag>();
        for (int i = 0; i < 2000; i++)
        {
            tags.Add(new Tag
            {
                Name = $"M{i}",
                DeviceId = "D1",
                Address = $"M{i}",
                DataType = DataType.Bool,
                Scan = ScanClass.Normal
            });
        }

        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe() }, gapThreshold: 5);
        var item = Assert.Single(report.Items);

        // 位区按位上限 1920 合并 → 2 个块（不是按 120 算成 17 个）
        Assert.Equal(2, item.BlockCount);
    }

    [Fact]
    public void UnknownDevice_IsExcludedFromProtocolBudget()
    {
        // 未在设备表中的绑定（本机内存/虚拟变量）不产生协议往返，不应计入预算
        var tags = DenseTags(100, deviceId: "Ghost");
        var report = ScanBudgetAdvisor.Analyze(tags, Array.Empty<DeviceConfig>(), gapThreshold: 5);

        Assert.Empty(report.Items);
        Assert.False(report.HasOverBudget);
    }

    [Fact]
    public void MultipleDevicesAndScanClasses_AreGroupedSeparately()
    {
        var tags = new List<Tag>();
        tags.AddRange(DenseTags(10, "D1", ScanClass.Fast));
        tags.AddRange(DenseTags(10, "D1", ScanClass.Slow));
        var d2 = DenseTags(10, "D2", ScanClass.Normal);
        foreach (var t in d2)
        {
            t.Name = "X" + t.Name;
            t.Address = t.Address.Replace("D", "D"); // 保持 D 区地址
            t.DeviceId = "D2";
        }
        tags.AddRange(d2);

        var report = ScanBudgetAdvisor.Analyze(tags, new[] { XinJe("D1"), XinJe("D2") }, gapThreshold: 5);

        Assert.Equal(3, report.Items.Count);
        Assert.Equal(new[] { "D1" }, report.Items.Where(i => i.Scan == ScanClass.Fast).Select(i => i.DeviceId));
    }

    [Fact]
    public void ForProject_UsesRuntimeMergeGap()
    {
        var project = new Project { Name = "P1" };
        project.Runtime.AddressMergeGap = 0; // 关闭合并
        project.Devices.Add(XinJe("D1"));
        foreach (var tag in DenseTags(1000))
            project.TagGroups.Add(new TagGroup { Name = "G", Tags = { tag } });

        var report = ScanBudgetAdvisor.ForProject(project);

        Assert.True(report.HasOverBudget); // 关闭合并后 1000 变量必然超 200ms 预算
        Assert.Equal(1000, Assert.Single(report.Items).EstimatedRequests);
    }
}
