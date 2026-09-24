using System.Diagnostics;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.PlcBench;

/// <summary>矩阵中的一行实测结果</summary>
internal sealed record MatrixRow(
    string TagSet,
    int TagCount,
    int Gap,
    int MaxWords,
    long RequestsPerCycle,
    double ReadMsPerCycle,
    double P50Ms,
    double P95Ms,
    double AvgMs,
    long FailedPoints,
    long BatchCalls,
    bool ConnectedAtEnd,
    string? LastError);

/// <summary>
/// 块读合并收益矩阵：变量集 × MergeGap × 批上限，逐组合跑真实轮询（引擎 → 驱动 → 真机端点），
/// 统计"每轮协议请求数"与"每轮耗时 P50/P95"，并给出相对逐条读的请求下降倍数。
/// </summary>
internal static class BenefitMatrix
{
    public static async Task<int> RunAsync(Cli cli, string host, int port)
    {
        var tagSets = TagSetFactory.All(cli.TagCount);
        var gaps = cli.Gaps;
        var batches = cli.Batches;

        Console.WriteLine("== 块读合并收益矩阵 ==");
        Console.WriteLine($"端点：{host}:{port}  站号：{cli.Station}  驱动：{cli.PlcType}");
        Console.WriteLine($"变量集 {tagSets.Count} 组 × 间隔 {gaps.Length} 档 × 批上限 {batches.Length} 档 = {tagSets.Count * gaps.Length * batches.Length} 组合，每组预热 1 轮 + 计时 {cli.Cycles} 轮");
        Console.WriteLine();

        var rows = new List<MatrixRow>();
        foreach (var set in tagSets)
        {
            Console.WriteLine($"── {set.Name}：{set.Description} ──");
            foreach (var gap in gaps)
            {
                foreach (var maxWords in batches)
                {
                    var row = await RunOneAsync(cli, host, port, set, gap, maxWords).ConfigureAwait(false);
                    rows.Add(row);
                    PrintRow(row);
                }
            }
            Console.WriteLine();
        }

        var markdown = BuildMarkdown(rows);
        Console.WriteLine(markdown);

        if (!string.IsNullOrEmpty(cli.OutputPath))
        {
            await File.WriteAllTextAsync(cli.OutputPath, markdown).ConfigureAwait(false);
            Console.WriteLine($"已写入：{cli.OutputPath}");
        }

        var failed = rows.Sum(r => r.FailedPoints);
        Console.WriteLine(failed == 0 ? "结论：所有组合均无失败点" : $"结论：存在失败点 {failed} 个（见上表）");
        return failed == 0 ? 0 : 2;
    }

    private static async Task<MatrixRow> RunOneAsync(Cli cli, string host, int port, BenchTagSet set, int gap, int maxWords)
    {
        var config = new DeviceConfig
        {
            Id = "Bench",
            Name = "Bench",
            PlcType = cli.PlcType,
            Host = host,
            Port = port,
            TimeoutMs = cli.TimeoutMs,
            Options = { ["Station"] = cli.Station.ToString() }
        };

        await using var dm = new DeviceManager();
        var driver = new CountingDriver(new HslDeviceDriver(config), maxBlockWords: maxWords);

        // 必须走 GetOrCreateAsync：它负责建连（引擎只轮询不建连）并把配置写进 DeviceManager._configs
        await dm.GetOrCreateAsync(config, _ => driver).ConfigureAwait(false);
        if (!driver.IsConnected)
            throw new InvalidOperationException($"连接端点失败：{driver.LastError}");

        var cache = new TagCache();
        var engine = new PollEngine(dm, cache) { MergeGap = gap, ConsumerChannelCapacity = 65536 };
        var reader = engine.Subscribe();
        engine.Configure(new[]
        {
            new ScanGroup { DeviceId = "Bench", PeriodMs = cli.CyclePeriodMs, RefList = set.Refs.ToList() }
        });

        engine.Start();

        // 预热：等首轮把缓存填满，避免把建连/首轮分配算进耗时
        await WaitUntilAsync(() => cache.Snapshot().Count >= set.Refs.Length, TimeSpan.FromSeconds(30))
            .ConfigureAwait(false);

        // 再排空一个完整轮次才清零计数：否则跨 Reset 的在途批次会把上一轮的请求算进本轮
        await DrainUpdatesAsync(reader, set.Refs.Length).ConfigureAwait(false);
        driver.ResetCounters();

        var stamps = new List<double>();
        int seen = 0;
        int cycles = 0;
        var sw = Stopwatch.StartNew();
        while (cycles < cli.Cycles && sw.Elapsed < TimeSpan.FromSeconds(180))
        {
            var update = await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            _ = update;
            if (++seen % set.Refs.Length != 0)
                continue;
            cycles++;
            stamps.Add(sw.Elapsed.TotalMilliseconds);
        }
        sw.Stop();
        engine.Stop();

        // 按"实际发生过的批次数"折算每轮指标：退出计时时可能有 1 个批次已在途，用批次数比用轮次更稳
        var batches = driver.BatchCalls;
        var requestsPerCycle = batches > 0 ? driver.RequestCount / batches : driver.RequestCount;
        var readMsPerCycle = batches > 0 ? driver.BatchTotalMs / batches : 0;
        var failed = driver.FailedPoints;

        var durations = new List<double>(Math.Max(stamps.Count - 1, 1));
        for (int i = 1; i < stamps.Count; i++)
            durations.Add(stamps[i] - stamps[i - 1]);
        if (durations.Count == 0)
            durations.Add(stamps.Count > 0 ? stamps[0] : 0);
        durations.Sort();

        return new MatrixRow(
            set.Name,
            set.Refs.Length,
            gap,
            maxWords,
            requestsPerCycle,
            readMsPerCycle,
            Percentile(durations, 0.50),
            Percentile(durations, 0.95),
            durations.Average(),
            failed,
            batches,
            driver.IsConnected,
            driver.LastError);
    }

