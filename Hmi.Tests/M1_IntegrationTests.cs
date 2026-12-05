using System.Threading.Channels;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Storage;

namespace Hmi.Tests;

public class M1_IntegrationTests
{
    [Fact]
    public async Task M1_FullPipeline_ProjectToEngine()
    {
        var project = new Project
        {
            Name = "IntegrationTest",
            Devices = { new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp } },
            TagGroups =
            {
                new TagGroup
                {
                    Name = "默认分组",
                    Tags =
                    {
                        new Tag { Name = "Temp", DeviceId = "PLC1", Address = "D0", DataType = DataType.Double },
                        new Tag { Name = "Speed", DeviceId = "PLC1", Address = "D2", DataType = DataType.Double }
                    }
                }
            }
        };

        var storage = new ProjectService();
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        await storage.SaveAsync(project, dir);
        var loaded = await storage.LoadAsync(dir);
        Assert.Equal("IntegrationTest", loaded.Name);

        var sim = new SimDriver("PLC1");
        await sim.ConnectAsync();
        sim.Register("Temp", 42.5);
        sim.Register("Speed", 100.0);

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache);
        engine.MergeGap = 0; // 测试中禁用地址合并，确保 SimDriver 按 TagId 独立查找
        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "PLC1", PeriodMs = 50,
                RefList =
                {
                    new TagRef("Temp", "D0", DataType.Double),
                    new TagRef("Speed", "D2", DataType.Double)
                }
            }
        });
        engine.Start();
        await Task.Delay(150);
        engine.Stop();

        Assert.Equal(42.5, cache.Get("Temp").Raw);
        Assert.Equal(100.0, cache.Get("Speed").Raw);

        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public async Task Channel_Pipeline_DeliversBatchUpdates()
    {
        // 管道的消费者侧：Channel → AlarmEvaluator/TrendBuffer（每个消费者独立 Channel，与 Subscribe() 同构）。
        // 发布侧（PollEngine → Channel）由 E2E_FullPipeline_AlarmAndTrend 覆盖，这里不再重复。
        var alarmChannel = Channel.CreateUnbounded<BatchUpdate>();
        var trendChannel = Channel.CreateUnbounded<BatchUpdate>();

        var defs = new[] { new AlarmDef { Id = "A1", TagName = "T1", Condition = CompareOp.Greater, Threshold = 50, Message = "High" } };
        var alarmEval = new AlarmEvaluator(alarmChannel.Reader, defs);
        var trendBuffer = new TrendBuffer(trendChannel.Reader, 100);

        // 配置 TrendBuffer 追踪 T1
        trendBuffer.Configure(new[] { "T1" });

        // 启动后台消费
        alarmEval.Start();
        trendBuffer.Start();

        // 模拟 PollEngine: 写入 BatchUpdate 到两个 Channel
        var update = new BatchUpdate("T1", DataType.Double, 55.0, 55.0, Quality.Good, DateTime.UtcNow);
        await alarmChannel.Writer.WriteAsync(update);
        await trendChannel.Writer.WriteAsync(update);

        // 等待消费
        await Task.Delay(200);

        // 验证报警触发
        var alarmEvent = alarmEval.Dequeue();
        Assert.NotNull(alarmEvent);
        Assert.Equal(AlarmEventType.Raised, alarmEvent!.Type);

        // 验证趋势数据
        var trendData = trendBuffer.Get("T1");
        Assert.Equal(55.0, trendData[0]);

        // 停止
        alarmEval.Stop();
        trendBuffer.Stop();
        alarmChannel.Writer.TryComplete();
        trendChannel.Writer.TryComplete();
    }

    // ─── 写入抑制窗口测试 ───

    [Fact]
    public async Task WriteSuppression_SkipsPollUpdateWithinWindow()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("Motor_Run", 0, new FixedBehavior(0)); // PLC 值为 0
        sim.Register("Heartbeat", 1, new FixedBehavior(1)); // 未被抑制的伴随变量：作为"轮询跑过"的证据

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache);
        engine.MergeGap = 0;

        // 订阅通道替代固定延时：固定延时在高负载下可能跑到抑制窗口之外，导致偶发失败
        var polls = engine.Subscribe();

        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1", PeriodMs = 50,
                RefList =
                {
                    new TagRef("Motor_Run", "M_Run", DataType.Int16),
                    new TagRef("Heartbeat", "M_Beat", DataType.Int16)
                }
            }
        });
        engine.Start();

        // 模拟写入：乐观更新 + 抑制窗口（窗口取得足够宽——窗口过期后的恢复行为
        // 由 WriteSuppression_ExpiresAndResumesNormalPolling 单独覆盖）
        cache.SetWithSuppress("Motor_Run", 1, TimeSpan.FromSeconds(5));

        // 等待两轮轮询真正完成：被抑制的 Motor_Run 不会发布更新，每轮的 Heartbeat 会
        for (int i = 0; i < 2; i++)
        {
            var readTask = polls.ReadAsync().AsTask();
            var completed = await Task.WhenAny(readTask, Task.Delay(5000));
            Assert.True(completed == readTask, "等待轮询完成超时（5s）");
        }

        // 断言：抑制窗口内，缓存值应保持乐观写入的 1，不被轮询读回的 0 覆盖
        var cached = cache.Get("Motor_Run");
        engine.Stop();

        Assert.Equal(Quality.Good, cached.Quality);
        Assert.Equal(1, Convert.ToInt32(cached.Raw));
    }

    [Fact]
    public async Task WriteSuppression_ExpiresAndResumesNormalPolling()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("Motor_Run", 0, new FixedBehavior(0));

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache);
        engine.MergeGap = 0;
        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1", PeriodMs = 50,
                RefList = { new TagRef("Motor_Run", "M_Run", DataType.Int16) }
            }
        });
        engine.Start();

        // 短抑制窗口 50ms
        cache.SetWithSuppress("Motor_Run", 1, TimeSpan.FromMilliseconds(50));
        Assert.Equal(1, Convert.ToInt32(cache.Get("Motor_Run").Raw));

        // 等待抑制过期 + 引擎恢复轮询覆盖（轮询等待取代固定延时，消除高负载下的偶发失败）
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Convert.ToInt32(cache.Get("Motor_Run").Raw) != 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        // 过期后恢复正常轮询，SimDriver 的 FixedBehavior(0) 会读回 0
        var cached = cache.Get("Motor_Run");
        Assert.Equal(0, Convert.ToInt32(cached.Raw));

        engine.Stop();
    }

    [Fact]
    public void WriteSuppression_DisabledWhenWindowIsZero()
    {
        var cache = new TagCache();
        cache.Set("TagA", 100);
        cache.SuppressTag("TagA", TimeSpan.Zero);
        // 零窗口不应标记为抑制
        Assert.False(cache.IsSuppressed("TagA"));
    }
}
