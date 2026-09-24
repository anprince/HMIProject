using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.PlcBench;

/// <summary>
/// PLC 评估工具：端点协议探针 / 块读合并收益矩阵 / 读写可靠性验证（含断线注入）。
/// <para>用法见 <see cref="PrintUsage"/>；退出码 0 = 全部通过，非 0 = 有失败项，便于脚本化。</para>
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var cli = Cli.Parse(args);
            if (cli.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            using var server = new ServerHost();

            // 值守模式自带端点、常驻不退出，因此不走下面的端点解析
            if (cli.Mode == "serve") return ServeMode.Run(cli.OwnServerPort, cli.PlcType);

            var (host, port) = ResolveEndpoint(cli, server, out var endpointNote);

            return cli.Mode switch
            {
                "probe" => await RunProbeAsync(cli, host, port, endpointNote).ConfigureAwait(false),
                "matrix" => await BenefitMatrix.RunAsync(cli, host, port).ConfigureAwait(false),
                "reliability" => await RunReliabilityAsync(cli, server).ConfigureAwait(false),
                "write-latency" => await WriteLatencyRunner.RunAsync(cli, host, port).ConfigureAwait(false),
                _ => Fail($"未知模式：{cli.Mode}")
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"未处理异常：{ex}");
            return 1;
        }
    }

    private static async Task<int> RunProbeAsync(Cli cli, string host, int port, string endpointNote)
    {
        Console.WriteLine("== 端点协议探针 ==");
        Console.WriteLine($"目标：{host}:{port}  站号：{cli.Station}  驱动：{cli.PlcType}  只读：{cli.ReadOnly}");
        Console.WriteLine($"端点来源：{endpointNote}");
        Console.WriteLine();

        await using var driver = new HslDeviceDriver(BuildConfig(cli, host, port));
        var (wordAddress, bitAddress) = ProbeAddresses(cli.PlcType);
        var (ok, steps) = await EndpointProbe.RunAsync(driver, cli.ReadOnly, wordAddress, bitAddress).ConfigureAwait(false);

        PrintSteps(steps);

        Console.WriteLine();
        Console.WriteLine(ok ? "结论：PASS —— 端点与驱动协议匹配，字区/位区/写回环均可用" : "结论：FAIL —— 见上表失败项的证据");
        return ok ? 0 : 2;
    }

    /// <summary>
    /// 可靠性验证：必须经过"闸门"连接端点，才能在不断开真实端点的情况下精确注入断线。
    /// own-server 模式直接用服务端停启；外部端点模式经本机 TCP 代理转发。
    /// </summary>
    private static async Task<int> RunReliabilityAsync(Cli cli, ServerHost server)
    {
        if (cli.OwnServer)
        {
            if (!server.IsSupported)
                throw new NotSupportedException(
                    "own-server 模式需要 ShLib.dll（含 XinjieServer）。请用 -p:ShLibPath=<路径> 指定后重新构建。");

            server.Start(cli.OwnServerPort);
            // 服务端生命周期由调用方的 using var server 持有，闸门只借用其停/启能力
            var serverGate = new ServerHostGate(server, cli.OwnServerPort);
            return await ReliabilityRunner.RunAsync(cli, "127.0.0.1", cli.OwnServerPort, serverGate).ConfigureAwait(false);
        }

        var (host, port) = cli.Endpoint;
        using var tcpGate = new TcpGate(cli.GatePort, host, port);
        tcpGate.Start();
        Console.WriteLine($"已启动{tcpGate.Description}（断线注入走闸门，对真实端点零侵入）");
        return await ReliabilityRunner.RunAsync(cli, "127.0.0.1", tcpGate.ListenPort, tcpGate).ConfigureAwait(false);
    }

    /// <summary>解析实际连接目标：own-server 模式先在本地起 XinjieServer，再连本机</summary>
    private static (string Host, int Port) ResolveEndpoint(Cli cli, ServerHost server, out string note)
    {
        if (!cli.OwnServer)
        {
            note = $"外部端点（{cli.Endpoint.Host}:{cli.Endpoint.Port}）";
            return cli.Endpoint;
        }

        if (!server.IsSupported)
            throw new NotSupportedException(
                "own-server 模式需要 ShLib.dll（含 XinjieServer）。请用 -p:ShLibPath=<路径> 指定后重新构建。");

        server.Start(cli.OwnServerPort);
        note = $"自建 XinjieServer（端口 {cli.OwnServerPort}，可用 ServerClose/ServerStart 注入断线）";
        return ("127.0.0.1", cli.OwnServerPort);
    }

    private static DeviceConfig BuildConfig(Cli cli, string host, int port) => new()
    {
        Id = "Bench",
        Name = "Bench",
        PlcType = cli.PlcType,
        Host = host,
        Port = port,
        TimeoutMs = cli.TimeoutMs,
        Options = { ["Station"] = cli.Station.ToString() }
    };

    private static void PrintSteps(IReadOnlyList<ProbeStep> steps)
    {
        var width = steps.Count == 0 ? 10 : steps.Max(s => s.Name.Length);
        foreach (var step in steps)
            Console.WriteLine($"{(step.Passed ? "[PASS]" : "[FAIL]")} {step.Name.PadRight(width)}  {step.Evidence}");
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            Hmi.PlcBench —— HMI 运行端 PLC 评估工具

            用法：dotnet run [--project Hmi.PlcBench/Hmi.PlcBench.csproj] [-- <模式>] [选项]

            模式：
              probe          端点协议探针（建连/字区/位区/写回环），默认模式
              matrix         块读合并收益矩阵（变量集 × MergeGap × 批上限）
              reliability    读写可靠性验证（含断线注入，≤5 分钟）
              write-latency  写延迟测量（空载 vs 读负载，含 HSL 锁竞争计数）
             serve          值守：常驻虚拟 PLC 服务端供 HMI 连接做运行时演示（品牌由 --plc 选）
                            （内置机器仿真；stdin 命令 set/sim/state/quit）

            端点选项：
              --endpoint host:port   外部端点，默认 127.0.0.1:502
              --plc xinje|melsec|siemens|modbus
                                     驱动类型，默认 xinje（信捷内部协议）；melsec=三菱 MC、siemens=S7
              --station N            站号，默认 1
              --timeout ms           连接超时，默认 3000
              --own-server           用 XinjieServer 自建端点（需 ShLib.dll）
              --own-server-port N    自建端点端口，默认 15020

            矩阵选项：
              --tags N               连续变量集规模（其余变量集按其派生），默认 1000
              --gaps 0,1,5,20        地址整段间隔档位，默认 0,1,5,20
              --batches 120,256      字块批上限档位，默认 120,256
              --cycles N             每组合计时轮数，默认 10
              --period ms            扫描周期，默认 50
              --out file.md          把 Markdown 结果表写入文件

            可靠性选项：
              --healthy N            正常阶段时长（秒），默认 5
              --outage N             断线时长（秒），默认 20
              --recovery N           恢复等待上限（秒），默认 60
              --gate-port N          外部端点模式下 TCP 闸门监听端口，默认 15021

            写延迟选项：
              --tags N               变量集规模（连续 D0..D(n-1)），默认 1000
              --gap N                MergeGap，默认 5（生产默认值）
              --batch N              字块批上限，默认 120（信捷协议单帧上限）
              --period ms            扫描周期，1 = 尽快轮询，默认 50
              --writes N             测量用写次数，默认 30
              --write-interval ms    写间隔，默认 100
              --write-addr D1900     写地址（限 D0~D1999 安全段），默认 D1900

            通用：
              --readonly             只读模式：跳过一切写操作
              --help                 显示本帮助
            """);
    }

    /// <summary>探针用的字/位地址（按品牌；信捷与三菱都是 M 区位、D 区字，西门子是 MX 位 / MW 字）。</summary>
    private static (string Word, string Bit) ProbeAddresses(PlcType plc) => plc switch
    {
        PlcType.Siemens => ("MW0", "MX0.0"),
        _ => ("D0", "M0"),
    };
}

/// <summary>命令行参数</summary>
internal sealed record Cli
{
    public string Mode { get; init; } = "probe";
    public (string Host, int Port) Endpoint { get; init; } = ("127.0.0.1", 502);
    public PlcType PlcType { get; init; } = PlcType.XinJE;
    public int Station { get; init; } = 1;
    public int TimeoutMs { get; init; } = 3000;
    public bool OwnServer { get; init; }
    public int OwnServerPort { get; init; } = 15020;
    public bool ReadOnly { get; init; }
    public bool ShowHelp { get; init; }

    // 矩阵参数
    public int TagCount { get; init; } = 1000;
    public int[] Gaps { get; init; } = { 0, 1, 5, 20 };
    public int[] Batches { get; init; } = { 120, 256 };
    public int Cycles { get; init; } = 10;
    public int CyclePeriodMs { get; init; } = 50;
    public string? OutputPath { get; init; }

    // 可靠性参数
    public int HealthySeconds { get; init; } = 5;
    public int OutageSeconds { get; init; } = 20;
    public int RecoveryTimeoutSeconds { get; init; } = 60;
    public int GatePort { get; init; } = 15021;

    // 写延迟参数
    public int WriteGap { get; init; } = 5;
    public int WriteBatch { get; init; } = 120;
    public int WriteCount { get; init; } = 30;
    public int WriteIntervalMs { get; init; } = 100;
    public string WriteAddress { get; init; } = "D1900";

    public static Cli Parse(string[] args)
    {
        var cli = new Cli();
        var positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--endpoint":
                    cli = cli with { Endpoint = ParseEndpoint(Next(args, ref i)) };
                    break;
                case "--plc":
                    cli = cli with { PlcType = ParsePlcType(Next(args, ref i)) };
                    break;
                case "--station":
                    cli = cli with { Station = int.Parse(Next(args, ref i)) };
                    break;
                case "--timeout":
                    cli = cli with { TimeoutMs = int.Parse(Next(args, ref i)) };
                    break;
                case "--own-server":
                    cli = cli with { OwnServer = true };
                    break;
                case "--own-server-port":
                    cli = cli with { OwnServerPort = int.Parse(Next(args, ref i)) };
                    break;
                case "--tags":
                    cli = cli with { TagCount = int.Parse(Next(args, ref i)) };
                    break;
                case "--gaps":
                    cli = cli with { Gaps = ParseIntList(Next(args, ref i)) };
                    break;
                case "--batches":
                    cli = cli with { Batches = ParseIntList(Next(args, ref i)) };
                    break;
                case "--cycles":
                    cli = cli with { Cycles = int.Parse(Next(args, ref i)) };
                    break;
                case "--period":
                    cli = cli with { CyclePeriodMs = int.Parse(Next(args, ref i)) };
                    break;
                case "--out":
                    cli = cli with { OutputPath = Next(args, ref i) };
                    break;
                case "--healthy":
                    cli = cli with { HealthySeconds = int.Parse(Next(args, ref i)) };
                    break;
                case "--outage":
                    cli = cli with { OutageSeconds = int.Parse(Next(args, ref i)) };
                    break;
                case "--recovery":
                    cli = cli with { RecoveryTimeoutSeconds = int.Parse(Next(args, ref i)) };
                    break;
                case "--gate-port":
                    cli = cli with { GatePort = int.Parse(Next(args, ref i)) };
                    break;
                case "--gap":
                    cli = cli with { WriteGap = int.Parse(Next(args, ref i)) };
                    break;
                case "--batch":
                    cli = cli with { WriteBatch = int.Parse(Next(args, ref i)) };
                    break;
                case "--writes":
                    cli = cli with { WriteCount = int.Parse(Next(args, ref i)) };
                    break;
                case "--write-interval":
                    cli = cli with { WriteIntervalMs = int.Parse(Next(args, ref i)) };
                    break;
                case "--write-addr":
                    cli = cli with { WriteAddress = Next(args, ref i) };
                    break;
                case "--readonly":
                    cli = cli with { ReadOnly = true };
                    break;
                case "--help":
                case "-h":
                    cli = cli with { ShowHelp = true };
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException($"未知参数：{arg}");
                    positionals.Add(arg);
                    break;
            }
        }

        if (positionals.Count > 0)
            cli = cli with { Mode = positionals[0].ToLowerInvariant() };

        return cli;
    }

    private static string Next(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"参数 {args[i]} 缺少取值");
        return args[++i];
    }

    private static (string, int) ParseEndpoint(string value)
    {
        var parts = value.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var port))
            throw new ArgumentException($"端点格式应为 host:port，实际为 {value}");
        return (parts[0], port);
    }

    private static int[] ParseIntList(string value)
        => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToArray();

    private static PlcType ParsePlcType(string value) => value.ToLowerInvariant() switch
    {
        "xinje" => PlcType.XinJE,
        "modbus" => PlcType.ModbusTcp,
        "melsec" or "melsecmc" or "fx5u" => PlcType.MelsecFx5u,
        "siemens" or "s7" => PlcType.Siemens,
        _ => throw new ArgumentException($"暂不支持的驱动类型：{value}（可选 xinje / modbus / melsec / siemens）")
    };
}
