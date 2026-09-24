using System.Diagnostics;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.PlcBench;

/// <summary>
/// 读写可靠性验证：正常读写一致 → 断线注入（闸门掐线）→ 自动重连恢复，全程输出时间线。
/// <para>
/// 断言口径（断线期间与恢复后都必须成立）：
/// ① 写入返回 false 且不抛异常（驱动契约：失败隔离，不把断线变成异常）；
/// ② 轮询质量位首个非 Good 即为 CommError（语义统一：断线期间不再先 Bad 后 CommError）；
/// ③ 驱动判定断开（IsConnected=false）；
/// ④ 线路恢复后自动重连（无需人工干预）并回到 Good、写入重新成功。
/// </para>
/// </summary>
internal static class ReliabilityRunner
{
    private const string BenchDeviceId = "Bench";

    public static async Task<int> RunAsync(Cli cli, string host, int port, IEndpointGate gate)
    {
        var config = new DeviceConfig
        {
            Id = BenchDeviceId,
            Name = BenchDeviceId,
            PlcType = cli.PlcType,
            Host = host,
            Port = port,
            TimeoutMs = cli.TimeoutMs,
            Options = { ["Station"] = cli.Station.ToString() }
        };

        Console.WriteLine("== 读写可靠性验证（含断线注入）==");
        Console.WriteLine($"端点：{host}:{port}  站号：{cli.Station}  驱动：{cli.PlcType}");
        Console.WriteLine($"闸门：{gate.Description}");
        Console.WriteLine($"阶段：正常 {cli.HealthySeconds}s → 断线 {cli.OutageSeconds}s → 恢复等待 ≤{cli.RecoveryTimeoutSeconds}s");
        Console.WriteLine();

        await using var dm = new DeviceManager();
        var raw = new HslDeviceDriver(config);
        var driver = new CountingDriver(raw);

        // 必须走 GetOrCreateAsync 注册：它会把 DeviceConfig 写进 DeviceManager._configs，
        // 而 CheckAndReconnect 只在 _configs 命中时才启动自动重连（仅 Register(driver) 是不够的）。
        await dm.GetOrCreateAsync(config, _ => driver).ConfigureAwait(false);
        if (!driver.IsConnected)
        {
            Console.Error.WriteLine($"建连失败：{driver.LastError}");
            return 2;
        }

        // 变量集：小规模（够验证读写与质量位即可），周期 50ms
        var refs = TagSetFactory.WithBitArea(wordCount: 50, bitCount: 20).Refs;
        var cache = new TagCache();
        var engine = new PollEngine(dm, cache) { MergeGap = 5, ConsumerChannelCapacity = 4096 };
        var reader = engine.Subscribe();
        engine.Configure(new[] { new ScanGroup { DeviceId = BenchDeviceId, PeriodMs = 50, RefList = refs.ToList() } });
        engine.Start();

        var timeline = new Timeline();
        var facts = new Facts();

        // ── 阶段 A：正常读写一致 ──
        await RunHealthyPhaseAsync(driver, cache, timeline, facts, cli.HealthySeconds).ConfigureAwait(false);

        // ── 掐线 ──
        var cutAt = timeline.Mark("掐线（闸门关闭）");
        await gate.CutAsync().ConfigureAwait(false);

        // ── 阶段 B：断线期间 ──
        await RunOutagePhaseAsync(driver, cache, timeline, facts, cli.OutageSeconds).ConfigureAwait(false);

        // ── 恢复 ──
        var restoreAt = timeline.Mark("恢复（闸门重新接受连接）");
        await gate.RestoreAsync().ConfigureAwait(false);

        // ── 阶段 C：等待自动重连 ──
        var recovered = await WaitForRecoveryAsync(driver, cache, timeline, facts, cli.RecoveryTimeoutSeconds)
            .ConfigureAwait(false);

        engine.Stop();
        await driver.DisposeAsync().ConfigureAwait(false);

        PrintReport(timeline, facts, cutAt, restoreAt, recovered, driver, raw);

        var allPassed = facts.NoWriteException
                        && facts.WriteFailedDuringOutage
                        && facts.FirstNonGoodQuality == Quality.CommError
                        && facts.SawDisconnected
                        && recovered;
        Console.WriteLine();
        Console.WriteLine(allPassed ? "结论：PASS —— 断线期间失败隔离正确，恢复后自动重连并回 Good" : "结论：FAIL —— 见上表失败项");
        return allPassed ? 0 : 2;
    }

    // ─────────── 阶段实现 ───────────

