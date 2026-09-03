using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>M2 端到端集成测试——全链路 Project→Engine→Alarm→Storage（门禁 G2）</summary>
public class M2_EndToEndTests
{
    /// <summary>门禁 G2 端到端：Project → SimDriver → PollEngine → AlarmEvaluator → TrendBuffer</summary>
    [Fact]
    public async Task E2E_FullPipeline_AlarmAndTrend()
    {
        // ─── 1. 创建工程 (含报警定义) ───
        var project = new Project
        {
            Name = "E2E_Test",
            Devices = { new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp } },
            TagGroups =
            {
                new TagGroup
                {
                    Name = "默认分组",
                    Tags =
                    {
                        new() { Name = "Temp", DeviceId = "PLC1", Address = "D0", DataType = DataType.Double },
                        new() { Name = "Speed", DeviceId = "PLC1", Address = "D2", DataType = DataType.Double }
                    }
                }
            },
            AlarmGroups =
            {
                new AlarmGroup
                {
                    Name = "默认报警组",
                    Alarms =
                    {
                        new AlarmDef { Id = "A1", TagName = "Temp", Condition = CompareOp.Greater, Threshold = 50,
                            Priority = 5, Message = "High temp", DelayMs = 100, Deadband = 2 },
                        new AlarmDef { Id = "A2", TagName = "Speed", Condition = CompareOp.Greater, Threshold = 100,
                            Priority = 3, Message = "Over speed" }
                    }
                }
            },
            Screens = { new Screen { Name = "Main", Width = 1920, Height = 1080 } }
        };

        // ─── 2. 保存/加载工程 ───
        var storage = new ProjectService();
        var dir = Path.Combine(Path.GetTempPath(), "E2E_" + Guid.NewGuid().ToString("N"));
        await storage.SaveAsync(project, dir);
        var loaded = await storage.LoadAsync(dir);
        Assert.Equal("E2E_Test", loaded.Name);
        Assert.Equal(2, loaded.AllAlarms.Count());

        // ─── 3. SimDriver 模拟设备 ───
        var sim = new SimDriver("PLC1");
        await sim.ConnectAsync();
        sim.Register("Temp", 55.0);  // 超过阈值
        sim.Register("Speed", 80.0); // 未超过阈值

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

        // ─── 4. 报警评估器 ───
        var alarmChannel = engine.Subscribe();
        var alarmEval = new AlarmEvaluator(alarmChannel, loaded.AllAlarms);
        alarmEval.Start();

        // ─── 5. 趋势缓冲 ───
        var trendChannel = engine.Subscribe();
        var trendBuffer = new TrendBuffer(trendChannel, 100);
        trendBuffer.Configure(new[] { "Temp", "Speed" });
        trendBuffer.Start();

        // ─── 6. 启动引擎并等待全链路贯通（轮询→缓存→报警→趋势），
        //        轮询等待取代固定延时，消除高负载下的偶发失败 ───
        engine.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline &&
               (cache.Get("Temp").Quality != Quality.Good ||
                !alarmEval.GetActiveAlarms().Any() ||
                trendBuffer.Get("Temp").Length == 0))
            await Task.Delay(20);
        engine.Stop();

        // ─── 7. 验证 TagCache 数据 ───
        var tempVal = cache.Get("Temp");
        var speedVal = cache.Get("Speed");
        Assert.Equal(Quality.Good, tempVal.Quality);
        Assert.Equal(Quality.Good, speedVal.Quality);
        Assert.Equal(55.0, tempVal.Raw);
        Assert.Equal(80.0, speedVal.Raw);

        // ─── 8. 验证报警触发 ───
        var activeAlarms = alarmEval.GetActiveAlarms().ToList();
        Assert.NotEmpty(activeAlarms);
        Assert.Contains(activeAlarms, a => a.AlarmId == "A1"); // Temp 超过50

        // ─── 9. 确认报警 ───
        var acked = alarmEval.Ack("A1", "operator1");
        Assert.True(acked);
        var stats = alarmEval.GetStats();
        Assert.Equal(1, stats.AckedCount);

        // ─── 10. 验证趋势数据 ───
        var tempData = trendBuffer.Get("Temp");
        Assert.NotEqual(0, tempData[0]); // 有数据

        // ─── 清理 ───
        alarmEval.Stop();
        trendBuffer.Stop();
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void E2E_ProjectHasCompleteModel()
    {
        var project = new Project
        {
            Name = "ModelTest",
            Devices = { new DeviceConfig { Id = "D1", PlcType = PlcType.Siemens } },
            TagGroups = { new TagGroup { Name = "默认分组", Tags = { new Tag { Name = "T1", DeviceId = "D1", Address = "DB1.D0", DataType = DataType.Double } } } },
            AlarmGroups = { new AlarmGroup { Name = "默认报警组", Alarms = { new AlarmDef { Id = "A1", TagName = "T1", Condition = CompareOp.Greater,
                Threshold = 80, DelayMs = 200, Deadband = 3 } } } },
            Recipes = { new RecipeGroup { Name = "G1",
                Recipes = { new Recipe { Name = "R1",
                    Fields = { new RecipeField { TagName = "T1", Value = 50, Min = 0, Max = 100 } } } } } },
            Screens = { new Screen { Name = "S1" } }
        };

        Assert.Equal(1, project.Devices.Count);
        Assert.Equal(1, project.TagGroups.Count);
        Assert.Equal(1, project.AllTags.Count());
        Assert.Equal(1, project.AllAlarms.Count());
        Assert.Equal(1, project.Recipes.Count);
        Assert.Equal(1, project.Screens.Count);

        // 验证配方字段 Min/Max
        var field = project.Recipes[0].Recipes[0].Fields[0];
        Assert.Equal(0, field.Min);
        Assert.Equal(100, field.Max);

        // 验证报警 Delay/Deadband
        var alarm = project.AllAlarms.First();
        Assert.Equal(200, alarm.DelayMs);
        Assert.Equal(3, alarm.Deadband);
    }

    [Fact]
    public async Task E2E_AlarmService_PipelineIntegration()
    {
        // 验证 AlarmService 包装器正确集成 AlarmEvaluator + IDataRecordRepository
        var channel = System.Threading.Channels.Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[]
        {
            new AlarmDef { Id = "A1", TagName = "X", Condition = CompareOp.Greater,
                Threshold = 10, Priority = 3, Message = "Test" }
        };

        var alarmService = new AlarmService(channel.Reader, defs, repository: null);
        alarmService.Start();

        // 触发报警（轮询等待消费端处理完成，取代固定 Sleep）
        channel.Writer.TryWrite(new BatchUpdate("X", DataType.Double, 15.0, 15.0,
            Quality.Good, DateTime.UtcNow));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var stats = alarmService.GetStats();
        while (stats.UnackedCount != 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
            stats = alarmService.GetStats();
        }
        Assert.Equal(1, stats.UnackedCount);

        // 确认
        alarmService.Ack("A1", "tester");
        stats = alarmService.GetStats();
        Assert.Equal(0, stats.UnackedCount);

        alarmService.Stop();
    }
}
