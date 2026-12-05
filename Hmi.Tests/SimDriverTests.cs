using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Tests;

public class SimDriverTests
{
    [Fact]
    public async Task SimLink_Triggered_When_SourceTag_Matches()
    {
        var sim = new SimDriver("Sim1");
        await sim.ConnectAsync();
        sim.Register("Motor_Run", 0, new ToggleBehavior(10));
        sim.Register("Motor_Speed", 0.0);
        sim.Register("Flow_Rate", 0.0);

        sim.AddLink(new SimLink
        {
            SourceTag = "Motor_Run",
            Targets = new Dictionary<string, object>
            {
                ["Motor_Speed"] = 1500.0,
                ["Flow_Rate"] = 50.0
            }
        });

        // Write Motor_Run=1 to trigger linkage
        await sim.WriteAsync("Motor_Run", 1, DataType.Int16);
        sim.Tick();

        var results = await sim.ReadBatchAsync(new[]
        {
            new TagRef("Motor_Run", "Motor_Run", DataType.Int16),
            new TagRef("Motor_Speed", "Motor_Speed", DataType.Double),
            new TagRef("Flow_Rate", "Flow_Rate", DataType.Double)
        });

        Assert.Equal(1500.0, Convert.ToDouble(results[1].Raw));
        Assert.Equal(50.0, Convert.ToDouble(results[2].Raw));
    }

    [Fact]
    public async Task Tick_AutoUpdates_IncrementAndSine()
    {
        var sim = new SimDriver("Sim3");
        sim.Register("Counter", 0.0, new IncrementBehavior(1, 100));
        sim.Register("SineWave", 0.0, new SineBehavior(amplitude: 10, period: 20, offset: 50));

        sim.Tick(); // tick 1
        var r1 = await sim.ReadBatchAsync(new[]
        {
            new TagRef("Counter", "Counter", DataType.Double),
            new TagRef("SineWave", "SineWave", DataType.Double)
        });

        Assert.Equal(1.0, Convert.ToDouble(r1[0].Raw)); // increment by 1
        // offset + amplitude*sin(2π·1/20) = 50 + 10×0.309017
        Assert.Equal(53.0901699, Convert.ToDouble(r1[1].Raw), 5);

        // After 9 more ticks (10 total): counter=10，正弦走完半周期回到 offset
        for (int i = 0; i < 9; i++) sim.Tick();
        var r10 = await sim.ReadBatchAsync(new[]
        {
            new TagRef("Counter", "Counter", DataType.Double),
            new TagRef("SineWave", "SineWave", DataType.Double)
        });
        Assert.Equal(10.0, Convert.ToDouble(r10[0].Raw));
        Assert.Equal(50.0, Convert.ToDouble(r10[1].Raw), 6);
    }

    [Fact]
    public async Task RandomWalk_StaysWithinBounds()
    {
        var sim = new SimDriver("Sim4");
        sim.Register("Temp", 50.0, new RandomWalkBehavior(0, 100, 5));

        for (int i = 0; i < 100; i++)
            sim.Tick();

        var result = await sim.ReadBatchAsync(new[] { new TagRef("Temp", "Temp", DataType.Double) });
        double val = Convert.ToDouble(result[0].Raw);
        Assert.True(val >= 0 && val <= 100, $"Value {val} out of [0,100] bounds");
    }

    [Fact]
    public async Task Toggle_FlipsCorrectly()
    {
        var sim = new SimDriver("Sim5");
        sim.Register("Bit", 0, new ToggleBehavior(4)); // period=4 ticks, ON for 2, OFF for 2

        // Tick 1: _tick=1, 1%4=1 < 2 → ON (1)
        sim.Tick();
        var r = await sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) });
        Assert.Equal(1, Convert.ToInt32(r[0].Raw));

        // Tick 2: _tick=2, 2%4=2 < 2 → OFF (0)
        sim.Tick();
        r = await sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) });
        Assert.Equal(0, Convert.ToInt32(r[0].Raw));

        // Tick 3: 3%4=3 → OFF；Tick 4: 4%4=0 → 回绕后重新 ON（取模回绕的回归点）
        sim.Tick();
        r = await sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) });
        Assert.Equal(0, Convert.ToInt32(r[0].Raw));

        sim.Tick();
        r = await sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) });
        Assert.Equal(1, Convert.ToInt32(r[0].Raw));
    }

    [Fact]
    public async Task ReadBatch_ReturnsBad_ForUnknownTags()
    {
        var sim = new SimDriver("Sim6");
        sim.Register("Known", 42.0);

        var results = await sim.ReadBatchAsync(new[]
        {
            new TagRef("Known", "Known", DataType.Double),
            new TagRef("Unknown", "Unknown", DataType.Double)
        });

        Assert.Equal(Quality.Good, results[0].Quality);
        Assert.Equal(42.0, results[0].Raw);
        Assert.Equal(Quality.Bad, results[1].Quality);
    }

    [Fact]
    public async Task Write_Then_Read_ReturnsNewValue()
    {
        var sim = new SimDriver("Sim7");
        sim.Register("Val", 10.0);

        await sim.WriteAsync("Val", 99.0, DataType.Double);
        var result = await sim.ReadBatchAsync(new[] { new TagRef("Val", "Val", DataType.Double) });
        Assert.Equal(99.0, Convert.ToDouble(result[0].Raw));
    }
}
