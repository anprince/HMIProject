using System;
using System.Linq;
using System.Threading.Tasks;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// P0 资源安全回归测试：
/// 1) 无人读取的订阅通道必须有界 —— 否则未启动/已停滞的消费者会让运行端内存无上限增长；
/// 2) TrendBuffer 不得在构造期订阅引擎 —— 未 Start 就不该占用通道（否则通道无人读取同样堆积）；
/// 3) 写入失败回滚所需的抑制解除原语。
/// </summary>
public class P0_ResourceSafetyTests
{
    private static async Task<(PollEngine Engine, TagCache Cache)> BuildEngineAsync(
        int periodMs = 20, int capacity = 64, int initialValue = 1)
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("T1", initialValue, new FixedBehavior(initialValue));

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache) { MergeGap = 0, ConsumerChannelCapacity = capacity };
        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1",
                PeriodMs = periodMs,
                RefList = { new TagRef("T1", "D0", DataType.Int16) }
            }
        });
        return (engine, cache);
    }

    [Fact]
    public async Task PollEngine_UnreadSubscriberChannel_StaysBounded()
    {
        var (engine, _) = await BuildEngineAsync(capacity: 4);
        var reader = engine.Subscribe(); // 订阅方永不读取：模拟未启动 / 已停滞的消费者
        engine.Start();

        // 等通道被填满，再多跑若干轮，验证积压量不会继续增长
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (reader.Count < 4 && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        await Task.Delay(200); // 20ms 周期，此时至少又产生了 ~10 条更新

        var pending = reader.Count;
        engine.Stop();

        Assert.True(pending <= 4, $"未读通道应保持有界（容量 4），实际积压 {pending} 条");
    }

    [Fact]
    public async Task PollEngine_MainReader_StillReceivesUpdates()
    {
        // 主通道改为按需创建后，正常消费者（先取 Reader 再 Start）必须照常收到更新
        var (engine, _) = await BuildEngineAsync();
        var reader = engine.Reader;
        engine.Start();

        var readTask = reader.ReadAsync().AsTask();
        var completed = await Task.WhenAny(readTask, Task.Delay(5000));
        engine.Stop();

        Assert.True(completed == readTask, "主通道读取超时（5s）");
    }

    [Fact]
    public async Task TrendBuffer_NotStarted_DoesNotConsumeEngineUpdates()
    {
        var (engine, _) = await BuildEngineAsync();
        var trend = new TrendBuffer(engine, capacity: 16); // 构造期不得订阅引擎

        engine.Start();
        await Task.Delay(300); // 引擎已轮询多轮

        Assert.Empty(trend.Snapshot());

        // Start 后才订阅并开始消费
        trend.Configure(new[] { "T1" });
        trend.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !trend.Snapshot().Any())
            await Task.Delay(20);

        var tracked = trend.Snapshot().ToList();
        trend.Stop();
        engine.Stop();

        Assert.NotEmpty(tracked);
    }

    [Fact]
    public async Task TagCache_ClearSuppress_LetsPollRestoreRealValue()
    {
        var (engine, cache) = await BuildEngineAsync(initialValue: 0);
        engine.Start();

        // 模拟操作员写入：乐观值 1 + 长抑制窗口
        cache.SetWithSuppress("T1", 1, TimeSpan.FromMinutes(5));
        Assert.Equal(1, Convert.ToInt32(cache.Get("T1").Raw));

        // 模拟写入失败回滚：立即解除抑制，让下一次轮询把 PLC 真实值读回
        cache.ClearSuppress("T1");

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Convert.ToInt32(cache.Get("T1").Raw) != 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        var restored = Convert.ToInt32(cache.Get("T1").Raw);
        engine.Stop();

        Assert.Equal(0, restored);
    }
}
