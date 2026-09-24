using Hmi.Automation;
using Hmi.Core;

namespace Hmi.Tests;

public class AutomationSimInjectionTests
{
    [Fact]
    public void ResolveWriteTarget_PrefersExplicitDevicePrefix()
    {
        var (deviceId, key) = WriteTargetResolver.Resolve("dev-2|D100", defaultDeviceId: "dev-1");

        Assert.Equal("dev-2", deviceId);
        Assert.Equal("dev-2|D100", key);
    }

    [Fact]
    public void ResolveWriteTarget_PlainName_UsesDefaultDevice()
    {
        var (deviceId, key) = WriteTargetResolver.Resolve("IO.Start", defaultDeviceId: "dev-1");

        Assert.Equal("dev-1", deviceId);
        Assert.Equal("IO.Start", key);
    }

    [Fact]
    public void ResolveSimBehavior_MapsKnownNames()
    {
        Assert.IsType<Hmi.Drivers.FixedBehavior>(SimBehaviorResolver.Resolve("Fixed", null, 5.0));
        Assert.IsType<Hmi.Drivers.RandomWalkBehavior>(SimBehaviorResolver.Resolve("RandomWalk", null, 5.0));
        Assert.IsType<Hmi.Drivers.IncrementBehavior>(SimBehaviorResolver.Resolve("Increment", null, 5.0));
        Assert.IsType<Hmi.Drivers.ToggleBehavior>(SimBehaviorResolver.Resolve("Toggle", null, 5.0));
        Assert.IsType<Hmi.Drivers.SineBehavior>(SimBehaviorResolver.Resolve("Sine", null, 5.0));

        var ex = Assert.Throws<ArgumentException>(() => SimBehaviorResolver.Resolve("Nope", null, 0));
        Assert.Contains("RandomWalk", ex.Message);   // 错误信息要列出可用取值
    }

    [Fact]
    public void ResolveSimBehavior_FixedKeepsCurrentValue()
    {
        var behavior = (Hmi.Drivers.FixedBehavior)SimBehaviorResolver.Resolve("Fixed", null, 42.0);

        Assert.Equal(42.0, Convert.ToDouble(behavior.NextValue(0.0, new Random(1))));
    }

    [Fact]
    public void ResolveSimBehavior_UsesParameters()
    {
        var walk = (Hmi.Drivers.RandomWalkBehavior)SimBehaviorResolver.Resolve(
            "RandomWalk", new Dictionary<string, double> { ["min"] = 10, ["max"] = 20, ["step"] = 1 }, 15.0);

        // 连续推进都应留在 [min, max] 内
        for (var i = 0; i < 50; i++)
        {
            var v = Convert.ToDouble(walk.NextValue(15.0, new Random(i)));
            Assert.InRange(v, 10, 20);
        }
    }
}
