using System.Diagnostics;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Xunit;
using Xunit.Abstractions;

namespace Hmi.Tests;

/// <summary>
/// 性能基线（M4-1，此前从未做）：5000 变量下的轮询吞吐、首轮填充耗时与托管内存。
/// <para>
/// 断言口径：轮次耗时上限取名义值（200ms/轮）的 3 倍，快照耗时上限取刷新周期的 1/4，
/// 内存上限取 10 轮内的增量——三条都必须参与断言，只打印不断言的指标等于没有基线。
/// 实测数值通过测试输出打印，基线数值见 `技术方案_HMI监控软件.md` §14。
/// </para>
/// </summary>
[Trait("Category", "Performance")]
public class PerformanceBaselineTests
{
    private const int TagCount = 5_000;
    private const int Cycles = 10;

    private readonly ITestOutputHelper _output;

    public PerformanceBaselineTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Baseline_5000Tags_ScanCycleThroughput()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();

        var tags = new List<Tag>(TagCount + 1);
        for (int i = 0; i < TagCount; i++)
        {
            var name = $"T{i}";
            sim.Register(name, 1.0, new FixedBehavior(1.0));
            tags.Add(new Tag
            {
                Name = name,
                DeviceId = "Sim1",
                Address = $"D{i}",
                DataType = DataType.Int16,
                Scan = ScanClass.Normal
            });
        }

        // 哨兵变量：与其余变量同组，每轮恰好发布一次，用于精确数"跑完几轮"
        sim.Register("Sentinel", 1.0, new FixedBehavior(1.0));
        tags.Add(new Tag
        {
            Name = "Sentinel",
            DeviceId = "Sim1",
            Address = "D99999",
            DataType = DataType.Int16,
            Scan = ScanClass.Normal
        });

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache) { MergeGap = 0, ConsumerChannelCapacity = 8192 };
        var reader = engine.Subscribe();
        engine.Configure(PollEngine.BuildScanGroups(tags));

        // 首轮填充耗时（含 JIT / 首次分配）
        var firstCycle = Stopwatch.StartNew();
        engine.Start();
        var fillDeadline = DateTime.UtcNow.AddSeconds(30);
        while (cache.Snapshot().Count < TagCount + 1 && DateTime.UtcNow < fillDeadline)
            await Task.Delay(5);
        firstCycle.Stop();

        var filled = cache.Snapshot().Count;
        Assert.True(filled >= TagCount + 1, $"首轮 30s 内只填充了 {filled} 个变量（期望 {TagCount + 1}）");

        // 内存基线：强制回收后取一次，用于算稳态循环的内存增量（泄漏检测）
        var memoryBeforeMb = GC.GetTotalMemory(forceFullCollection: true) / 1024d / 1024d;

        // 稳态吞吐：按哨兵发布次数数轮次（消费路径与报警/趋势服务一致）
        var sw = Stopwatch.StartNew();
        int cyclesDone = 0;
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (cyclesDone < Cycles && DateTime.UtcNow < deadline)
        {
            var update = await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
            if (update.TagId == "Sentinel")
                cyclesDone++;
        }
        sw.Stop();

        var memoryMb = GC.GetTotalMemory(false) / 1024d / 1024d;
        var snapshotMs = MeasureSnapshot(cache);
        engine.Stop();

        var perCycleMs = sw.Elapsed.TotalMilliseconds / Math.Max(cyclesDone, 1);
        var pointsPerSecond = cyclesDone * (TagCount + 1) / Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        var memoryGrowthMb = GC.GetTotalMemory(forceFullCollection: true) / 1024d / 1024d - memoryBeforeMb;

        _output.WriteLine(
            $"5000 变量基线：首轮填充 {firstCycle.ElapsedMilliseconds} ms；" +
            $"{cyclesDone} 轮 / {sw.ElapsedMilliseconds} ms → 每轮 {perCycleMs:F1} ms，" +
            $"吞吐 {pointsPerSecond:F0} 点/秒；TagCache.Snapshot() {snapshotMs:F1} ms；" +
            $"托管内存 {memoryMb:F0} MB（10 轮增量 {memoryGrowthMb:F1} MB）");

        Assert.True(cyclesDone >= Cycles, $"60s 内只跑完 {cyclesDone} 轮（200ms 周期，期望 ≥{Cycles}）");

        // 每轮 ≤ 3 倍名义周期：200ms 周期的 10 轮名义耗时 2s，慢到 6s 就是明确的性能回退
        Assert.True(perCycleMs < 600,
            $"5000 变量每轮耗时 {perCycleMs:F1} ms，超过 3 倍名义周期（200ms）");

        // 全量快照必须在刷新周期（200ms）内轻松完成，否则运行端刷新会被快照本身拖住
        Assert.True(snapshotMs < 50,
            $"TagCache.Snapshot() 单次 {snapshotMs:F1} ms，超过 50ms（200ms 刷新周期的 1/4）");

        // 稳态循环不该有量级级别的内存增长（正常实现每轮只更新既有对象）
        Assert.True(memoryGrowthMb < 256,
            $"{cyclesDone} 轮后托管内存增长 {memoryGrowthMb:F0} MB，疑似每轮泄漏");
    }

    /// <summary>量一次 200ms 刷新周期里的全量快照开销（5000 变量 × 每秒 5 次）</summary>
    private static double MeasureSnapshot(TagCache cache)
    {
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++)
            _ = cache.Snapshot();
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds / 5;
    }
}
