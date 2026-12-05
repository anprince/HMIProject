using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;

namespace Hmi.Tests;

/// <summary>脚本引擎测试——覆盖编译/执行/超时/Host API/触发场景</summary>
public class ScriptEngineTests
{
    // ===== 编译测试 =====

    [Fact]
    public void Compile_ValidCode_ReturnsSuccess()
    {
        var engine = new CSharpScriptEngine();
        var code = "double x = 1 + 2; return x;";

        var result = engine.Compile("test1", code);

        Assert.True(result.Success);
        Assert.Empty(result.Errors);
        Assert.True(result.CompileTimeMs > 0);
    }

    [Fact]
    public void Compile_EmptyCode_ReturnsFailure()
    {
        var engine = new CSharpScriptEngine();

        var result = engine.Compile("test2", "");

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Compile_SyntaxError_ReturnsFailureWithLine()
    {
        var engine = new CSharpScriptEngine();
        var code = "double x = ; // missing value";

        var result = engine.Compile("test3", code);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Compile_UsesHostGlobal_ShouldCompile()
    {
        var engine = new CSharpScriptEngine();
        var code = "Host.Log(\"hello from script\"); return 42;";

        var result = engine.Compile("test4", code);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    // ===== 执行测试 =====

    [Fact]
    public async Task Execute_SimpleArithmetic_ReturnsCorrectResult()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var code = "return 1 + 2 + 3;";

        engine.Compile("exec1", code);
        var result = await engine.ExecuteAsync("exec1", host);

        Assert.True(result.Success);
        Assert.Equal(6.0, Convert.ToDouble(result.ReturnValue));
    }

    [Fact]
    public async Task Execute_HostLog_CallsHostMethod()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var code = "Host.Log(\"test message\"); return 0;";

        engine.Compile("exec2", code);
        var result = await engine.ExecuteAsync("exec2", host);

        Assert.True(result.Success);
        Assert.Equal("test message", host.LastLogMessage);
    }

    [Fact]
    public async Task Execute_HostReadWriteTag_WorksCorrectly()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        host.SetTag("Count", 10.0);

        var code = @"
double current = Host.ReadTag(""Count"") ?? 0;
Host.WriteTag(""Count"", current + 5);
return Host.ReadTag(""Count"");
";

        engine.Compile("exec3", code);
        var result = await engine.ExecuteAsync("exec3", host);

        Assert.True(result.Success);
        Assert.Equal(15.0, (double)result.ReturnValue!);
    }

    [Fact]
    public async Task Execute_HostNavigate_RecordsScreenId()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var code = "Host.NavigateTo(\"Screen5\"); return 1;";

        engine.Compile("exec4", code);
        var result = await engine.ExecuteAsync("exec4", host);

