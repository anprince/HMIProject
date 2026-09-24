using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 操作员写入相关语义测试：
/// 1) 写入的数据类型要如实写进缓存（原先固定 Int32，导致温度计/仪表盘写入后小数位跳变）；
/// 2) "轮询正在读 PLC 时操作员写入"这一竞态：读完时抑制窗口可能已过期，
///    仅看 IsSuppressed 会把写入前的旧值写进缓存，覆盖乐观值 —— 必须按读序丢弃；
/// 3) 操作员写入要注入到更新通道，让报警评估 / 脚本 OnTagChange / 趋势看得见。
/// </summary>
public class TagCacheWriteTests
{
    [Fact]
    public void SetWithSuppress_PreservesDataType()
    {
        var cache = new TagCache();

        cache.SetWithSuppress("T1", 12.5, TimeSpan.FromMilliseconds(50), DataType.Double);

        Assert.Equal(DataType.Double, cache.Get("T1").DataType);
    }

    [Fact]
    public void SetWithSuppress_PreservesQuality()
    {
        var cache = new TagCache();

        cache.SetWithSuppress("T1", (short)1, TimeSpan.FromMilliseconds(50), DataType.Int16, Quality.Uncertain);

        Assert.Equal(Quality.Uncertain, cache.Get("T1").Quality);
    }

    [Fact]
    public async Task ShouldDiscardPollResult_ForReadStartedBeforeWrite_EvenAfterWindowExpires()
    {
        var cache = new TagCache();
        var readStart = DateTime.UtcNow;      // 轮询开始读 PLC

        await Task.Delay(30);
        cache.SetWithSuppress("T1", 99, TimeSpan.FromMilliseconds(1)); // 读的过程中操作员写入
        await Task.Delay(30);                 // 抑制窗口早已过期

        // 这次读回的是写入前的旧值，必须丢弃
        Assert.True(cache.ShouldDiscardPollResult("T1", readStart));
    }

    [Fact]
    public async Task ShouldDiscardPollResult_ForReadStartedAfterWrite_ReturnsFalse()
    {
        var cache = new TagCache();
        cache.SetWithSuppress("T1", 99, TimeSpan.FromMilliseconds(1));
        await Task.Delay(30);                 // 窗口过期

        var readStart = DateTime.UtcNow;      // 之后才开始读
        Assert.False(cache.ShouldDiscardPollResult("T1", readStart));
    }

    [Fact]
    public async Task ZeroSuppressWindow_WriteStillDiscardsReadStartedBeforeWrite()
    {
        var cache = new TagCache();
        var readStart = DateTime.UtcNow;      // 轮询开始读 PLC

        await Task.Delay(30);
        // 工程把 WriteSuppressWindowMs 配成 0：走 Set，不挂抑制窗口
        cache.Set("T1", (short)99, DataType.Int16);
        Assert.False(cache.IsSuppressed("T1"));

        // 但这次读回的是"写入之前"的旧值，仍必须丢弃——否则读完会把乐观值覆盖回 PLC 旧值
        Assert.True(cache.ShouldDiscardPollResult("T1", readStart));

        // 写入之后才开始的读必须被接受（写序标记不能粘住）
        Assert.False(cache.ShouldDiscardPollResult("T1", DateTime.UtcNow));
    }

    [Fact]
    public async Task UpdateBatch_WithReadStart_DiscardsValueWrittenDuringRead()
    {
        var cache = new TagCache();
        var readStart = DateTime.UtcNow;      // 轮询开始读 PLC

        await Task.Delay(30);
        cache.SetWithSuppress("T1", (short)99, TimeSpan.FromMilliseconds(1), DataType.Int16); // 读的过程中写入
        await Task.Delay(30);                 // 窗口早已过期

        // 落值时按读序重新判定（不能只依赖调用方的预过滤）：这次读回的是写入前的旧值，必须丢弃
        var updates = cache.UpdateBatch(
            new[] { new TagValue("T1", DataType.Int16, (short)0, Quality.Good, DateTime.UtcNow) }, readStart);

        Assert.Empty(updates);
        Assert.Equal(99, Convert.ToInt32(cache.Get("T1").Raw));

        // 写入之后才开始的读必须被接受
        var readStartAfter = DateTime.UtcNow;
        var accepted = cache.UpdateBatch(
            new[] { new TagValue("T1", DataType.Int16, (short)5, Quality.Good, DateTime.UtcNow) }, readStartAfter);

        Assert.Single(accepted);
        Assert.Equal(5, Convert.ToInt32(cache.Get("T1").Raw));
    }

