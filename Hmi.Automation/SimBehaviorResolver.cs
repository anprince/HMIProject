using Hmi.Drivers;

namespace Hmi.Automation;

/// <summary>把行为名解析成 SimDriver 的行为对象（供仿真注入）。</summary>
/// <remarks>
/// 与 <c>Hmi.Engine.SimSceneManager.CreateBehavior</c> 的映射保持一致（那是既有的事实标准）：
/// 参数名 min/max/step/periodTicks/amplitude/period/offset，缺省值同该处。
/// 注意 <c>FixedBehavior</c> 需要当前值作为恒定返回值，故 <paramref name="currentValue"/> 必须传入。
/// </remarks>
public static class SimBehaviorResolver
{
    private static readonly string[] KnownNames =
        { "Fixed", "RandomWalk", "Increment", "Toggle", "Sine" };

    public static SimBehavior Resolve(
        string behavior, IReadOnlyDictionary<string, double>? parameters, object currentValue)
    {
        var p = parameters ?? new Dictionary<string, double>();
        double Get(string key, double fallback) => p.TryGetValue(key, out var v) ? v : fallback;

        return behavior switch
        {
            "Fixed" => new FixedBehavior(currentValue),
            "RandomWalk" => new RandomWalkBehavior(Get("min", 0), Get("max", 100), Get("step", 1)),
            "Increment" => new IncrementBehavior(Get("step", 1), Get("max", 100)),
            "Toggle" => new ToggleBehavior((int)Get("periodTicks", 10)),
            "Sine" => new SineBehavior(Get("amplitude", 50), Get("period", 100), Get("offset", 50)),
            _ => throw new ArgumentException(
                $"未知仿真行为 '{behavior}'；可用取值: {string.Join(", ", KnownNames)}"),
        };
    }
}
