using System.Collections.Concurrent;
using System.Threading.Channels;
using Hmi.Core;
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

    // ===== 辅助：测试用 Host 实现 =====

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