    private static async Task RunHealthyPhaseAsync(IDeviceDriver driver, TagCache cache, Timeline timeline,
        Facts facts, int seconds)
    {
        Console.WriteLine($"── 阶段 A：正常读写一致（{seconds}s）──");
        var sw = Stopwatch.StartNew();
        short value = 1;
        var bit = false;

        while (sw.Elapsed.TotalSeconds < seconds)
        {
            value = (short)(value == short.MaxValue ? 1 : value + 1);
            bit = !bit;

            var okWord = await driver.WriteAsync("D0", value, DataType.Int16).ConfigureAwait(false);
            var okBit = await driver.WriteAsync("M0", bit, DataType.Bool).ConfigureAwait(false);

            var readWord = (await driver.ReadBatchAsync(new[] { new TagRef("D0", "D0", DataType.Int16) }).ConfigureAwait(false))[0];
            var readBit = (await driver.ReadBatchAsync(new[] { new TagRef("M0", "M0", DataType.Bool) }).ConfigureAwait(false))[0];

            facts.HealthyWrites++;
            if (!okWord || !okBit) facts.HealthyWriteFailures++;
            if (readWord.Raw is short rw && rw != value) facts.HealthyMismatches++;
            if (readBit.Raw is bool rb && rb != bit) facts.HealthyMismatches++;

            if (cache.Get("D0").Quality != Quality.Good)
                facts.HealthyNonGood++;

            await Task.Delay(200).ConfigureAwait(false);
        }

        timeline.Mark($"阶段 A 结束（写 {facts.HealthyWrites} 次，写失败 {facts.HealthyWriteFailures}，读回不一致 {facts.HealthyMismatches}，轮询非 Good {facts.HealthyNonGood}）");
        Console.WriteLine($"   写 {facts.HealthyWrites} 次 / 失败 {facts.HealthyWriteFailures} / 读回不一致 {facts.HealthyMismatches} / 轮询非 Good {facts.HealthyNonGood}");
    }

    private static async Task RunOutagePhaseAsync(IDeviceDriver driver, TagCache cache, Timeline timeline,
        Facts facts, int seconds)
    {
        Console.WriteLine($"── 阶段 B：断线期间（{seconds}s）──");
        var sw = Stopwatch.StartNew();
        bool firstWriteFailure = false;

        while (sw.Elapsed.TotalSeconds < seconds)
        {
            // 写必须"返回 false"而不是抛异常（失败隔离契约）
            try
            {
                var ok = await driver.WriteAsync("D0", (short)999, DataType.Int16).ConfigureAwait(false);
                if (!ok)
                {
                    facts.WriteFailedDuringOutage = true;
                    if (!firstWriteFailure)
                    {
                        firstWriteFailure = true;
                        timeline.Mark("首个写入失败（返回 false）");
                    }
                }
            }
            catch (Exception ex)
            {
                facts.NoWriteException = false;
                facts.WriteExceptionSample ??= $"{ex.GetType().Name}: {ex.Message}";
            }

            var quality = cache.Get("D0").Quality;
            if (quality != Quality.Good)
            {
                if (!facts.SawBadQuality)
                {
                    facts.SawBadQuality = true;
                    facts.FirstNonGoodQuality = quality; // 断线首现场的质量位：必须是 CommError
                    timeline.Mark($"首个非 Good 质量位（{quality}）");
                }
            }

            if (!driver.IsConnected && !facts.SawDisconnected)
            {
                facts.SawDisconnected = true;
                timeline.Mark($"驱动判定断开（{driver.LastError}）");
            }

            await Task.Delay(500).ConfigureAwait(false);
        }

        // 断线末段的单次读（稳态）——放在循环之后，避免这条诊断读占用同一条 pipe 锁、
        // 干扰"首个非 Good"的时刻测量（它自己也是一次真实请求）
        var readSw = Stopwatch.StartNew();
        var single = await driver.ReadBatchAsync(new[] { new TagRef("D0", "D0", DataType.Int16) }).ConfigureAwait(false);
        readSw.Stop();
        facts.OutageReadCount++;
        facts.OutageReadTotalMs += readSw.Elapsed.TotalMilliseconds;
        facts.FirstOutageReadMs ??= readSw.ElapsedMilliseconds;
        facts.FirstOutageReadQuality ??= single[0].Quality;

        Console.WriteLine($"   写失败观察到：{(facts.WriteFailedDuringOutage ? "是" : "否")}  非 Good 质量位：{(facts.SawBadQuality ? "是" : "否")}  判定断开：{(facts.SawDisconnected ? "是" : "否")}");
    }

