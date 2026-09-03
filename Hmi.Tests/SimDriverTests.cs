using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Tests;

public class SimDriverTests
{
    [Fact]
    public void SimLink_Triggered_When_SourceTag_Matches()
    {
        var sim = new SimDriver("Sim1");
        sim.ConnectAsync().Wait();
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
        sim.WriteAsync("Motor_Run", 1, DataType.Int16).Wait();
        sim.Tick();

        var results = sim.ReadBatchAsync(new[]
        {
            new TagRef("Motor_Run", "Motor_Run", DataType.Int16),
            new TagRef("Motor_Speed", "Motor_Speed", DataType.Double),
            new TagRef("Flow_Rate", "Flow_Rate", DataType.Double)
        }).Result;

        Assert.Equal(1500.0, Convert.ToDouble(results[1].Raw));
        Assert.Equal(50.0, Convert.ToDouble(results[2].Raw));
    }

    [Fact]
    public void Tick_AutoUpdates_Behaviors()
    {
        var sim = new SimDriver("Sim3");
        sim.Register("Counter", 0.0, new IncrementBehavior(1, 100));
        sim.Register("SineWave", 0.0, new SineBehavior(10, 20, 50));

        sim.Tick(); // tick 1
        var r1 = sim.ReadBatchAsync(new[]
        {
            new TagRef("Counter", "Counter", DataType.Double),
            new TagRef("SineWave", "SineWave", DataType.Double)
        }).Result;

        double c1 = Convert.ToDouble(r1[0].Raw);
        Assert.Equal(1.0, c1); // increment by 1

        // After 9 more ticks (10 total), counter should be 10
        for (int i = 0; i < 9; i++) sim.Tick();
        var r10 = sim.ReadBatchAsync(new[] { new TagRef("Counter", "Counter", DataType.Double) }).Result;
        Assert.Equal(10.0, Convert.ToDouble(r10[0].Raw));
    }

    [Fact]
    public void RandomWalk_StaysWithinBounds()
    {
        var sim = new SimDriver("Sim4");
        sim.Register("Temp", 50.0, new RandomWalkBehavior(0, 100, 5));

        for (int i = 0; i < 100; i++)
            sim.Tick();

        var result = sim.ReadBatchAsync(new[] { new TagRef("Temp", "Temp", DataType.Double) }).Result;
        double val = Convert.ToDouble(result[0].Raw);
        Assert.True(val >= 0 && val <= 100, $"Value {val} out of [0,100] bounds");
    }

    [Fact]
    public void Toggle_FlipsCorrectly()
    {
        var sim = new SimDriver("Sim5");
        sim.Register("Bit", 0, new ToggleBehavior(4)); // period=4 ticks, ON for 2, OFF for 2

        // Tick 1: _tick=1, 1%4=1 < 2 → ON (1)
        sim.Tick();
        var r = sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) }).Result;
        Assert.Equal(1, Convert.ToInt32(r[0].Raw));

        // Tick 2: _tick=2, 2%4=2 < 2 → OFF (0)
        sim.Tick();
        r = sim.ReadBatchAsync(new[] { new TagRef("Bit", "Bit", DataType.Int16) }).Result;
        Assert.Equal(0, Convert.ToInt32(r[0].Raw));
    }

    [Fact]
    public void ReadBatch_ReturnsBad_ForUnknownTags()
    {
        var sim = new SimDriver("Sim6");
        sim.Register("Known", 42.0);

        var results = sim.ReadBatchAsync(new[]
        {
            new TagRef("Known", "Known", DataType.Double),
            new TagRef("Unknown", "Unknown", DataType.Double)
        }).Result;

        Assert.Equal(Quality.Good, results[0].Quality);
        Assert.Equal(42.0, results[0].Raw);
        Assert.Equal(Quality.Bad, results[1].Quality);
    }

    [Fact]
    public void Write_Then_Read_ReturnsNewValue()
    {
        var sim = new SimDriver("Sim7");
        sim.Register("Val", 10.0);

        sim.WriteAsync("Val", 99.0, DataType.Double).Wait();
        var result = sim.ReadBatchAsync(new[] { new TagRef("Val", "Val", DataType.Double) }).Result;
        Assert.Equal(99.0, Convert.ToDouble(result[0].Raw));
    }
}
