using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using Hmi.Mcp;

// `--http-bridge`：以 stdio→HTTP 转发模式运行，把只支持 stdio 的 MCP 客户端
// 接到运行中的 Studio / Runtime 内嵌端点上（连接信息从本机角色文件读取）。
// 可用 `--role studio|runtime` 指定目标；不带时要求「唯一存活」，两端都在跑会明确报错。
if (args.Contains("--http-bridge"))
{
    return await HttpBridge.RunAsync(args);
}

// `--offline`：显式选择离线工程工具模式（与不带参数时的默认行为完全一致）。
//
// 为什么要这么一个"多余"的参数：实测 CodeBuddy 的 MCP 启动器在 args 为空时会退化到
// "命令行字符串"模式处理命令（把路径里的空格当分隔、反斜杠当转义），导致路径被截断或
// 吃掉分隔符（现象：MCP error -32000: Connection closed 加一条"不是内部或外部命令"）；
// 只要 args 非空，它就走 argv 直启路径，一切正常。因此客户端配置里显式带上本参数。
//
// 角色参数与离线模式无关：必须在这里剔除，否则会漏进 Host 的配置解析，形成无意义的配置键。
var builder = Host.CreateApplicationBuilder(StripRoleArgs(args));

// stdio 传输下 stdout 专供 JSON-RPC：日志必须重定向到 stderr，否则协议流被污染
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
return 0;

/// <summary>剔除离线模式用不到的参数（<c>--offline</c>、<c>--role X</c>、<c>--role=X</c>）。</summary>
static string[] StripRoleArgs(string[] args)
{
    var kept = new List<string>(args.Length);

    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];

        if (arg == "--offline") continue;
        if (arg == "--role") { i++; continue; }                                 // 连同取值一起跳过
        if (arg.StartsWith("--role=", StringComparison.Ordinal)) continue;

        kept.Add(arg);
    }

    return kept.ToArray();
}