    private static async Task<bool> WaitForRecoveryAsync(IDeviceDriver driver, TagCache cache, Timeline timeline,
        Facts facts, int timeoutSeconds)
    {
        Console.WriteLine($"── 阶段 C：等待自动重连（≤{timeoutSeconds}s）──");
        var sw = Stopwatch.StartNew();
        bool sawFirstGood = false;
        bool sawWriteOk = false;

        while (sw.Elapsed.TotalSeconds < timeoutSeconds)
        {
            if (!sawFirstGood && cache.Get("D0").Quality == Quality.Good)
            {
                sawFirstGood = true;
                timeline.Mark($"首个 Good 质量位（重连耗时 {sw.Elapsed.TotalSeconds:F1}s）");
            }

            if (!sawWriteOk && driver.IsConnected)
            {
                var ok = await driver.WriteAsync("D0", (short)1234, DataType.Int16).ConfigureAwait(false);
                if (ok)
                {
                    sawWriteOk = true;
                    timeline.Mark("恢复后首个写入成功");
                }
            }

            if (sawFirstGood && sawWriteOk)
            {
                Console.WriteLine($"   自动重连成功，耗时 {sw.Elapsed.TotalSeconds:F1}s");
                return true;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        Console.WriteLine($"   超时未完全恢复：Good={sawFirstGood} 写入成功={sawWriteOk}");
        return false;
    }

    private static void PrintReport(Timeline timeline, Facts facts, int cutAt, int restoreAt, bool recovered,
        CountingDriver driver, HslDeviceDriver raw)
    {
        Console.WriteLine();
        Console.WriteLine("── 事件时间线（相对掐线时刻）──");
        foreach (var (offset, label) in timeline.Events)
        {
            var tagText = offset < cutAt ? "阶段A" : offset < restoreAt ? "断线中" : "恢复后";
            Console.WriteLine($"  T{offset - cutAt,+6} ms  [{tagText}]  {label}");
        }

        Console.WriteLine();
        Console.WriteLine("── 断言 ──");
        Print("写入失败不抛异常", facts.NoWriteException, facts.WriteExceptionSample ?? "无异常");
        Print("断线期间写入返回 false", facts.WriteFailedDuringOutage, $"失败写入计数样本 = {facts.WriteFailedDuringOutage}");
        Print("断线期间首个非 Good 为 CommError", facts.FirstNonGoodQuality == Quality.CommError,
            $"首个非 Good 质量位 = {(facts.FirstNonGoodQuality?.ToString() ?? "未出现")}");
        Print("驱动判定断开", facts.SawDisconnected, "连续整批失败后置 IsConnected=false");
        Print("恢复后自动重连并回 Good", recovered, "无需人工干预");
        Print("阶段 A 读写一致", facts.HealthyMismatches == 0,
            $"写 {facts.HealthyWrites} 次，写失败 {facts.HealthyWriteFailures}，读回不一致 {facts.HealthyMismatches}");
        Print("协议请求统计", true, $"请求 {driver.RequestCount} 次 / 批次 {driver.BatchCalls} / 失败点 {driver.FailedPoints}");
        Print("断线稳态单次读耗时", true,
            $"{facts.FirstOutageReadMs} ms（质量 {facts.FirstOutageReadQuality?.ToString() ?? "未测"}）——" +
            "判定断开后应走未连接快速路径");
        Print("链路快速中止次数", raw.FailFastAborts > 0,
            $"{raw.FailFastAborts} 次（断线时批内快速中止生效；健康运行时恒为 0）");
    }

    private static void Print(string name, bool passed, string evidence)
        => Console.WriteLine($"  {(passed ? "[PASS]" : "[FAIL]")} {name,-22} {evidence}");

    private sealed class Timeline
    {
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        public List<(int OffsetMs, string Label)> Events { get; } = new();

        public int Mark(string label)
        {
            var offset = (int)_sw.ElapsedMilliseconds;
            Events.Add((offset, label));
            return offset;
        }
    }

    private sealed class Facts
    {
        public int HealthyWrites;
        public int HealthyWriteFailures;
        public int HealthyMismatches;
        public int HealthyNonGood;
        public bool WriteFailedDuringOutage;
        public bool SawBadQuality;
        public Quality? FirstNonGoodQuality;
        public bool SawDisconnected;

        // 断线期间读诊断
        public int OutageReadCount;
        public double OutageReadTotalMs;
        public long? FirstOutageReadMs;
        public Quality? FirstOutageReadQuality;
        public bool NoWriteException = true;
        public string? WriteExceptionSample;
    }
}
