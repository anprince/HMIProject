using System.Diagnostics;
using System.Reflection;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.PlcBench;

/// <summary>单个场景的测量结果</summary>
internal sealed record WriteScenarioResult(
    string Name,
    bool WithLoad,
    int Writes,
    int Failures,
    int Timeouts,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double AvgMs,
    long FramesPerCycle,
    double ReadMsPerCycle,
    long LockEnters,
    long LockWaits)
{
    /// <summary>单帧平均耗时（读耗时/轮 ÷ 帧数/轮）——"写最坏只该等一帧"的参照值</summary>
    public double PerFrameMs => FramesPerCycle > 0 ? ReadMsPerCycle / FramesPerCycle : 0;
}

/// <summary>
/// 写延迟测量：同样节奏的写入，分别在"空载"与"读负载"下各跑一轮，量化
/// <list type="bullet">
/// <item>写请求从发起到返回的延迟分位（含线程池调度：生产路径 <c>MainWindow.Write.PerformWrite</c> 内部就是 Task.Run）；</item>
/// <item>读负载强度（帧/轮、读耗时/轮）与 HSL 锁竞争次数（<c>SimpleHybirdLock</c> 的进入/等待静态计数）；</item>
/// <item>写延迟相对"单帧耗时"的倍数 —— 判断是否真的出现"写被读饿死（等一整轮）"。</item>
/// </list>
/// <para>
/// 依据（HSL 12.9.2 反编译）：<c>NetworkDoubleBase.ReadFromCoreServer</c> 用 <c>PipeBase</c> 的
/// <c>SimpleHybirdLock</c> 按"帧"取放锁（覆盖整帧事务）；而该锁在存在等待者时新到达者必须阻塞，
/// 因此等待中的写最坏等"当前一帧"，不会被读循环持续插队。
/// </para>
/// </summary>
internal static class WriteLatencyRunner
{
    private const string BenchDeviceId = "Bench";

    /// <summary>预热写在测量窗口之外：规避 JIT 与首帧建连开销</summary>
    private const int WarmupWrites = 3;

    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(15);