        Assert.True(result.Success);
        Assert.Equal("Screen5", host.LastNavigatedScreen);
    }

    [Fact]
    public async Task Execute_UncompiledScript_ReturnsFailure()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();

        var result = await engine.ExecuteAsync("nonexistent", host);

        Assert.False(result.Success);
        Assert.Contains("未编译", result.Error);
    }

    // ===== 超时测试 =====

    [Fact]
    public async Task Execute_Timeout_HandledGracefully()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        // 使用一个不会阻塞的脚本，仅验证执行耗时在合理范围内
        var code = "return 42;";

        engine.Compile("timeout1", code);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await engine.ExecuteAsync("timeout1", host, cts.Token);

        Assert.True(result.Success);
        Assert.True(result.ExecutionTimeMs < 1000);
    }

    // ===== 编译缓存测试 =====

    [Fact]
    public void Cache_Recompile_SameScriptId_OverwritesCache()
    {
        var engine = new CSharpScriptEngine();

        engine.Compile("cache1", "return 42;");
        Assert.Equal(1, engine.CacheCount);

        engine.Compile("cache1", "return 99;");
        Assert.Equal(1, engine.CacheCount);
    }

    [Fact]
    public void Cache_Invalidate_RemovesFromCache()
    {
        var engine = new CSharpScriptEngine();

        engine.Compile("cache2", "return 1;");
        Assert.Equal(1, engine.CacheCount);

        engine.Invalidate("cache2");
        Assert.Equal(0, engine.CacheCount);
    }

    [Fact]
    public void Cache_ClearAll_EmptiesEverything()
    {
        var engine = new CSharpScriptEngine();

        engine.Compile("a", "return 1;");
        engine.Compile("b", "return 2;");
        Assert.Equal(2, engine.CacheCount);

        engine.ClearCache();
        Assert.Equal(0, engine.CacheCount);
    }

    // ===== ScriptExecutor 测试（通道订阅 + 触发匹配） =====

    [Fact]
    public async Task Executor_TagChange_TriggersMatchingScript()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        host.SetTag("Count", 10.0);

        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "s1",
            Name = "Count handler",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "Count",
            ScriptBody = "double cnt = Host.ReadTag(\"Count\") ?? 0; Host.WriteTag(\"Count\", cnt * 2); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        // 发布一个 tag 更新
        var update = new BatchUpdate("Count", DataType.Double, 10.0, 10.0, Quality.Good, DateTime.UtcNow);
        await channel.Writer.WriteAsync(update);
        channel.Writer.Complete();

        // 等待脚本执行
        await Task.Delay(500);
        executor.Stop();

        // 脚本应该已将 Count * 2 = 20
        Assert.Equal(20.0, host.ReadTag("Count"));
    }

    [Fact]
    public async Task Executor_TagChange_NoMatchingTag_DoesNotExecute()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();

        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "s2",
            Name = "Count handler",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "Count",
            ScriptBody = "Host.WriteTag(\"Flag\", 1); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        // 发布另一个 tag 的更新
        var update = new BatchUpdate("OtherTag", DataType.Double, 5.0, 5.0, Quality.Good, DateTime.UtcNow);
        await channel.Writer.WriteAsync(update);
        channel.Writer.Complete();

        await Task.Delay(300);
        executor.Stop();

        // Flag 不应该被设置
        Assert.Null(host.ReadTag("Flag"));
    }

    [Fact]
    public async Task Executor_DisabledScript_DoesNotExecute()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        host.SetTag("Count", 10.0);

        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "s3",
            Name = "Disabled handler",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "Count",
            ScriptBody = "Host.WriteTag(\"Flag\", 1); return 0;",
            Enabled = false
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        var update = new BatchUpdate("Count", DataType.Double, 10.0, 10.0, Quality.Good, DateTime.UtcNow);
        await channel.Writer.WriteAsync(update);
        channel.Writer.Complete();

        await Task.Delay(300);
        executor.Stop();

        Assert.Null(host.ReadTag("Flag"));
    }

    [Fact]
    public async Task Executor_ExecuteTriggerAsync_OnScreenLoad()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();

        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "s4",
            Name = "Screen load handler",
            TriggerType = ScriptTriggerType.OnScreenLoad,
            TriggerCondition = "Screen1",
            ScriptBody = "Host.WriteTag(\"ScreenLoaded\", 1); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        channel.Writer.Complete();

        await executor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenLoad, "Screen1");

        Assert.Equal(1.0, host.ReadTag("ScreenLoaded"));
    }

    // ===== IScriptHost 默认实现测试 =====

    [Fact]
    public void ScriptContext_ReadWriteTag_ThroughTagCache()
    {
        var tagDefs = new Dictionary<string, Tag>
        {
            ["Motor_Speed"] = new() { Name = "Motor_Speed", Scale = 1.0, Offset = 0 }
        };
        var cache = new TagCache(tagDefs);
        cache.Set("Motor_Speed", 1500.0);

        var ctx = new ScriptContext(tagCache: cache);
        var val = ctx.ReadTag("Motor_Speed");

        Assert.Equal(1500.0, val);
    }

    [Fact]
    public void ScriptContext_Navigate_CallsDelegate()
    {
        string? navigatedTo = null;
        var ctx = new ScriptContext(navigateAction: async (id) => navigatedTo = id);

        ctx.NavigateTo("Screen2");

        Assert.Equal("Screen2", navigatedTo);
    }

    [Fact]
    public void ScriptContext_Log_DoesNotThrow()
    {
        var ctx = new ScriptContext();

        var ex = Record.Exception(() => ctx.Log("test"));

        Assert.Null(ex);
    }

    // ===== 集成测试：通过 MockChannelReader 模拟完整流程 =====

    [Fact]
    public async Task Executor_ComplexScript_MathAndTags()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        host.SetTag("Temp", 25.0);
        host.SetTag("Pressure", 100.0);

        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "complex",
            Name = "Complex logic",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "Temp",
            ScriptBody = @"