    /// <summary>
    /// 并发压测回归：轮询落值与操作员写入同时发生 200 次，乐观值必须每次都胜出。
    /// 落值判定与写入在同一临界区内完成（TagCache._writeSync），所以偏旧读数不可能落在写入之后；
    /// 若把判定放回调用方（预过滤 + 无锁落值），这里会随机出现"乐观值被覆盖"。
    /// </summary>
    [Fact]
    public async Task UpdateBatch_ConcurrentWithOperatorWrite_OptimisticValueNeverLost()
    {
        var cache = new TagCache();

        for (int i = 0; i < 200; i++)
        {
            var readStart = DateTime.UtcNow;
            var optimistic = (short)(i + 1);

            var write = Task.Run(() => cache.SetWithSuppress("T1", optimistic, TimeSpan.FromMilliseconds(5), DataType.Int16));
            var poll = Task.Run(() => cache.UpdateBatch(
                new[] { new TagValue("T1", DataType.Int16, (short)0, Quality.Good, DateTime.UtcNow) }, readStart));

            await Task.WhenAll(write, poll);

            Assert.Equal((int)optimistic, Convert.ToInt32(cache.Get("T1").Raw));
        }
    }

    [Fact]
    public void ShouldDiscardPollResult_WithinWindow_ReturnsTrue()
    {
        var cache = new TagCache();
        var readStart = DateTime.UtcNow;
        cache.SetWithSuppress("T1", 99, TimeSpan.FromSeconds(5));

        Assert.True(cache.ShouldDiscardPollResult("T1", readStart));
    }

    [Fact]
    public async Task PollResultArrivingAfterOperatorWrite_DoesNotOverwriteOptimisticValue()
    {
        var driver = new GatedDriver();
        var dm = new DeviceManager();
        dm.Register(driver);
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache) { MergeGap = 0, ConsumerChannelCapacity = 32 };
        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Gated", PeriodMs = 150, RefList = { new TagRef("T1", "D0", DataType.Int16) } }
        });
        engine.Start();

        // 等第 2 次读取卡住（即"轮询正在读 PLC"）
        var entered = await Task.WhenAny(driver.ReadEntered.Task, Task.Delay(5000));
        Assert.True(entered == driver.ReadEntered.Task, "轮询未进入第 2 次读取");

        // 读的过程中操作员写入（PLC 侧旧值仍是 0，读回来的必然是旧值），窗口取很短
        cache.SetWithSuppress("T1", 99, TimeSpan.FromMilliseconds(20), DataType.Int16);
        await Task.Delay(60); // 窗口已过期

        driver.ReleaseGate.TrySetResult(); // 放行这次迟到的读
        await Task.Delay(30);
        engine.Stop();

        Assert.Equal(99, Convert.ToInt32(cache.Get("T1").Raw));
    }

    [Fact]
    public async Task PublishValue_ReachesSubscribers()
    {
        var sim = new Hmi.Drivers.SimDriver("Sim1");
        await sim.ConnectAsync();
        var dm = new DeviceManager();
        dm.Register(sim);
        var engine = new PollEngine(dm, new TagCache()) { MergeGap = 0, ConsumerChannelCapacity = 16 };
        var reader = engine.Subscribe();

        // 操作员写入后注入更新：报警/脚本/趋势都通过这条通道感知
        engine.PublishValue(new BatchUpdate("T1", DataType.Int16, 1, 1, Quality.Good, DateTime.UtcNow));

        var read = await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("T1", read.TagId);
        engine.Stop();
    }

    /// <summary>第 1 次读立即返回，之后每次读都阻塞到放行（把"读 PLC 中"变成确定时序）</summary>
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
        public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default) => Task.FromResult<object?>(0);

        public async Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _reads) > 1)
            {
                ReadEntered.TrySetResult();
                await ReleaseGate.Task.ConfigureAwait(false);
            }
            // 恒定返回 0：模拟"PLC 侧写入还没生效/读回旧值"
            return refs.Select(r => new TagValue(r.TagId, r.DataType, (short)0, Quality.Good, DateTime.UtcNow)).ToArray();
        }

        public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default) => Task.FromResult(true);
        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default) => Task.FromResult(refs.Length);
    }
}
