using System.ComponentModel;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.Tests;

public class EngineTests
{
    // ─── M0 已有测试 ───

    [Fact]
    public async Task PollEngine_CollectsData_FromSimDriver()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("T1", 42.0);

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache);

        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1",
                PeriodMs = 50,
                RefList = { new TagRef("T1", "T1", DataType.Double) }
            }
        });

        engine.Start();
        await Task.Delay(200); // wait for a few cycles
        engine.Stop();

        var result = cache.Get("T1");
        Assert.Equal(Quality.Good, result.Quality);
        Assert.Equal(42.0, result.Raw);
    }

    [Fact]
    public void TagCache_Get_UnknownTag_Returns_Bad()
    {
        var cache = new TagCache();
        var result = cache.Get("Unknown");
        Assert.Equal(Quality.Bad, result.Quality);
    }

    [Fact]
    public void TagCache_UpdateAndSnapshot_Works()
    {
        var cache = new TagCache();
        cache.UpdateBatch(new[]
        {
            new TagValue("A", DataType.Int16, 100, Quality.Good, DateTime.UtcNow),
            new TagValue("B", DataType.Double, 3.14, Quality.Good, DateTime.UtcNow)
        });
        var snap = cache.Snapshot();
        Assert.Equal(2, snap.Count);
        Assert.Equal(100, snap["A"].Raw);
    }

    [Fact]
    public async Task DeviceManager_GetConnectionStates_Works()
    {
        var sim = new SimDriver("D1");
        await sim.ConnectAsync();
        var dm = new DeviceManager();
        dm.Register(sim);
        var states = dm.GetConnectionStates();
        Assert.True(states["D1"]);
    }

    // ─── M1 新增测试 (Phase 1) ───

    /// <summary>验证 TagCache INotifyPropertyChanged 触发</summary>
    [Fact]
    public void TestTagCacheNotify_FiresOnUpdate()
    {
        var cache = new TagCache();
        var fired = new List<string>();
        cache.PropertyChanged += (_, e) => fired.Add(e.PropertyName!);

        cache.Set("Tag1", 100);
        Assert.Contains("Item[Tag1]", fired);
    }

    [Fact]
    public void TestTagCacheNotify_FiresOnBatchUpdate()
    {
        var cache = new TagCache();
        var fired = new List<string>();
        cache.PropertyChanged += (_, e) => fired.Add(e.PropertyName!);

        cache.UpdateBatch(new[]
        {
            new TagValue("TagA", DataType.Int32, 10, Quality.Good, DateTime.UtcNow),
            new TagValue("TagB", DataType.Int32, 20, Quality.Good, DateTime.UtcNow),
        });

        Assert.Contains("Item[TagA]", fired);
        Assert.Contains("Item[TagB]", fired);
    }

    /// <summary>验证 Scale/Offset 工程量变换</summary>
    [Fact]
    public void TestTagCacheTransform_ScaleAndOffset()
    {
        var tagDefs = new Dictionary<string, Tag>
        {
            ["T1"] = new Tag { Name = "T1", Scale = 0.1, Offset = 5 },
            ["T2"] = new Tag { Name = "T2", Scale = 2, Offset = 0 },
        };
        var cache = new TagCache(tagDefs);

        var updates = cache.UpdateBatch(new[]
        {
            new TagValue("T1", DataType.Int16, 100, Quality.Good, DateTime.UtcNow),
            new TagValue("T2", DataType.Int16, 50, Quality.Good, DateTime.UtcNow),
        });

        // T1: 100 * 0.1 + 5 = 15
        Assert.Equal(15, updates.First(u => u.TagId == "T1").TransformedValue);
        // T2: 50 * 2 + 0 = 100
        Assert.Equal(100, updates.First(u => u.TagId == "T2").TransformedValue);
    }

    [Fact]
    public void TestTagCacheTransform_DefaultScale()
    {
        // 不显式赋值：验证 Tag 的默认 Scale=1 / Offset=0 生效（显式写默认值等于断言恒等式）
        var tagDefs = new Dictionary<string, Tag>
        {
            ["T1"] = new Tag { Name = "T1" },
        };
        var cache = new TagCache(tagDefs);

        var updates = cache.UpdateBatch(new[]
        {
            new TagValue("T1", DataType.Int16, 42, Quality.Good, DateTime.UtcNow),
        });

        Assert.Equal(42, updates[0].TransformedValue);
    }

    /// <summary>验证 GetOrCreate 工厂方法</summary>
    [Fact]
    public async Task TestDeviceManagerFactory_GetOrCreate()
    {
        var dm = new DeviceManager();
        var cfg = new DeviceConfig { Id = "Dev1", PlcType = PlcType.ModbusTcp, Host = "127.0.0.1" };

        var driver = await dm.GetOrCreateAsync(cfg, c => new SimDriver(c.Id));

        Assert.NotNull(driver);
        Assert.Equal("Dev1", driver.DriverId);
    }

    [Fact]
    public async Task TestDeviceManagerFactory_CachedInstance()
    {
        var dm = new DeviceManager();
        var cfg = new DeviceConfig { Id = "DevX", PlcType = PlcType.ModbusTcp };

        var d1 = await dm.GetOrCreateAsync(cfg, c => new SimDriver(c.Id));
        var d2 = await dm.GetOrCreateAsync(cfg, c => new SimDriver(c.Id));

        Assert.Same(d1, d2); // 同一实例
    }

    /// <summary>验证标签分组算法</summary>
    [Fact]
    public void TestPollEngineGrouping_ByDeviceAndScanClass()
    {
        var tags = new List<Tag>
        {
            new Tag { Name = "T1", DeviceId = "PLC1", Address = "D100", Scan = ScanClass.Fast },
            new Tag { Name = "T2", DeviceId = "PLC1", Address = "D101", Scan = ScanClass.Fast },
            new Tag { Name = "T3", DeviceId = "PLC1", Address = "D102", Scan = ScanClass.Normal },
            new Tag { Name = "T4", DeviceId = "PLC2", Address = "D100", Scan = ScanClass.Fast },
        };

        var groups = PollEngine.BuildScanGroups(tags);

        Assert.Equal(3, groups.Count);

        // PLC1/Fast: T1, T2
        var g1 = groups.First(g => g.DeviceId == "PLC1" && g.PeriodMs == 100);
        Assert.Equal(2, g1.RefList.Count);

        // PLC1/Normal: T3
        var g2 = groups.First(g => g.DeviceId == "PLC1" && g.PeriodMs == 200);
        Assert.Single(g2.RefList);

        // PLC2/Fast: T4
        var g3 = groups.First(g => g.DeviceId == "PLC2" && g.PeriodMs == 100);
        Assert.Single(g3.RefList);
    }

    [Fact]
    public void TestPollEngineGrouping_EventClassHasZeroPeriod()
    {
        var tags = new List<Tag>
        {
            new Tag { Name = "T1", DeviceId = "PLC1", Address = "D100", Scan = ScanClass.Event },
        };

        var groups = PollEngine.BuildScanGroups(tags);

        // Event 类仍会被分组（PeriodMs=0），"跳过"发生在 Start 的轮询循环里，不在这里
        var g = Assert.Single(groups);
        Assert.Equal(0, g.PeriodMs);
    }

    /// <summary>验证跨分组同名变量：BuildScanGroups 以 FullName(分组.变量名) 作为 TagRef.TagId，保证运行时可区分。</summary>
    [Fact]
    public void TestBuildScanGroups_CrossGroupDuplicateNames_UseFullNameAsTagId()
    {
        var tags = new List<Tag>
        {
            new Tag { Name = "Start", DeviceId = "PLC1", Address = "D100", Scan = ScanClass.Fast, GroupName = "IO" },
            new Tag { Name = "Start", DeviceId = "PLC1", Address = "D200", Scan = ScanClass.Fast, GroupName = "MOTOR" },
            new Tag { Name = "Stop", DeviceId = "PLC1", Address = "D101", Scan = ScanClass.Fast, GroupName = "IO" },
        };

        var groups = PollEngine.BuildScanGroups(tags);

        var group = Assert.Single(groups);
        var ids = group.RefList.Select(r => r.TagId).ToList();

        // 同名 Start 在不同分组 → FullName 不同且全局唯一
        Assert.Contains("IO.Start", ids);
        Assert.Contains("MOTOR.Start", ids);
        Assert.Contains("IO.Stop", ids);
        Assert.Equal(3, ids.Distinct().Count());

        // FullName 对应的地址解析正确（通过映射回 Tag）
        var byFull = tags.ToDictionary(t => t.FullName);
        Assert.Equal("D100", byFull["IO.Start"].Address);
        Assert.Equal("D200", byFull["MOTOR.Start"].Address);
    }

    /// <summary>
    /// 回归（2026-09-03）：运行中反复 RebuildScanGroups（模拟画面导航）+ 收尾 Stop。
    /// 旧实现在 Stop/Rebuild 中先 Dispose timer/cts，正在 await WaitForNextTickAsync
    /// 或使用 ct 读 PLC 的循环会抛 ObjectDisposedException 逃逸成未观察异常，扫描组静默死亡；
    /// 且新旧扫描组并存导致 BatchUpdate 双发。修复后：循环自行释放资源、安静退出、重建后仍正常轮询。
    /// 存活判据：排空 Subscribe 通道积压后，重建完成必须能在超时内收到新的 BatchUpdate。
    /// </summary>
    [Fact]
    public async Task PollEngine_RebuildDuringRun_KeepsPolling()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("T1", 42.0);

        var dm = new DeviceManager();
        dm.Register(sim);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache);
        engine.MergeGap = 0;
        var reader = engine.Subscribe(); // 观察 BatchUpdate 流：证明扫描组存活
        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "Sim1", PeriodMs = 20,
                RefList = { new TagRef("T1", "T1", DataType.Double) }
            }
        });
        engine.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (cache.Get("T1").Quality != Quality.Good && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.Equal(Quality.Good, cache.Get("T1").Quality);

        // Fast(有循环) ↔ Event(无循环) 交替重建，最后回到 Fast
        var eventTags = new List<Tag> { new Tag { Name = "T1", DeviceId = "Sim1", Address = "T1", Scan = ScanClass.Event } };
        var fastTags = new List<Tag> { new Tag { Name = "T1", DeviceId = "Sim1", Address = "T1", Scan = ScanClass.Fast } };
        for (int i = 0; i < 6; i++)
        {
            engine.RebuildScanGroups(i % 2 == 0 ? eventTags : fastTags);
            await Task.Delay(30);
        }
        engine.RebuildScanGroups(fastTags);

        // 重建后轮询组必须仍存活：排空积压后，5s 内必须再收到新的 BatchUpdate
        while (reader.TryRead(out _)) { }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var gotNewUpdate = false;
        try
        {
            await foreach (var _ in reader.ReadAllAsync(cts.Token))
            {
                gotNewUpdate = true;
                break;
            }
        }
        catch (OperationCanceledException) { }
        Assert.True(gotNewUpdate, "Rebuild 后扫描组静默死亡：5s 内未收到任何新 BatchUpdate");

        // Stop 必须干净返回（内部限时等待循环退出，不再有 ODE 逃逸）
        engine.Stop();
    }
}