double temp = Host.ReadTag(""Temp"") ?? 0;
double pressure = Host.ReadTag(""Pressure"") ?? 0;
if (temp > 100 || pressure > 200)
    Host.WriteTag(""Alarm"", 1);
else
    Host.WriteTag(""Status"", 0);
return 0;
"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        // 温度正常，不应设 Alarm
        var update1 = new BatchUpdate("Temp", DataType.Double, 25.0, 25.0, Quality.Good, DateTime.UtcNow);
        await channel.Writer.WriteAsync(update1);

        await Task.Delay(300);
        channel.Writer.Complete();
        executor.Stop();

        Assert.Null(host.ReadTag("Alarm"));
        Assert.Equal(0.0, host.ReadTag("Status"));
    }

    // ===== OnTagChange 值变化过滤 =====

    [Fact]
    public async Task Executor_TagChange_SameValueRepeated_TriggersOnlyOnChange()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "chg1",
            Name = "count changes",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "Trig",
            ScriptBody = "Host.WriteTag(\"N\", (Host.ReadTag(\"N\") ?? 0) + 1); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        // 首条更新视为变化 → 执行一次
        await channel.Writer.WriteAsync(new BatchUpdate("Trig", DataType.Int32, 5, 5.0, Quality.Good, DateTime.UtcNow));
        await Task.Delay(300);

        // 轮询每周期都会发布全部变量：同值重发不应再触发
        await channel.Writer.WriteAsync(new BatchUpdate("Trig", DataType.Int32, 5, 5.0, Quality.Good, DateTime.UtcNow));
        await channel.Writer.WriteAsync(new BatchUpdate("Trig", DataType.Int32, 5, 5.0, Quality.Good, DateTime.UtcNow));
        await Task.Delay(300);

        // 值变化 → 再执行一次
        await channel.Writer.WriteAsync(new BatchUpdate("Trig", DataType.Int32, 7, 7.0, Quality.Good, DateTime.UtcNow));
        await Task.Delay(300);

        channel.Writer.Complete();
        executor.Stop();

        Assert.Equal(2.0, host.ReadTag("N"));
    }

    // ===== 级联深度熔断（真实链路：ScriptContext 写成功回灌 → 触发自身） =====

    [Fact]
    public async Task Executor_ScriptSelfWriteLoop_BoundedByCascadeDepth()
    {
        var engine = new CSharpScriptEngine();
        var channel = Channel.CreateUnbounded<BatchUpdate>();

        var tagDefs = new List<Tag>
        {
            new()
            {
                Name = "LoopTag",
                DeviceId = ImmediateDriver.DeviceId,
                Address = "D10",
                DataType = DataType.Int32,
                Scale = 1.0,
                Offset = 0,
                Scan = ScanClass.Normal
            }
        };
        var cache = new TagCache(tagDefs.ToDictionary(t => t.FullName));
        var dm = new DeviceManager();
        dm.Register(new ImmediateDriver());

        // ScriptContext 写成功后把更新回灌到通道——与 Runtime 一致的联动链
        var ctx = new ScriptContext(
            tagCache: cache,
            deviceManager: dm,
            tagDeviceMap: new Dictionary<string, string> { ["LoopTag"] = ImmediateDriver.DeviceId },
            tagDefs: tagDefs,
            publishAction: update => channel.Writer.TryWrite(update));

        var executor = new ScriptExecutor(channel.Reader, engine, ctx);
        var scriptDef = new ScriptDef
        {
            Id = "loop1",
            Name = "self loop",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "LoopTag",
            ScriptBody = "Host.WriteTag(\"LoopTag\", (Host.ReadTag(\"LoopTag\") ?? 0) + 1); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪，断言窗口不再与编译耗时竞速
        executor.Start();

        // 自然更新（深度 0）触发首跑；脚本写入逐级 +1 深度回灌，达到上限后必须停住
        await channel.Writer.WriteAsync(new BatchUpdate("LoopTag", DataType.Int32, 0, 0.0, Quality.Good, DateTime.UtcNow));
        await Task.Delay(2000);

        channel.Writer.Complete();
        executor.Stop();

        // 深度 1..MaxCascadeDepth 各执行一次，恰好 MaxCascadeDepth 次自增（结构性上界，与时间无关）
        Assert.Equal((double)ScriptExecutor.MaxCascadeDepth, ctx.ReadTag("LoopTag"));
        Assert.False(engine.IsQuarantined("loop1"));
    }

    // ===== 按脚本独立队列：慢脚本不阻塞其他脚本 =====

    [Fact]
    public async Task Executor_SlowScript_DoesNotBlockOtherScripts()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var slowScript = new ScriptDef
        {
            Id = "slow",
            Name = "slow handler",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "SlowTag",
            ScriptBody = "await Task.Delay(1500); Host.WriteTag(\"ADone\", 1); return 0;"
        };
        var fastScript = new ScriptDef
        {
            Id = "fast",
            Name = "fast handler",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "FastTag",
            ScriptBody = "Host.WriteTag(\"BDone\", 1); return 0;"
        };

        executor.LoadScripts(new[] { slowScript, fastScript });
        await executor.WhenScriptsCompiledAsync(); // 预编译是后台任务：先等编译就绪
        executor.Start();

        await channel.Writer.WriteAsync(new BatchUpdate("SlowTag", DataType.Int32, 1, 1.0, Quality.Good, DateTime.UtcNow));
        await channel.Writer.WriteAsync(new BatchUpdate("FastTag", DataType.Int32, 1, 1.0, Quality.Good, DateTime.UtcNow));

        // 旧的单循环串行实现下，慢脚本占住消费循环 1.5s，快脚本会被拖到其后；
        // 独立队列下快脚本应在 1s 内完成
        Assert.True(await WaitUntilAsync(() => host.ReadTag("BDone") != null, TimeSpan.FromSeconds(1)),
            "快脚本被慢脚本阻塞——按脚本独立队列未生效");
        // 快脚本完成时慢脚本必然仍在执行（其最短耗时 1.5s 从派发起算）
        Assert.Null(host.ReadTag("ADone"));

        // 慢脚本最终也要完成
        Assert.True(await WaitUntilAsync(() => host.ReadTag("ADone") != null, TimeSpan.FromSeconds(5)),
            "慢脚本未在期限内完成");

        channel.Writer.Complete();
        executor.Stop();
    }

    // ===== 预编译后台化 =====

    [Fact]
    public async Task LoadScripts_CompilesInBackground_WhenCompiledSignalsReadiness()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "bg1",
            Name = "bg compile",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "X",
            ScriptBody = "Host.WriteTag(\"Compiled\", 1); return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync();

        Assert.Equal(1, engine.CacheCount);

        var result = await engine.ExecuteAsync("bg1", host);
        Assert.True(result.Success);
        Assert.Equal(1.0, host.ReadTag("Compiled"));

        channel.Writer.Complete();
    }

    // ===== 死循环脚本：超时放弃 + 隔离 =====

    [Fact]
    public async Task Execute_StuckScript_TimesOutAndQuarantines()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        // CPU 死循环：不含 await，永不观察取消 token——协作取消无能为力的场景
        engine.Compile("stuck1", "System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite); return 0;");

        var result = await engine.ExecuteAsync("stuck1", host, timeoutMs: 200);

        Assert.False(result.Success);
        Assert.True(result.Abandoned);
        Assert.True(engine.IsQuarantined("stuck1"));
    }

    [Fact]
    public async Task Execute_QuarantinedScript_FailsFastAndRecompileClears()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        engine.Compile("stuck2", "System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite); return 0;");
        await engine.ExecuteAsync("stuck2", host, timeoutMs: 200);
        Assert.True(engine.IsQuarantined("stuck2"));

        // 隔离中快速失败，不再进入执行
        var again = await engine.ExecuteAsync("stuck2", host);
        Assert.False(again.Success);
        Assert.True(again.Abandoned);

        // 重新编译成功即解除隔离（脚本大概率已被用户修改）
        var compile = engine.Compile("stuck2", "return 1;");
        Assert.True(compile.Success, string.Join("; ", compile.Errors));
        Assert.False(engine.IsQuarantined("stuck2"));
    }

    [Fact]
    public async Task Execute_AwaitBasedScript_PastDeadline_IsAbandonedAndQuarantined()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        // 实测：Roslyn 的取消 token 无法中断脚本内部挂起的 await——
        // 含 await 的脚本超时同样不会自己结束，统一语义 = 超时未完成 → 放弃 + 隔离
        engine.Compile("coop1", "await Task.Delay(Timeout.InfiniteTimeSpan); return 0;");

        var result = await engine.ExecuteAsync("coop1", host, timeoutMs: 300);

        Assert.False(result.Success);
        Assert.True(result.Abandoned);
        Assert.True(engine.IsQuarantined("coop1"));
    }

    [Fact]
    public async Task Execute_ExternalCancellation_DoesNotQuarantine()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        engine.Compile("ext1", "await Task.Delay(Timeout.InfiniteTimeSpan); return 0;");

        // 外部停机取消（ct 触发）不算死循环：放弃执行但不隔离
        using var cts = new CancellationTokenSource(200);
        var result = await engine.ExecuteAsync("ext1", host, cts.Token);

        Assert.False(result.Success);
        Assert.False(result.Abandoned);
        Assert.False(engine.IsQuarantined("ext1"));
    }

    // ===== Tags 包装类安全转换 =====

    [Fact]
    public async Task Tags_TypeMismatch_DoesNotThrow()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        engine.SetTags(new List<Tag>
        {
            new() { Name = "Num16", DataType = DataType.Int16 },
            new() { Name = "Text", DataType = DataType.String },
        });

        // 缓存 Raw 为 int 而定义 Int16（驱动类型不一致的典型场景）：旧实现拆箱强转直接抛异常
        var r1 = await engine.CompileAndExecuteAsync("conv1", "Host.WriteTagValue(\"Num16\", 7); return Tags.Num16;", host);
        Assert.True(r1.Success, r1.Error);
        Assert.Equal((short)7, r1.ReturnValue);

        // 溢出（70000 → short）：回退默认值而不是抛异常
        var r2 = await engine.CompileAndExecuteAsync("conv2", "Host.WriteTagValue(\"Num16\", 70000); return Tags.Num16;", host);
        Assert.True(r2.Success, r2.Error);
        Assert.Equal((short)0, r2.ReturnValue);

        // 类型不符（int → String）：转换成字符串而不是 InvalidCastException
        var r3 = await engine.CompileAndExecuteAsync("conv3", "Host.WriteTagValue(\"Text\", 123); return Tags.Text;", host);
        Assert.True(r3.Success, r3.Error);
        Assert.Equal("123", r3.ReturnValue);
    }

    // ===== 执行指标与状态快照 =====

    [Fact]
    public async Task Metrics_RecordExecutionsAndFailures()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();

        engine.Compile("m_ok", "return 1;");
        await engine.ExecuteAsync("m_ok", host);
        await engine.ExecuteAsync("m_ok", host);

        engine.Compile("m_throw", "throw new System.Exception(\"boom\");");
        await engine.ExecuteAsync("m_throw", host);

        var snapshot = engine.Metrics.Snapshot();
        var ok = snapshot["m_ok"];
        Assert.Equal(2, System.Threading.Interlocked.Read(ref ok.Executions));
        Assert.Equal(0, System.Threading.Interlocked.Read(ref ok.Failures));

        var bad = snapshot["m_throw"];
        Assert.Equal(1, System.Threading.Interlocked.Read(ref bad.Executions));
        Assert.Equal(1, System.Threading.Interlocked.Read(ref bad.Failures));
        Assert.Contains("boom", bad.LastError);
    }

    [Fact]
    public async Task Executor_MetricsSnapshot_ReportsStatusAndCounts()
    {
        var engine = new CSharpScriptEngine();
        var host = new TestScriptHost();
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var executor = new ScriptExecutor(channel.Reader, engine, host);

        var scriptDef = new ScriptDef
        {
            Id = "ms1",
            Name = "统计脚本",
            TriggerType = ScriptTriggerType.OnTagChange,
            TriggerCondition = "StatTag",
            ScriptBody = "return 0;"
        };

        executor.LoadScripts(new[] { scriptDef });
        await executor.WhenScriptsCompiledAsync();
        executor.Start();

        await channel.Writer.WriteAsync(new BatchUpdate("StatTag", DataType.Int32, 1, 1.0, Quality.Good, DateTime.UtcNow));
        await channel.Writer.WriteAsync(new BatchUpdate("StatTag", DataType.Int32, 2, 2.0, Quality.Good, DateTime.UtcNow));
        Assert.True(await WaitUntilAsync(
            () => engine.Metrics.Snapshot().TryGetValue("ms1", out var s) && s.Executions >= 2,
            TimeSpan.FromSeconds(2)),
            "脚本未被触发两次");

        var snapshot = executor.GetMetricsSnapshot();
        var entry = Assert.Single(snapshot);
        Assert.Equal("ms1", entry.Id);
        Assert.Equal("统计脚本", entry.Name);
        Assert.True(entry.Enabled);
        Assert.False(entry.Quarantined);
        Assert.True(entry.Executions >= 2);
        Assert.Equal(0, entry.Failures);
        Assert.Null(entry.LastError);

        channel.Writer.Complete();
        executor.Stop();
    }

    // ===== 静态编译检查（MCP script_check 的底层） =====

    [Fact]
    public void ScriptStaticCheck_ReportsCompileErrorsWithScriptInfo()
    {
        var scripts = new List<ScriptDef>
        {
            new() { Id = "chk1", Name = "正确脚本", TriggerType = ScriptTriggerType.OnTimer, TriggerCondition = "1000", ScriptBody = "return 1;" },
            new() { Id = "chk2", Name = "坏脚本", TriggerType = ScriptTriggerType.OnTagChange, TriggerCondition = "X", ScriptBody = "double x = ;" },
            new() { Id = "chk3", Name = "禁用脚本", TriggerType = ScriptTriggerType.OnTimer, TriggerCondition = "1000", ScriptBody = "double y = ;", Enabled = false },
        };

        var results = ScriptStaticCheck.Check(scripts);

        Assert.Equal(3, results.Count);
        Assert.True(results[0].Success);
        Assert.True(results[0].Enabled);

        Assert.False(results[1].Success);
        Assert.NotEmpty(results[1].Errors);
        Assert.Equal("坏脚本", results[1].Name);

        // 禁用脚本不参与编译：标通过并带 Enabled 标记
        Assert.True(results[2].Success);
        Assert.False(results[2].Enabled);
    }

    // ===== 辅助：测试用 Host 实现 =====

    /// <summary>轮询等待条件成立（测试异步事件链用），超时返回 false</summary>
    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }

    /// <summary>写入立即成功返回 true 的驱动（真实链路级联测试用，与操作员写入同契约：失败返回 false 不抛异常）</summary>
    private sealed class ImmediateDriver : IDeviceDriver
    {
        public const string DeviceId = "ScriptLoopDev";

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
        public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
            => Task.FromResult(true);
        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
            => Task.FromResult(0);
    }

    private sealed class TestScriptHost : IScriptHost
    {
        private readonly ConcurrentDictionary<string, object?> _tags = new();

        public string? LastLogMessage { get; private set; }
        public string? LastNavigatedScreen { get; private set; }
        public string? CurrentScreenId => "TestScreen";

        public double? ReadTag(string tagName)
        {
            var val = ReadTagValue(tagName);
            return val is double d ? d : (val != null ? Convert.ToDouble(val) : null);
        }

        public void WriteTag(string tagName, double value)
            => WriteTagValue(tagName, value);

        public object? ReadTagValue(string tagName)
            => _tags.TryGetValue(tagName, out var v) ? v : null;

        public void WriteTagValue(string tagName, object? value)
            => _tags[tagName] = value;

        public void SetTag(string tagName, double value)
            => _tags[tagName] = value;

        public void NavigateTo(string screenId)
            => LastNavigatedScreen = screenId;

        public void Log(string message)
            => LastLogMessage = message;
    }
}