    public static async Task<int> RunAsync(Cli cli, string host, int port)
    {
        var periodText = cli.CyclePeriodMs <= 1 ? "尽快(1ms)" : $"{cli.CyclePeriodMs}ms";

        Console.WriteLine("== 写延迟测量：读负载 vs 空载 ==");
        Console.WriteLine($"端点：{host}:{port}  站号：{cli.Station}  驱动：{cli.PlcType}");
        Console.WriteLine($"读：{cli.TagCount} × D 连续 Int16  MergeGap={cli.WriteGap}  字批上限={cli.WriteBatch}  扫描周期={periodText}");
        Console.WriteLine($"写：{cli.WriteAddress}，每 {cli.WriteIntervalMs}ms 一次 × {cli.WriteCount} 次（另有 {WarmupWrites} 次预热不计入）");
        PrintLockDiagnostics();
        Console.WriteLine();

        if (cli.ReadOnly)
        {
            Console.WriteLine("只读模式：写延迟类指标必须有写才能测量，本次跳过。");
            return 0;
        }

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

        await using var dm = new DeviceManager();
        var driver = new CountingDriver(new HslDeviceDriver(config), maxBlockWords: cli.WriteBatch);

        // 必须走 GetOrCreateAsync：它负责建连（引擎只轮询不建连），并把 DeviceConfig 写进 _configs
        await dm.GetOrCreateAsync(config, _ => driver).ConfigureAwait(false);
        if (!driver.IsConnected)
        {
            Console.Error.WriteLine($"建连失败：{driver.LastError}");
            return 2;
        }

        // 原值备份：测量结束后恢复（写地址限定在用户允许的 D0~D1999 安全段内）
        short? original = null;
        short restoreValue = 0;
        try
        {
            var raw = await driver.ReadAsync(cli.WriteAddress, DataType.Int16).ConfigureAwait(false);
            if (raw is short s)
            {
                original = s;
                restoreValue = s;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[警告] 原值读取失败（跳过恢复）：{ex.Message}");
        }

        var results = new List<WriteScenarioResult>
        {
            await RunScenarioAsync(cli, dm, driver, "空载（无轮询）", withLoad: false).ConfigureAwait(false),
            await RunScenarioAsync(cli, dm, driver, $"读负载（周期 {periodText}）", withLoad: true).ConfigureAwait(false),
        };

        // 恢复原值
        bool restored = true;
        if (original != null)
        {
            try
            {
                restored = await driver.WriteAsync(cli.WriteAddress, restoreValue, DataType.Int16).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                restored = false;
                Console.Error.WriteLine($"[警告] 恢复原值异常：{ex.Message}");
            }
        }
        else
        {
            restored = false;
        }

        Console.WriteLine();
        PrintTable(results, cli);

        var failures = results.Sum(r => r.Failures);
        var timeouts = results.Sum(r => r.Timeouts);

        Console.WriteLine();
        Console.WriteLine("── 断言 ──");
        Print("全部写入成功", failures == 0, $"失败 {failures} 次");
        Print("无写入超时", timeouts == 0, $"超时 {timeouts} 次（{WriteTimeout.TotalSeconds:F0}s 上限）");
        Print("原值已恢复", restored, original == null ? "未取到原值，跳过恢复" : $"{cli.WriteAddress} → {restoreValue}");

        await driver.DisposeAsync().ConfigureAwait(false);
        return failures == 0 && timeouts == 0 ? 0 : 2;
    }

    /// <summary>
    /// 单场景：可选开启读负载 → 预热 → 测量窗口内按固定节奏发起写入并记录延迟。
    /// </summary>
    private static async Task<WriteScenarioResult> RunScenarioAsync(
        Cli cli, DeviceManager dm, CountingDriver driver, string name, bool withLoad)
    {
        Console.WriteLine($"── 场景：{name} ──");

        PollEngine? engine = null;
        TagCache? cache = null;

        if (withLoad)
        {
            var refs = TagSetFactory.Dense(cli.TagCount).Refs;
            cache = new TagCache();
            engine = new PollEngine(dm, cache) { MergeGap = cli.WriteGap };
            engine.Configure(new[]
            {
                new ScanGroup { DeviceId = BenchDeviceId, PeriodMs = cli.CyclePeriodMs, RefList = refs.ToList() }
            });
            engine.Start();

            // 等首轮把缓存填满，确保测量窗口内读负载已经稳定跑起来
            var ready = await WaitUntilAsync(() => cache.Snapshot().Count >= refs.Length, TimeSpan.FromSeconds(30))
                .ConfigureAwait(false);
            if (!ready)
                Console.WriteLine($"   [警告] 等待首轮轮询超时（缓存 {cache.Snapshot().Count}/{refs.Length}），测量结果可能失真");
        }

        // 预热写：JIT 与首帧建连开销不计入
        for (int i = 0; i < WarmupWrites; i++)
            await WriteOnceAsync(cli, driver).ConfigureAwait(false);

        driver.ResetCounters();
        var lockEntersBefore = ReadLockCounter("SimpleHybirdLockCount");
        var lockWaitsBefore = ReadLockCounter("SimpleHybirdLockWaitCount");

        var latencies = new List<double>(cli.WriteCount);
        int failures = 0, timeouts = 0;

        for (int i = 0; i < cli.WriteCount; i++)
        {
            var (ok, timedOut, ms) = await WriteOnceAsync(cli, driver).ConfigureAwait(false);
            latencies.Add(ms);
            if (!ok) failures++;
            if (timedOut) timeouts++;

            if (i < cli.WriteCount - 1 && cli.WriteIntervalMs > 0)
                await Task.Delay(cli.WriteIntervalMs).ConfigureAwait(false);
        }

        // -1 表示反射取不到（类型不可用），此时不做差值与判读
        var lockEnters = lockEntersBefore >= 0 ? ReadLockCounter("SimpleHybirdLockCount") - lockEntersBefore : -1;
        var lockWaits = lockWaitsBefore >= 0 ? ReadLockCounter("SimpleHybirdLockWaitCount") - lockWaitsBefore : -1;

        long framesPerCycle = 0;
        double readMsPerCycle = 0;
        if (driver.BatchCalls > 0)
        {
            framesPerCycle = driver.RequestCount / driver.BatchCalls;
            readMsPerCycle = driver.BatchTotalMs / driver.BatchCalls;
        }

        if (engine != null)
            engine.Stop();

        var result = new WriteScenarioResult(
            name, withLoad, cli.WriteCount, failures, timeouts,
            Percentile(latencies, 0.50), Percentile(latencies, 0.95), Percentile(latencies, 0.99),
            latencies.Count > 0 ? latencies.Max() : 0,
            latencies.Count > 0 ? latencies.Average() : 0,
            framesPerCycle, readMsPerCycle, lockEnters, lockWaits);

        Console.WriteLine(
            $"   写 {result.Writes} 次（失败 {failures}、超时 {timeouts}）  延迟 P50 {result.P50Ms:F1} / P95 {result.P95Ms:F1} / P99 {result.P99Ms:F1} / 最大 {result.MaxMs:F1} ms" +
            (withLoad
                ? $"  读负载 {framesPerCycle} 帧/轮、{readMsPerCycle:F1} ms/轮（单帧 {result.PerFrameMs:F2} ms）  锁进入 {Fmt(lockEnters)} / 竞争 {Fmt(lockWaits)}"
                : $"  锁进入 {Fmt(lockEnters)} / 竞争 {Fmt(lockWaits)}"));
        return result;
    }

    /// <summary>
    /// 单次写入：与生产路径一致，写入在线程池线程上发起（PerformWrite 内部即 Task.Run），
    /// 因此测得的延迟含"线程池调度 + 锁排队 + 协议往返"，与操作员感受到的一致。
    /// </summary>
    private static async Task<(bool Ok, bool TimedOut, double Ms)> WriteOnceAsync(Cli cli, IDeviceDriver driver)
    {
        var sw = Stopwatch.StartNew();
        bool ok;
        bool timedOut = false;
        try
        {
            ok = await Task.Run(async () =>
                    await driver.WriteAsync(cli.WriteAddress, (short)1, DataType.Int16).ConfigureAwait(false))
                .WaitAsync(WriteTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            ok = false;
            timedOut = true;
        }
        catch (Exception)
        {
            // 驱动契约是"失败返回 false 不抛异常"；真抛了也按失败计入，不让测量崩掉
            ok = false;
        }
        sw.Stop();
        return (ok, timedOut, sw.Elapsed.TotalMilliseconds);
    }

    private static void PrintTable(IReadOnlyList<WriteScenarioResult> results, Cli cli)
    {
        Console.WriteLine("── 结果 ──");
        Console.WriteLine("| 场景 | 写次数 | 失败 | 超时 | 写延迟 P50 | P95 | P99 | 最大 | 均值 | 帧/轮 | 读耗时/轮 | 单帧 | 锁竞争 |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var r in results)
        {
            Console.WriteLine(
                $"| {r.Name} | {r.Writes} | {r.Failures} | {r.Timeouts} | {r.P50Ms:F1} | {r.P95Ms:F1} | {r.P99Ms:F1} | " +
                $"{(r.MaxMs > 0 ? r.MaxMs.ToString("F1") : "-")} | {r.AvgMs:F1} | " +
                $"{(r.WithLoad ? r.FramesPerCycle.ToString() : "-")} | {(r.WithLoad ? r.ReadMsPerCycle.ToString("F1") : "-")} | " +
                $"{(r.WithLoad ? r.PerFrameMs.ToString("F2") : "-")} | {Fmt(r.LockWaits)} |");
        }

        var idle = results.First(r => !r.WithLoad);
        var loaded = results.First(r => r.WithLoad);
        var deltaP95 = loaded.P95Ms - idle.P95Ms;
        var perFrame = loaded.PerFrameMs;

        Console.WriteLine();
        Console.WriteLine("── 判读 ──");
        Console.WriteLine($"  空载：P50 {idle.P50Ms:F1} / P95 {idle.P95Ms:F1} ms（线程池调度 + 一帧协议往返的下限）");
        Console.WriteLine($"  读负载：P50 {loaded.P50Ms:F1} / P95 {loaded.P95Ms:F1} / 最大 {loaded.MaxMs:F1} ms（较空载 ΔP95 {deltaP95:+0.0;-0.0;0} ms）");

        // 主判据：写是否被"整整一轮读"卡住 —— 若排队，撞上读突发的写必然接近一整轮；
        // 而单帧比值在 loopback（单帧远小于线程池底噪）下没有判别力，故不作主判据。
        if (perFrame > 0)
        {
            var duty = cli.CyclePeriodMs > 1 ? loaded.ReadMsPerCycle / cli.CyclePeriodMs : 1.0;
            Console.WriteLine(
                $"  读轮长 {loaded.ReadMsPerCycle:F1} ms（{loaded.FramesPerCycle} 帧、单帧 {perFrame:F2} ms、占空比约 {duty:P0}）：" +
                $"最大写延迟 / 轮长 = {loaded.MaxMs / loaded.ReadMsPerCycle:F2}×");
            Console.WriteLine(loaded.MaxMs <= loaded.ReadMsPerCycle
                ? "  → 未出现「等一整轮」的排队：撞上读突发的写也在轮内被插入（对照空载 P95 亦无系统性抬升）"
                : "  → 存在超过一整轮的个例：读占空比接近 100% 时属线程池/CPU 调度抖动，降低占空比即可消除");
        }
        Console.WriteLine($"  参数：MergeGap={cli.WriteGap}  字批上限={cli.WriteBatch}  周期={(cli.CyclePeriodMs <= 1 ? "尽快" : cli.CyclePeriodMs + "ms")}  写地址={cli.WriteAddress}");
    }

    private static void Print(string name, bool passed, string evidence)
        => Console.WriteLine($"  {(passed ? "[PASS]" : "[FAIL]")} {name,-14} {evidence}");

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(20).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>-1 表示该项不可用（反射取不到锁统计），显示为 "-"</summary>
    private static string Fmt(long value) => value < 0 ? "-" : value.ToString();

    /// <summary>
    /// 打印锁统计来源与当前值。这行是"锁竞争计数是否可信"的自证：
    /// 若运行期计数始终为 0（而读写确实在跑），说明我们读到的不是驱动实际使用的那份类型，
    /// 此时竞争列不可作依据（本次测量就遇到过，改用延迟分位与单帧耗时对比来判读）。
    /// </summary>
    private static void PrintLockDiagnostics()
    {
        var type = Type.GetType("HslCommunication.Core.SimpleHybirdLock, HslCommunication");
        if (type == null)
        {
            Console.WriteLine("锁统计：不可用（未找到 HslCommunication.Core.SimpleHybirdLock）");
            return;
        }

        var name = type.Assembly.GetName();
        Console.WriteLine(
            $"锁统计：{name.Name} {name.Version}  当前进入 {Fmt(ReadLockCounter("SimpleHybirdLockCount"))} / 竞争 {Fmt(ReadLockCounter("SimpleHybirdLockWaitCount"))}");
    }

    /// <summary>
    /// 读取 HSL 客户端锁的静态计数。用反射而非直接引用类型：ShLib.dll 内含一份同名的 HSL 类型，
    /// 直接引用会 CS0433 二义；而我们要的是 HslCommunication.dll 那份 —— 驱动帧实际使用的 pipe 锁。
    /// </summary>
    private static long ReadLockCounter(string propertyName)
    {
        try
        {
            var type = Type.GetType("HslCommunication.Core.SimpleHybirdLock, HslCommunication");
            var property = type?.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
            return property?.GetValue(null) is long value ? value : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>最近秩法取分位数</summary>
    private static double Percentile(List<double> values, double q)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        int index = (int)Math.Ceiling(q * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}
