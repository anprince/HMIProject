using System.Threading.Channels;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.Tests;

public class AlarmTests
{
    // ─── M0 已有测试 ───

    [Fact]
    public void Alarm_Raised_When_Temperature_Exceeds_Threshold()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[] { new AlarmDef { Id = "A1", TagName = "Temp", Condition = CompareOp.Greater, Threshold = 50, Priority = 5, Message = "High Temperature" } };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        // Normal — no alarm (manual EvaluateSingle)
        evaluator.EvaluateSingle(defs[0], 45.0, Quality.Good);
        Assert.Null(evaluator.Dequeue());

        // Exceed — alarm raised
        evaluator.EvaluateSingle(defs[0], 55.0, Quality.Good);
        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal(AlarmEventType.Raised, evt!.Type);
        Assert.Equal("High Temperature", evt.Message);

        // Back to normal — alarm cleared
        evaluator.EvaluateSingle(defs[0], 40.0, Quality.Good);
        var cleared = evaluator.Dequeue();
        Assert.NotNull(cleared);
        Assert.Equal(AlarmEventType.Cleared, cleared!.Type);
    }

    [Fact]
    public void Alarm_Not_ReTriggered_While_Active()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[] { new AlarmDef { Id = "A1", TagName = "P", Condition = CompareOp.Greater, Threshold = 10, Message = "Over pressure" } };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        evaluator.EvaluateSingle(defs[0], 15.0, Quality.Good);
        Assert.NotNull(evaluator.Dequeue()); // first raise

        evaluator.EvaluateSingle(defs[0], 20.0, Quality.Good);
        Assert.Null(evaluator.Dequeue()); // no re-trigger
    }

    // ─── M2 Phase 1 新增测试 ───

    /// <summary>延迟触发：条件满足但未超过 DelayMs 不触发，超过后触发</summary>
    [Fact]
    public void Alarm_DelayTrigger_OnlyAfterDelayElapsed()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A1", TagName = "Temp", Condition = CompareOp.Greater,
            Threshold = 50, DelayMs = 500, Message = "Delayed alarm"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 首次触发条件满足，但延迟未到
        evaluator.EvaluateSingle(def, 55.0, Quality.Good, t0);
        Assert.Null(evaluator.Dequeue());

        // 200ms 后仍不触发
        evaluator.EvaluateSingle(def, 55.0, Quality.Good, t0.AddMilliseconds(200));
        Assert.Null(evaluator.Dequeue());

        // 500ms 后条件仍满足 → 触发
        evaluator.EvaluateSingle(def, 55.0, Quality.Good, t0.AddMilliseconds(500));
        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal(AlarmEventType.Raised, evt!.Type);
    }

    /// <summary>延迟触发：条件在延迟到期前恢复，不触发</summary>
    [Fact]
    public void Alarm_DelayTrigger_CancelledWhenRestored()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A2", TagName = "Pres", Condition = CompareOp.Greater,
            Threshold = 100, DelayMs = 1000, Message = "Over pressure"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 条件满足
        evaluator.EvaluateSingle(def, 120.0, Quality.Good, t0);
        Assert.Null(evaluator.Dequeue());

        // 500ms 后条件恢复——延迟取消
        evaluator.EvaluateSingle(def, 80.0, Quality.Good, t0.AddMilliseconds(500));
        Assert.Null(evaluator.Dequeue());

        // 再次满足
        evaluator.EvaluateSingle(def, 120.0, Quality.Good, t0.AddMilliseconds(600));
        Assert.Null(evaluator.Dequeue());

        // 超过延迟后触发
        evaluator.EvaluateSingle(def, 120.0, Quality.Good, t0.AddMilliseconds(1600));
        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal(AlarmEventType.Raised, evt!.Type);
    }

    /// <summary>死区/回差清除：值在回差内不清除</summary>
    [Fact]
    public void Alarm_Deadband_PreventsBounceClearing()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A3", TagName = "Temp", Condition = CompareOp.Greater,
            Threshold = 50, Deadband = 2, Message = "Hi temp deadband"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        // 触发
        evaluator.EvaluateSingle(def, 55.0, Quality.Good);
        var raised = evaluator.Dequeue();
        Assert.NotNull(raised);

        // 仅降到 49（50-2=48 才是清除界限）→ 不清除
        evaluator.EvaluateSingle(def, 49.0, Quality.Good);
        Assert.Null(evaluator.Dequeue());

        // 降到 48（≤ 50-2）→ 清除
        evaluator.EvaluateSingle(def, 48.0, Quality.Good);
        var cleared = evaluator.Dequeue();
        Assert.NotNull(cleared);
        Assert.Equal(AlarmEventType.Cleared, cleared!.Type);
    }

    /// <summary>死区对 Less 条件（反向）</summary>
    [Fact]
    public void Alarm_Deadband_LessCondition()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A4", TagName = "Level", Condition = CompareOp.Less,
            Threshold = 10, Deadband = 1, Message = "Low level"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        // 触发
        evaluator.EvaluateSingle(def, 8.0, Quality.Good);
        Assert.NotNull(evaluator.Dequeue());

        // 回到 10（< 10+1=11，仍在死区内）→ 不清除
        evaluator.EvaluateSingle(def, 10.0, Quality.Good);
        Assert.Null(evaluator.Dequeue());

        // 回到 11（≥ 10+1=11）→ 清除
        evaluator.EvaluateSingle(def, 11.0, Quality.Good);
        Assert.NotNull(evaluator.Dequeue());
    }

    /// <summary>确认报警</summary>
    [Fact]
    public void Alarm_Ack_SingleAlarm()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A5", TagName = "Speed", Condition = CompareOp.Greater,
            Threshold = 100, Message = "Over speed"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        // 触发
        evaluator.EvaluateSingle(def, 150.0, Quality.Good);
        evaluator.Dequeue(); // consume raised

        // 确认
        var ok = evaluator.Ack("A5", "operator1");
        Assert.True(ok);
        var ackedEvt = evaluator.Dequeue();
        Assert.NotNull(ackedEvt);
        Assert.Equal(AlarmEventType.Acknowledged, ackedEvt!.Type);
        Assert.Equal("operator1", ackedEvt.Operator);

        // 重复确认返回 false
        var ok2 = evaluator.Ack("A5", "operator1");
        Assert.False(ok2);
    }

    /// <summary>未触发的报警无法确认</summary>
    [Fact]
    public void Alarm_Ack_NonActiveAlarm_Fails()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef { Id = "A6", TagName = "X", Condition = CompareOp.Greater, Threshold = 10 };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        var ok = evaluator.Ack("A6", "op");
        Assert.False(ok);
    }

    /// <summary>全部确认</summary>
    [Fact]
    public void Alarm_AckAll()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[]
        {
            new AlarmDef { Id = "A1", TagName = "T1", Condition = CompareOp.Greater, Threshold = 50 },
            new AlarmDef { Id = "A2", TagName = "T2", Condition = CompareOp.Greater, Threshold = 60 },
        };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        evaluator.EvaluateSingle(defs[0], 55.0, Quality.Good);
        evaluator.EvaluateSingle(defs[1], 65.0, Quality.Good);
        Assert.NotNull(evaluator.Dequeue()); // A1 raised
        Assert.NotNull(evaluator.Dequeue()); // A2 raised

        var count = evaluator.AckAll("admin");
        Assert.Equal(2, count);
    }

    /// <summary>禁用报警不触发</summary>
    [Fact]
    public void Alarm_Disabled_NotTriggered()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "A7", TagName = "Temp", Condition = CompareOp.Greater,
            Threshold = 50, Enabled = false, Message = "Should not fire"
        };
        var defs = new[] { def };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        evaluator.EvaluateSingle(def, 100.0, Quality.Good);
        Assert.Null(evaluator.Dequeue());
    }

    /// <summary>GetActiveAlarms 返回活跃报警</summary>
    [Fact]
    public void Alarm_GetActiveAlarms_Works()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[]
        {
            new AlarmDef { Id = "A1", TagName = "T1", Condition = CompareOp.Greater, Threshold = 10, Priority = 3 },
            new AlarmDef { Id = "A2", TagName = "T2", Condition = CompareOp.Greater, Threshold = 20, Priority = 7 },
        };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        evaluator.EvaluateSingle(defs[0], 15.0, Quality.Good);
        evaluator.EvaluateSingle(defs[1], 25.0, Quality.Good);

        var active = evaluator.GetActiveAlarms().ToList();
        Assert.Equal(2, active.Count);
    }

    /// <summary>GetStats 统计正确</summary>
    [Fact]
    public void Alarm_GetStats_Works()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs = new[]
        {
            new AlarmDef { Id = "A1", TagName = "T1", Condition = CompareOp.Greater, Threshold = 10, Priority = 3 },
            new AlarmDef { Id = "A2", TagName = "T2", Condition = CompareOp.Greater, Threshold = 20, Priority = 7 },
        };
        var evaluator = new AlarmEvaluator(channel.Reader, defs);

        // 只触发 A1
        evaluator.EvaluateSingle(defs[0], 15.0, Quality.Good);

        var stats = evaluator.GetStats();
        Assert.Equal(1, stats.ActiveCount);
        Assert.Equal(1, stats.UnackedCount);
        Assert.Equal(0, stats.AckedCount);
        Assert.Equal(2, stats.TotalDefinitions);

        // Ack A1
        evaluator.Ack("A1", "op");
        stats = evaluator.GetStats();
        Assert.Equal(1, stats.ActiveCount);
        Assert.Equal(0, stats.UnackedCount);
        Assert.Equal(1, stats.AckedCount);
    }

    /// <summary>LoadDefinitions 热更新报警定义</summary>
    [Fact]
    public void Alarm_LoadDefinitions_HotReload()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var defs1 = new[] { new AlarmDef { Id = "A1", TagName = "X", Condition = CompareOp.Greater, Threshold = 10 } };
        var evaluator = new AlarmEvaluator(channel.Reader, defs1);

        evaluator.EvaluateSingle(defs1[0], 20.0, Quality.Good);
        Assert.NotNull(evaluator.Dequeue());

        // 热更新为新定义
        var defs2 = new[] { new AlarmDef { Id = "A2", TagName = "Y", Condition = CompareOp.Less, Threshold = 5 } };
        evaluator.LoadDefinitions(defs2);

        var stats = evaluator.GetStats();
        Assert.Equal(1, stats.TotalDefinitions);
    }

    // ─── 直接地址报警（需求1） ───

    /// <summary>GetBindingKey：变量模式返回 TagName；直接地址模式在指定 DirectDeviceId 时返回复合 key，否则返回 DirectAddress</summary>
    [Fact]
    public void AlarmDef_GetBindingKey_RoutesByDataSource()
    {
        var variableDef = new AlarmDef { DataSource = DataSourceType.Variable, TagName = "IO.Start", DirectAddress = "D100" };
        Assert.Equal("IO.Start", variableDef.GetBindingKey());

        // 未指定设备：默认设备场景退化为纯地址（与虚拟 Tag 命名一致）
        var directDef = new AlarmDef { DataSource = DataSourceType.DirectAddress, TagName = "ignored", DirectAddress = "D100" };
        Assert.Equal("D100", directDef.GetBindingKey());

        // 指定设备：复合 key，保证同名地址跨设备互不覆盖
        var multiDevDef = new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "D100", DirectDeviceId = "PLC1" };
        Assert.Equal("PLC1|D100", multiDevDef.GetBindingKey());

        // 空值时返回 null（不参与轮询匹配）
        Assert.Null(new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "" }.GetBindingKey());
    }

    /// <summary>直接地址报警：通过 BatchUpdate.TagId=DirectAddress 触发（后台常驻轮询虚拟 Tag）</summary>
    [Fact]
    public async Task Alarm_DirectAddress_TriggersViaChannel()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "DA1", DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D200", DirectDataType = DataType.Int16, DirectDeviceId = "PLC1",
            Condition = CompareOp.Greater, Threshold = 50, Message = "D200 too high"
        };
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });
        evaluator.Start();

        // 模拟 PollEngine 发布的 BatchUpdate：TagId = 虚拟 Tag 的 FullName = "device|address"（DirectDeviceId=PLC1）
        await channel.Writer.WriteAsync(new BatchUpdate("PLC1|D200", DataType.Int16, 60.0, 60.0, Quality.Good, DateTime.UtcNow));

        // 轮询等待评估器消费（固定 Task.Delay 在高负载机器上会偶发失败）
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !evaluator.GetActiveAlarms().Any(a => a.AlarmId == "DA1"))
            await Task.Delay(10);

        var active = evaluator.GetActiveAlarms().ToList();
        Assert.Contains(active, a => a.AlarmId == "DA1");
        Assert.Equal("PLC1|D200", active.First(a => a.AlarmId == "DA1").TagName); // 显示绑定 Key

        evaluator.Stop();
        channel.Writer.TryComplete();
    }

    /// <summary>直接地址报警 EvaluateSingle 直接评估也可触发</summary>
    [Fact]
    public void Alarm_DirectAddress_EvaluateSingle_Triggers()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "DA2", DataSource = DataSourceType.DirectAddress,
            DirectAddress = "M100", Condition = CompareOp.BitOn, Message = "M100 on"
        };
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });

        evaluator.EvaluateSingle(def, 1.0, Quality.Good);
        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal(AlarmEventType.Raised, evt!.Type);
        Assert.Equal("M100", evt.TagName);
    }

    // ─── 派生计算属性（UI 列显隐驱动，需求：报警定义 UX 改进） ───

    /// <summary>IsVariableSource/IsDirectSource 按 DataSource 路由。</summary>
    [Fact]
    public void AlarmDef_IsVariableSource_IsDirectSource_FollowDataSource()
    {
        var variableDef = new AlarmDef { DataSource = DataSourceType.Variable, TagName = "IO.Start" };
        Assert.True(variableDef.IsVariableSource);
        Assert.False(variableDef.IsDirectSource);

        var directDef = new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "D100" };
        Assert.False(directDef.IsVariableSource);
        Assert.True(directDef.IsDirectSource);
    }

    /// <summary>IsBoolType/IsNumericType 按条件是否为位条件（BitOn/BitOff）路由。</summary>
    [Fact]
    public void AlarmDef_IsBoolType_IsNumericType_FollowCondition()
    {
        // BitOn → 位报警（布尔）：位偏移有效
        var bitDef = new AlarmDef { Condition = CompareOp.BitOn };
        Assert.True(bitDef.IsBoolType);
        Assert.False(bitDef.IsNumericType);

        // BitOff → 位报警
        Assert.True(new AlarmDef { Condition = CompareOp.BitOff }.IsBoolType);

        // 数值比较条件 → 数值报警
        foreach (var cond in new[] { CompareOp.Greater, CompareOp.Less, CompareOp.GreaterEqual, CompareOp.LessEqual, CompareOp.Equal, CompareOp.RateOfChange })
        {
            var def = new AlarmDef { Condition = cond };
            Assert.False(def.IsBoolType);
            Assert.True(def.IsNumericType);
        }
    }

    /// <summary>派生属性不参与 JSON 序列化（打开工程/保存工程不受影响）。</summary>
    [Fact]
    public void AlarmDef_DerivedProps_NotSerialized()
    {
        var def = new AlarmDef
        {
            DataSource = DataSourceType.DirectAddress,
            Condition = CompareOp.BitOn,
            DirectAddress = "M0",
            Message = "M0 on"
        };
        var json = System.Text.Json.JsonSerializer.Serialize(def);
        Assert.DoesNotContain("IsBoolType", json);
        Assert.DoesNotContain("IsVariableSource", json);
        Assert.DoesNotContain("IsNumericType", json);
        Assert.DoesNotContain("IsDirectSource", json);
    }

    /// <summary>默认位报警（BitOn/Threshold=1/BitIndex=0）在 value=1 时触发。</summary>
    [Fact]
    public void Alarm_Eval_BitOn_DefaultCondition_Triggers()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "BIT1",
            TagName = "Ready",
            Condition = CompareOp.BitOn,
            Threshold = 1,
            BitIndex = 0,
            Message = "Ready on"
        };
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });

        // value=0（位关闭）→ 不触发
        evaluator.EvaluateSingle(def, 0.0, Quality.Good);
        Assert.Null(evaluator.Dequeue());

        // value=1（位开启）→ 触发
        evaluator.EvaluateSingle(def, 1.0, Quality.Good);
        var evt = evaluator.Dequeue();
        Assert.NotNull(evt);
        Assert.Equal(AlarmEventType.Raised, evt!.Type);
        Assert.Equal("Ready on", evt.Message);
    }

    /// <summary>位报警按位偏移判断：检查第 n 位。</summary>
    [Fact]
    public void Alarm_Eval_BitOn_WithBitIndex_ChecksSpecificBit()
    {
        var channel = Channel.CreateUnbounded<BatchUpdate>();
        var def = new AlarmDef
        {
            Id = "BIT2",
            TagName = "Status",
            Condition = CompareOp.BitOn,
            Threshold = 1,
            BitIndex = 2, // 检查第 2 位
            Message = "Bit2 on"
        };
        var evaluator = new AlarmEvaluator(channel.Reader, new[] { def });

        // 值 = 4 (二进制 100)：第 2 位为 1 → 触发
        evaluator.EvaluateSingle(def, 4.0, Quality.Good);
        var raised = evaluator.Dequeue();
        Assert.NotNull(raised);
        Assert.Equal(AlarmEventType.Raised, raised!.Type);

        // 值 = 3 (二进制 011)：第 2 位为 0 → 位条件不再满足，清除报警
        evaluator.EvaluateSingle(def, 3.0, Quality.Good);
        var cleared = evaluator.Dequeue();
        Assert.NotNull(cleared);
        Assert.Equal(AlarmEventType.Cleared, cleared!.Type);
    }

    // ─── 报警分组结构（需求2） ───

    /// <summary>Project.AllAlarms 跨全部分组展平</summary>
    [Fact]
    public void Project_AllAlarms_FlattensGroups()
    {
        var project = new Project
        {
            AlarmGroups =
            {
                new AlarmGroup { Name = "温度", Alarms = { new AlarmDef { Id = "A1", TagName = "T1" }, new AlarmDef { Id = "A2", TagName = "T2" } } },
                new AlarmGroup { Name = "压力", Alarms = { new AlarmDef { Id = "B1", TagName = "P1" } } }
            }
        };

        Assert.Equal(3, project.AllAlarms.Count());
        Assert.Equal(2, project.AlarmGroups.Count);
    }
}
