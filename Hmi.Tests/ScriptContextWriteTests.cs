using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// 脚本写入路径的语义（与操作员写入对齐）：
/// 1) 写成功必须把新值发布到更新通道——否则报警评估与其他脚本的 OnTagChange 看不到脚本写入，联动链是断的；
/// 2) 写失败（驱动返回 false 而不抛异常）必须解除抑制，让下一次轮询把 PLC 真实值读回；
/// 3) 乐观值必须按变量定义的数据类型转换——固定 Int32 会让按类型决定小数位的控件在写入后跳变。
/// </summary>
public class ScriptContextWriteTests
{
    private sealed class RecordingDriver : IDeviceDriver
    {
        public const string DeviceId = "Dev1";

        /// <summary>驱动写入结果：false 模拟 PLC 侧拒绝/断线（契约：返回 false 不抛异常）</summary>
        public bool WriteResult { get; init; } = true;

        private readonly List<(string Address, object Value, DataType Type)> _writes = new();

        public IReadOnlyList<(string Address, object Value, DataType Type)> Writes
        {
            get { lock (_writes) return _writes.ToArray(); }
        }

        public TaskCompletionSource WriteSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string DriverId => DeviceId;
        public bool IsConnected => true;
        public string? LastError => null;
        public DriverCapabilities Capabilities =>
            new(SupportsBatchRead: true, MaxBatchSize: 32, SupportsBlockRead: false, SupportsSubscription: false);

        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
            => Task.FromResult<object?>(null);
        public Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
            => Task.FromResult(Array.Empty<TagValue>());

        /// <summary>放行写入：不放行时写入挂在驱动里，便于断言"抑制窗口已挂、收尾尚未发生"的中间态</summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
        {
            lock (_writes)
                _writes.Add((address, value, type));
            WriteSeen.TrySetResult();
            await Release.Task.ConfigureAwait(false);
            return WriteResult;
        }

        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
            => Task.FromResult(0);
    }

    private static (ScriptContext Ctx, RecordingDriver Driver, TagCache Cache, List<BatchUpdate> Published) Build(
        bool writeResult = true, bool registerDriver = true, bool mapTag = true)
    {
        var driver = new RecordingDriver { WriteResult = writeResult };
        var dm = new DeviceManager();
        if (registerDriver)
            dm.Register(driver);

        var tagDefs = new List<Tag>
        {
            new()
            {
                Name = "Motor_Speed",
                DeviceId = RecordingDriver.DeviceId,
                Address = "D100",
                DataType = DataType.Int16,
                Scale = 0.1,
                Offset = 0,
                Scan = ScanClass.Normal
            }
        };

        var cache = new TagCache(tagDefs.ToDictionary(t => t.FullName));
        var published = new List<BatchUpdate>();
        var ctx = new ScriptContext(
            tagCache: cache,
            deviceManager: dm,
            tagDeviceMap: mapTag
                ? new Dictionary<string, string> { ["Motor_Speed"] = RecordingDriver.DeviceId }
                : new Dictionary<string, string>(),
            tagDefs: tagDefs,
            publishAction: update =>
            {
                lock (published)
                    published.Add(update);
            });

        return (ctx, driver, cache, published);
    }

    private static async Task<BatchUpdate> WaitForSingleUpdateAsync(List<BatchUpdate> published)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            lock (published)
            {
                if (published.Count > 0)
                    return Assert.Single(published);
            }
            await Task.Delay(10);
        }
        throw new InvalidOperationException("5s 内没有发布更新——脚本写入对报警评估/其他脚本不可见");
    }

    [Fact]
    public async Task WriteTag_Success_PublishesUpdateToDownstream()
    {
        var (ctx, driver, _, published) = Build();

        ctx.WriteTag("Motor_Speed", 12.0);

        var seen = await Task.WhenAny(driver.WriteSeen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(seen == driver.WriteSeen.Task, "驱动未收到脚本写入");

        driver.Release.TrySetResult();
        var update = await WaitForSingleUpdateAsync(published);
        Assert.Equal("Motor_Speed", update.TagId);
        Assert.Equal(DataType.Int16, update.DataType);
        Assert.Equal((short)12, Assert.IsType<short>(update.Raw));   // 已按变量定义类型转换
        Assert.Equal(1.2, update.TransformedValue, 3);              // 工程变换 Scale=0.1 生效
        Assert.Equal("D100", driver.Writes[0].Address);             // 用定义里的 PLC 地址而非变量名
    }

    [Fact]
    public async Task WriteTag_DriverFailure_ClearsSuppress_AndDoesNotPublish()
    {
        var (ctx, driver, cache, published) = Build(writeResult: false);

        ctx.WriteTag("Motor_Speed", 5.0);

        var seen = await Task.WhenAny(driver.WriteSeen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(seen == driver.WriteSeen.Task, "驱动未收到脚本写入");

        // 写入已到达驱动但尚未返回（闸门未放行）：此刻乐观值 + 抑制窗口必须已生效
        Assert.True(cache.IsSuppressed("Motor_Speed"), "写入时应先挂抑制窗口");

        driver.Release.TrySetResult();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && cache.IsSuppressed("Motor_Speed"))
            await Task.Delay(10);

        Assert.False(cache.IsSuppressed("Motor_Speed"), "写失败必须解除抑制，让下一次轮询读回 PLC 真实值");
        lock (published)
            Assert.Empty(published);
    }

    [Fact]
    public async Task WriteTag_UnmappedTag_ClearsSuppress_AndDoesNotPublish()
    {
        var (ctx, _, cache, published) = Build(mapTag: false);

        ctx.WriteTag("Motor_Speed", 5.0);

        // 变量未映射到设备：写不出去，但必须解除抑制——否则乐观值一直挂在界面上，操作员以为写成功了
        Assert.True(await WaitUntilAsync(() => !cache.IsSuppressed("Motor_Speed"), TimeSpan.FromSeconds(5)),
            "未映射的变量写入后仍处于抑制状态（乐观值不会被轮询修正）");
        lock (published)
            Assert.Empty(published);
    }

    [Fact]
    public async Task WriteTag_DriverNotRegistered_ClearsSuppress_AndDoesNotPublish()
    {
        var (ctx, _, cache, published) = Build(registerDriver: false);

        ctx.WriteTag("Motor_Speed", 5.0);

        Assert.True(await WaitUntilAsync(() => !cache.IsSuppressed("Motor_Speed"), TimeSpan.FromSeconds(5)),
            "驱动未注册时仍处于抑制状态（乐观值不会被轮询修正）");
        lock (published)
            Assert.Empty(published);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(10);
        }
        return false;
    }

    [Fact]
    public void WriteTag_UsesTagDefinitionDataType_ForOptimisticValue()
    {
        var (ctx, driver, cache, _) = Build();

        ctx.WriteTag("Motor_Speed", 12.0);

        var cached = cache.Get("Motor_Speed");
        Assert.Equal(DataType.Int16, cached.DataType);
        Assert.Equal((short)12, Assert.IsType<short>(cached.Raw));

        driver.Release.TrySetResult(); // 收尾在途写入，避免测试结束时留下悬挂任务
    }
}