    /// <summary>从订阅通道读取 count 条更新（= 一个完整轮询批次），用于对齐计数窗口</summary>
    private static async Task DrainUpdatesAsync(System.Threading.Channels.ChannelReader<BatchUpdate> reader, int count)
    {
        for (int i = 0; i < count; i++)
            await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    /// <summary>最近秩法取分位数</summary>
    private static double Percentile(List<double> sorted, double q)
    {
        if (sorted.Count == 0) return 0;
        int index = (int)Math.Ceiling(q * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static void PrintRow(MatrixRow row)
        => Console.WriteLine(
            $"  gap={row.Gap,-2} 批上限={row.MaxWords,-3}  请求/轮 {row.RequestsPerCycle,6}  " +
            $"读取 {row.ReadMsPerCycle,7:F1} ms/轮  端到端 P50 {row.P50Ms,6:F1} / P95 {row.P95Ms,6:F1} ms  " +
            $"失败点 {row.FailedPoints,5}  连接 {(row.ConnectedAtEnd ? "在线" : "断开")}" +
            (string.IsNullOrEmpty(row.LastError) ? "" : $"  lastError={row.LastError}"));

    private static string BuildMarkdown(IReadOnlyList<MatrixRow> rows)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine();
        sb.AppendLine("| 变量集 | 变量数 | MergeGap | 字批上限 | 请求/轮 | 读取耗时/轮 (ms) | 端到端 P50 (ms) | 端到端 P95 (ms) | 失败点 | 请求下降 |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var row in rows)
        {
            // 基线 = 同一变量集、同一批上限下 MergeGap=0（全逐条读）的请求数
            var baseline = rows.First(r => r.TagSet == row.TagSet && r.MaxWords == row.MaxWords && r.Gap == 0);
            var ratio = row.RequestsPerCycle > 0 ? (double)baseline.RequestsPerCycle / row.RequestsPerCycle : 0;
            sb.AppendLine(
                $"| {row.TagSet} | {row.TagCount} | {row.Gap} | {row.MaxWords} | {row.RequestsPerCycle} | " +
                $"{row.ReadMsPerCycle:F1} | {row.P50Ms:F1} | {row.P95Ms:F1} | {row.FailedPoints} | {ratio:F2}× |");
        }

        // 端到端 P50 受扫描周期压住（每轮至少等一个周期），读取耗时才是收益的直接体现
        sb.AppendLine();
        sb.AppendLine("> 说明：端到端 P50/P95 受扫描周期下限约束（本轮 period 固定），故 Δ 不显著；");
        sb.AppendLine("> 「读取耗时/轮」= 驱动侧实际读取耗时（不含引擎调度与发布），是地址合并收益的直接体现。");

        return sb.ToString();
    }
}
