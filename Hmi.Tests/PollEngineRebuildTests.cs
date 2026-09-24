using System.Diagnostics;
using Hmi.Core;
using Hmi.Engine;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// 扫描组热切换（画面导航）与引擎收尾的回归测试：
/// 1) 旧循环卡在慢速 PLC 读上时，RebuildScanGroups 不得阻塞调用方（UI 线程）；
/// 2) 旧循环读完后即使迟到，也不得再发布上一代扫描组的数据（双发会让报警重复触发/趋势重复采样）；
/// 3) Stop() 收尾遇到取消回调抛异常时不得崩，更不能跳过通道 Complete（否则下游消费循环永不结束）。
/// </summary>
public class PollEngineRebuildTests
{
    /// <summary>可控驱动：第 1 次读立即返回，之后每次读都阻塞到 <see cref="ReleaseGate"/> 放行</summary>
    private sealed class GatedDriver : IDeviceDriver
    {
        private int _reads;

        public string DriverId => "Gated";
        public bool IsConnected => true;
        public string? LastError => null;
        public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 32, SupportsBlockRead: false, SupportsSubscription: false);

        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default) => Task.FromResult<object?>(1);

        public async Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _reads) > 1)
            {
                ReadEntered.TrySetResult();
                // 故意不传 ct：模拟"读完才知道自己已被 Rebuild 掉"的慢速读
                await ReleaseGate.Task.ConfigureAwait(false);
            }
            return refs.Select(r => new TagValue(r.TagId, r.DataType, 1, Quality.Good, DateTime.UtcNow)).ToArray();
        }

        public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default) => Task.FromResult(true);
        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default) => Task.FromResult(refs.Length);
    }

    /// <summary>注册了"会抛异常"的取消回调的驱动：Cancel() 会因此抛 AggregateException</summary>
    private sealed class ThrowingCancelCallbackDriver : IDeviceDriver
    {
        public string DriverId => "Boom";
        public bool IsConnected => true;
        public string? LastError => null;
        public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 32, SupportsBlockRead: false, SupportsSubscription: false);

        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default) => Task.FromResult<object?>(1);

        public async Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
        {
            ReadEntered.TrySetResult();
            using var registration = ct.Register(static () => throw new InvalidOperationException("cancel callback boom"));
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return Array.Empty<TagValue>();
        }

        public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default) => Task.FromResult(true);
        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default) => Task.FromResult(refs.Length);
    }

    private static Tag NewTag(string name, string address = "D1") => new()
    {
        Name = name,
        DeviceId = "Gated",
        Address = address,
        DataType = DataType.Int16,
        Scan = ScanClass.Fast
    };

    private static List<string> Drain(System.Threading.Channels.ChannelReader<BatchUpdate> reader)
    {
        var tags = new List<string>();
        while (reader.TryRead(out var update))
            tags.Add(update.TagId);
        return tags;
    }

    [Fact]
    public async Task RebuildScanGroups_DoesNotBlockCaller_WhenOldLoopIsStuckInSlowRead()
    {
        var driver = new GatedDriver();
        var dm = new DeviceManager();
        dm.Register(driver);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0, ConsumerChannelCapacity = 32 };
        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Gated", PeriodMs = 20, RefList = { new TagRef("Old", "D0", DataType.Int16) } }
        });
        engine.Start();

        var entered = await Task.WhenAny(driver.ReadEntered.Task, Task.Delay(5000));
        Assert.True(entered == driver.ReadEntered.Task, "旧循环未进入慢速读取");

        // 画面导航发生在 UI 线程：慢速读期间重建不得阻塞调用方
        var sw = Stopwatch.StartNew();
        engine.RebuildScanGroups(new[] { NewTag("New") });
        sw.Stop();

        driver.ReleaseGate.TrySetResult();
        engine.Stop();

        Assert.True(sw.ElapsedMilliseconds < 100,
            $"重建耗时 {sw.ElapsedMilliseconds}ms —— 仍会卡住 UI 线程（旧实现限时等待 250ms）");
    }

    [Fact]
    public async Task RebuildScanGroups_StaleLoop_DoesNotPublishOldTagUpdates()
    {
        var driver = new GatedDriver();
        var dm = new DeviceManager();
        dm.Register(driver);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0, ConsumerChannelCapacity = 64 };
        var reader = engine.Subscribe();

        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Gated", PeriodMs = 20, RefList = { new TagRef("Old", "D0", DataType.Int16) } }
        });
        engine.Start();

        // 等旧循环进入第 2 次读取，并清掉第 1 轮已发布的更新
        var entered = await Task.WhenAny(driver.ReadEntered.Task, Task.Delay(5000));
        Assert.True(entered == driver.ReadEntered.Task, "旧循环未进入第 2 次读取");
        Drain(reader);

        // 导航热切换，然后放行那次迟到的读取：它属于上一代扫描组，不得再发布
        engine.RebuildScanGroups(new[] { NewTag("New") });
        driver.ReleaseGate.TrySetResult();
        await Task.Delay(300);

        var stale = Drain(reader);
        engine.Stop();

        Assert.DoesNotContain("Old", stale);
    }

    [Fact]
    public async Task Stop_WaitsForStaleLoop_ThatOutlivedRebuild()
    {
        var driver = new GatedDriver();
        var dm = new DeviceManager();
        dm.Register(driver);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0, ConsumerChannelCapacity = 32 };
        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Gated", PeriodMs = 20, RefList = { new TagRef("Old", "D0", DataType.Int16) } }
        });
        engine.Start();

        var entered = await Task.WhenAny(driver.ReadEntered.Task, Task.Delay(5000));
        Assert.True(entered == driver.ReadEntered.Task, "旧循环未进入慢速读取");

        // 画面导航：旧循环已被取消，但因卡在一次读上还没退出——它必须仍在登记里
        engine.RebuildScanGroups(new[] { NewTag("New") });

        var stopTask = Task.Run(() => engine.Stop());
        await Task.Delay(150);
        Assert.False(stopTask.IsCompleted, "Stop 没有等在途的旧循环退出（登记在重建时被清掉了）");

        driver.ReleaseGate.TrySetResult();
        var done = await Task.WhenAny(stopTask, Task.Delay(5000));
        Assert.True(done == stopTask, "放行在途读取后 Stop 仍未完成");
        await stopTask; // Stop 内部异常在此抛出（预期无异常）
    }

    [Fact]
    public async Task Stop_StillCompletesSubscribers_WhenCancellationCallbackThrows()
    {
        var driver = new ThrowingCancelCallbackDriver();
        var dm = new DeviceManager();
        dm.Register(driver);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0, ConsumerChannelCapacity = 16 };
        var reader = engine.Subscribe();

        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Boom", PeriodMs = 20, RefList = { new TagRef("T1", "D0", DataType.Int16) } }
        });
        engine.Start();

        var entered = await Task.WhenAny(driver.ReadEntered.Task, Task.Delay(5000));
        Assert.True(entered == driver.ReadEntered.Task, "未进入读取");

        // 取消回调抛异常：Stop 必须自己兜住，不能让收尾流程中断
        var stopException = Record.Exception(() => engine.Stop());
        Assert.Null(stopException);

        var consumer = Task.Run(async () =>
        {
            await foreach (var _ in reader.ReadAllAsync()) { }
        });
        var done = await Task.WhenAny(consumer, Task.Delay(3000));

        Assert.True(done == consumer, "订阅通道未 Complete —— 下游消费循环永不结束");
    }

    [Fact]
    public async Task Stop_IsIdempotent()
    {
        var sim = new Hmi.Drivers.SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("T1", 1, new Hmi.Drivers.FixedBehavior(1));

        var dm = new DeviceManager();
        dm.Register(sim);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0 };
        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Sim1", PeriodMs = 20, RefList = { new TagRef("T1", "D0", DataType.Int16) } }
        });
        engine.Start();
        await Task.Delay(80);

        Assert.Null(Record.Exception(() => engine.Stop()));
        Assert.Null(Record.Exception(() => engine.Stop()));
    }
}
