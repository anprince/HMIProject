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
/// 断言取宽松上限（约名义值的 10 倍），只用于拦住"数量级回退"；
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

        _output.WriteLine(
            $"5000 变量基线：首轮填充 {firstCycle.ElapsedMilliseconds} ms；" +
            $"{cyclesDone} 轮 / {sw.ElapsedMilliseconds} ms → 每轮 {perCycleMs:F1} ms，" +
            $"吞吐 {pointsPerSecond:F0} 点/秒；TagCache.Snapshot() {snapshotMs:F1} ms；托管内存 {memoryMb:F0} MB");

        Assert.True(cyclesDone >= Cycles, $"60s 内只跑完 {cyclesDone} 轮（200ms 周期，期望 ≥{Cycles}）");
        Assert.True(sw.ElapsedMilliseconds < 20_000,
            $"5000 变量 {cyclesDone} 轮耗时 {sw.ElapsedMilliseconds} ms，超过 20s 阈值（名义值约 {Cycles * 200} ms）");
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
