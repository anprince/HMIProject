using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 块读合并的端到端总闸：同一变量集在 <b>MergeGap=0（全透传）</b> 与 <b>MergeGap&gt;0（合并块读）</b>
/// 下读回的值必须逐点一致——这是禁止再退化的红线。
/// <para>
/// 用 <see cref="FakePlcDriver"/> 模拟一台字/位分区的 PLC：D 区按字读写、M 区必须走位读
/// （对位区做字读返回 Bad，与信捷内部协议一致），从而让"位区被并入字块""带间隔解码错位"都能被测出来。
/// </para>
/// </summary>
public class MergeEndToEndTests
{
    private static readonly TagRef[] Refs =
    {
        new("D0", "D0", DataType.Int16),
        new("D1", "D1", DataType.Int16),
        new("D2", "D2", DataType.Int32),
        new("D6", "D6", DataType.Double),
        new("D12", "D12", DataType.Int16),
        new("D15", "D15", DataType.Int16),
        new("M0", "M0", DataType.Bool),
        new("M1", "M1", DataType.Bool),
        new("M7", "M7", DataType.Bool),
    };

    private static async Task<TagValue[]> ReadAsync(IDeviceDriver driver, MergeOptions options)
    {
        var (merged, origToMerged, origOffset) = PollEngine.MergeTagRefs(Refs, options);
        var blockResults = await driver.ReadBatchAsync(merged.ToArray());
        return PollEngine.ExpandResults(blockResults, Refs, origToMerged, origOffset, driver.Capabilities.WordOrder);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(20)]
    public async Task MergedRead_MatchesUnmergedRead(int gapThreshold)
    {
        var driver = new FakePlcDriver();

        var baseline = await ReadAsync(driver, new MergeOptions(GapThreshold: 0, MaxWords: 256, MaxBits: 256));
        var merged = await ReadAsync(driver, new MergeOptions(gapThreshold, MaxWords: 120, MaxBits: 1920, AddressBoundary: 10000));

        for (int i = 0; i < Refs.Length; i++)
        {
            Assert.Equal(Quality.Good, merged[i].Quality);
            Assert.Equal(baseline[i].Raw, merged[i].Raw);
        }
    }

    [Fact]
    public async Task MergedRead_ReducesProtocolRequests()
    {
        var driver = new FakePlcDriver();

        await ReadAsync(driver, new MergeOptions(GapThreshold: 0));
        var unmergedRequests = driver.RequestCount;

        driver.ResetCounters();
        await ReadAsync(driver, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 1920, AddressBoundary: 10000));
        var mergedRequests = driver.RequestCount;

        // 逐 ref 读 = 9 次请求；合并后 D 区 1 块 + M 区 1 块 = 2 次
        Assert.True(mergedRequests < unmergedRequests,
            $"合并后协议请求数应下降：{mergedRequests} vs {unmergedRequests}");
        Assert.Equal(2, mergedRequests);
    }

    [Fact]
    public async Task MergedRead_WithBitAreaMembers_DoesNotIssueWordReadOnBitArea()
    {
        var driver = new FakePlcDriver();

        var merged = await ReadAsync(driver, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 1920));

        Assert.DoesNotContain(merged, v => v.Quality != Quality.Good); // 位变量若被并进字块，这里会是 Bad
    }

    /// <summary>
    /// 模拟一台地址分区的 PLC：D 区 = 字区（short[]），M 区 = 位区（bool[]）。
    /// 位区的字读返回 Bad —— 与信捷内部协议一致（M/X/Y 必须走 ReadBool）。
    /// </summary>
    private sealed class FakePlcDriver : IDeviceDriver
    {
        private readonly short[] _d = new short[4096];
        private readonly bool[] _m = new bool[4096];

        public FakePlcDriver()
        {
            for (int i = 0; i < _d.Length; i++)
                _d[i] = (short)(1000 + i);
            for (int i = 0; i < _m.Length; i++)
                _m[i] = i % 2 == 0 || i == 7;
        }

        /// <summary>协议请求计数：当前驱动按 ref 逐条请求，故一个 ref 记一次</summary>
        public int RequestCount { get; private set; }

        public void ResetCounters() => RequestCount = 0;

        public string DriverId => "Fake";
        public bool IsConnected => true;
        public string? LastError => null;
        public DriverCapabilities Capabilities => new(SupportsBatchRead: true, MaxBatchSize: 256, SupportsBlockRead: true, SupportsSubscription: false);

        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<object?> ReadAsync(string address, DataType type, CancellationToken ct = default)
            => Task.FromResult<object?>(ReadSingle(address, type));

        public Task<TagValue[]> ReadBatchAsync(TagRef[] refs, CancellationToken ct = default)
        {
            RequestCount += refs.Length;
            var results = new TagValue[refs.Length];

            for (int i = 0; i < refs.Length; i++)
            {
                var r = refs[i];
                var ok = AddressParser.TryParse(r.Address, out var area, out var start);

                if (r.Length > 1 && r.DataType == DataType.Raw)
                {
                    results[i] = ok && area == "D"
                        ? new TagValue(r.TagId, DataType.Raw, ReadWords(start, r.Length), Quality.Good, DateTime.UtcNow)
                        : TagValue.Bad(r.TagId);
                }
                else if (r.Length > 1 && r.DataType == DataType.Bool)
                {
                    results[i] = ok && IsBitArea(area)
                        ? new TagValue(r.TagId, DataType.Bool, ReadBits(start, r.Length), Quality.Good, DateTime.UtcNow)
                        : TagValue.Bad(r.TagId);
                }
                else
                {
                    var value = ReadSingle(r.Address, r.DataType);
                    results[i] = value == null
                        ? TagValue.Bad(r.TagId)
                        : new TagValue(r.TagId, r.DataType, value, Quality.Good, DateTime.UtcNow);
                }
            }

            return Task.FromResult(results);
        }

        public Task<bool> WriteAsync(string address, object value, DataType type, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<int> WriteBatchAsync(TagRef[] refs, object[] values, CancellationToken ct = default)
            => Task.FromResult(refs.Length);

        private object? ReadSingle(string address, DataType type)
        {
            if (!AddressParser.TryParse(address, out var area, out var start))
                return null;

            if (type == DataType.Bool)
                return IsBitArea(area) && start < _m.Length ? _m[start] : null;

            // 字区以外的字读（例如对 M 区做 Int16 读）按协议不支持处理
            if (area != "D" || start >= _d.Length)
                return null;

            return type switch
            {
                DataType.Int16 => _d[start],
                DataType.Int32 => BitConverter.ToInt32(ReadWords(start, 2), 0),
                DataType.Double => BitConverter.ToDouble(ReadWords(start, 4), 0),
                _ => null
            };
        }

        private byte[] ReadWords(int start, int length)
        {
            var bytes = new byte[length * 2];
            for (int j = 0; j < length; j++)
                BitConverter.GetBytes(_d[start + j]).CopyTo(bytes, j * 2);
            return bytes;
        }

        private bool[] ReadBits(int start, int length)
        {
            var bits = new bool[length];
            for (int j = 0; j < length; j++)
                bits[j] = _m[start + j];
            return bits;
        }

        private static bool IsBitArea(string area) => area is "M" or "X" or "Y";
    }
}
