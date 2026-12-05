using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 运行时地址偏移解析：静态偏移、索引变量叠加、质量抖动保持上次值、不可偏移地址的回退。
/// </summary>
public class AddressOffsetResolverTests
{
    private static AddressOffsetResolver Create(
        Func<string, TagValue>? readValue = null,
        Func<Widget, PlcType?>? resolvePlcType = null,
        Func<string, string?>? resolveCacheKey = null)
        => new(
            resolveCacheKey ?? (name => name),
            readValue ?? (_ => TagValue.Bad("missing")),
            resolvePlcType ?? (_ => PlcType.XinJE));

    private static TagValue Good(string key, object? raw)
        => new(key, DataType.Int16, raw, Quality.Good, DateTime.UtcNow);

    [Fact]
    public void Apply_StaticOffset_ShiftsByElementWidth()
    {
        var resolver = Create();
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectAddressOffset = 2,
            DirectDataType = DataType.Int16,
        };

        Assert.True(resolver.Apply(w, out var error));
        Assert.Null(error);
        Assert.Equal("D102", w.EffectiveDirectAddress);
        Assert.Equal("D102", w.GetBindingKey());

        // 地址没变 → 不应该触发扫描组重建
        Assert.False(resolver.Apply(w, out _));
    }

    [Fact]
    public void Apply_FloatType_StepsTwoWords()
    {
        var resolver = Create();
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectAddressOffset = 1,
            DirectDataType = DataType.Float,
        };

        resolver.Apply(w, out _);
        Assert.Equal("D102", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_SiemensDevice_UsesByteAddressing()
    {
        var resolver = Create(resolvePlcType: _ => PlcType.Siemens);
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "MW100",
            DirectAddressOffset = 1,
            DirectDataType = DataType.Int16,
        };

        resolver.Apply(w, out _);
        Assert.Equal("MW102", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_IndexVariable_MovesAddressAndReportsChange()
    {
        var values = new Dictionary<string, object?> { ["参数.索引"] = 0 };
        var resolver = Create(
            resolveCacheKey: name => values.ContainsKey(name) ? name : null,
            readValue: key => values[key] is { } v ? Good(key, v) : TagValue.Bad(key));

        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D200",
            DirectAddressOffsetTag = "参数.索引",
            DirectDataType = DataType.Int16,
        };

        Assert.False(resolver.Apply(w, out _));  // 首次解析：0 + 0，地址与基址相同 → 不算变化
        Assert.Equal("D200", w.EffectiveDirectAddress);

        values["参数.索引"] = 3;
        Assert.True(resolver.Apply(w, out _));   // 索引变 → 地址变
        Assert.Equal("D203", w.EffectiveDirectAddress);

        Assert.False(resolver.Apply(w, out _));  // 索引没变 → 不重建
        Assert.Equal("D203", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_IndexQualityBad_KeepsLastIndex()
    {
        var values = new Dictionary<string, object?> { ["参数.索引"] = 5 };
        var resolver = Create(
            resolveCacheKey: name => name,
            readValue: key => values[key] is { } v ? Good(key, v) : TagValue.CommError(key));

        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D200",
            DirectAddressOffsetTag = "参数.索引",
        };

        resolver.Apply(w, out _);
        Assert.Equal("D205", w.EffectiveDirectAddress);

        // 通讯抖动 → 保持上次索引，不能弹回数组首元素
        values["参数.索引"] = null;
        Assert.False(resolver.Apply(w, out _));
        Assert.Equal("D205", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_MissingIndexTag_FallsBackToZero()
    {
        var resolver = Create(resolveCacheKey: _ => null);
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D200",
            DirectAddressOffset = 1,
            DirectAddressOffsetTag = "不存在的变量",
        };

        Assert.True(resolver.Apply(w, out _));
        Assert.Equal("D201", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_UnshiftableAddress_FallsBackToBaseAndReportsError()
    {
        var resolver = Create(resolvePlcType: _ => PlcType.Siemens);
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "M0.0",
            DirectAddressOffset = 1,
            DirectDataType = DataType.Bool,
        };

        resolver.Apply(w, out var error);

        Assert.False(string.IsNullOrEmpty(error));
        Assert.Equal("M0.0", w.EffectiveDirectAddress); // 退回基地址，至少读得到值
        Assert.Equal("M0.0", w.GetBindingKey());
    }

    [Fact]
    public void Apply_RemovingOffset_RestoresBaseAddress()
    {
        var resolver = Create();
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D300",
            DirectAddressOffset = 4,
        };

        Assert.True(resolver.Apply(w, out _));
        Assert.Equal("D304", w.EffectiveDirectAddress);

        w.DirectAddressOffset = 0;
        Assert.True(resolver.Apply(w, out _));   // 地址退回基址 = 变化
        Assert.Equal("D300", w.EffectiveDirectAddress);
    }

    [Fact]
    public void Apply_VariableModeWithOffset_IsIgnored()
    {
        var resolver = Create();
        var w = new LampWidget
        {
            DataSource = DataSourceType.Variable,
            TagName = "IO.Start",
            DirectAddress = "D100",
            DirectAddressOffset = 3,
        };

        Assert.False(resolver.Apply(w, out _));
        Assert.Equal("D100", w.EffectiveDirectAddress);
        Assert.Equal("IO.Start", w.GetBindingKey());
    }

    /// <summary>
    /// 端到端（读路径）：两个同基址控件偏移 0/1 → 收集到 D100/D101 → 引擎按各自地址轮询 → 缓存键可分别取值。
    /// 这条链路任何一环用基地址，两个控件都会显示同一个值。
    /// </summary>
    [Fact]
    public async Task OffsetWidgets_PollTheirOwnShiftedAddresses()
    {
        var w0 = new LampWidget
        {
            Name = "元件0",
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectDataType = DataType.Int16,
        };
        var w1 = new LampWidget
        {
            Name = "元件1",
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectDataType = DataType.Int16,
            DirectAddressOffset = 1,
        };

        var resolver = Create(resolvePlcType: _ => PlcType.ModbusTcp);
        resolver.Apply(w0, out _);
        resolver.Apply(w1, out _);
        Assert.Equal("D101", w1.EffectiveDirectAddress);

        // 运行时的收集口径：生效地址（D100 / D101），不是基址
        var screen = new Screen { Widgets = { w0, w1 } };
        var names = Screen.GetAllReferencedTagNames(new[] { screen });
        Assert.Equal(new[] { "D100", "D101" }, names.OrderBy(n => n).ToArray());

        var cache = new TagCache();
        var dm = new DeviceManager();
        var sim = new SimDriver("PLC1");
        await sim.ConnectAsync();
        sim.Register("D100", 11.0);
        sim.Register("D101", 22.0);
        dm.Register(sim);

        var engine = new PollEngine(dm, cache) { MergeGap = 0 };
        engine.Configure(new[]
        {
            new ScanGroup
            {
                DeviceId = "PLC1",
                PeriodMs = 50,
                RefList = names
                    .Select(n => new TagRef(n, n, DataType.Int16))
                    .ToList(),
            },
        });
        engine.Start();
        await Task.Delay(150);
        engine.Stop();

        Assert.Equal(11.0, Convert.ToDouble(cache.Get("D100").Raw));
        Assert.Equal(22.0, Convert.ToDouble(cache.Get("D101").Raw));
    }
}
