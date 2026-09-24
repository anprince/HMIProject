using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace Hmi.Automation;

/// <summary>
/// 内嵌在本进程的 MCP HTTP 宿主（Streamable HTTP 传输）。
/// 只绑定回环地址 + Bearer 令牌鉴权；端口传 0 时由系统分配。
/// </summary>
public sealed class AutomationMcpHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private AutomationMcpHost(WebApplication app) => _app = app;

    /// <summary>实际监听端口（传 0 时由系统分配）。</summary>
    public int Port { get; private set; }

    public string Url => $"http://127.0.0.1:{Port}/mcp";

    /// <summary>启动内嵌 MCP 宿主。</summary>
    /// <param name="port">监听端口，0 = 由系统分配。</param>
    /// <param name="token">Bearer 令牌。</param>
    /// <param name="configureServices">
    /// 向 MCP 宿主的 DI 容器追加注册。**实例方法工具类必须在此注册**——MCP 宿主用的是
    /// 自己的 <c>WebApplication</c> 容器，宿主应用（Prism/DryIoc 或 Runtime 的容器）里的注册
    /// 不会自动流入；漏注册的表现是工具调用统一返回 "An error occurred invoking 'xxx'."。
    /// </param>
    /// <param name="toolAssemblies">
    /// 宿主程序集（含 <c>[McpServerToolType]</c> 包装类）。必须显式传入：
    /// 无参的 <c>WithToolsFromAssembly()</c> 只扫描「调用程序集」＝ Hmi.Automation，
    /// 而 Studio/Runtime 的工具包装类在各自的 WinExe 程序集里，不传就不会出现在 tools/list。
    /// </param>
    public static AutomationMcpHost Start(
        int port, string token,
        Action<IServiceCollection>? configureServices = null,
        params Assembly[] toolAssemblies)
    {
        var builder = WebApplication.CreateSlimBuilder();

        // WPF 宿主里不需要 ASP.NET 的日志噪音；但 Warning 及以上必须留下——
        // 工具内部抛异常时 SDK 只回一句 "An error occurred invoking 'xxx'."，真实堆栈只能靠这里的日志
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddProvider(new FileLoggerProvider(FileLoggerProvider.DefaultPath));

        builder.WebHost.ConfigureKestrel(o =>
        {
            // 硬约束：只绑回环。绝不使用 IPAddress.Any
            o.Listen(IPAddress.Loopback, port);
        });

        var mcpBuilder = builder.Services
            .AddMcpServer()
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(Tools.ProbeTools).Assembly);   // Hmi.Automation 内的工具

        // 宿主应用容器的注册不会流入这里，实例工具类必须由调用方显式注册
        configureServices?.Invoke(builder.Services);

        foreach (var assembly in toolAssemblies)
            mcpBuilder = mcpBuilder.WithToolsFromAssembly(assembly);      // 宿主程序集内的包装类

        var app = builder.Build();

        // 令牌鉴权：/health 放行（便于探测本机是否已有实例），其余一律校验
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/health"))
            {
                await ctx.Response.WriteAsync("ok");
                return;
            }

            var expected = $"Bearer {token}";
            if (!string.Equals(ctx.Request.Headers.Authorization.ToString(), expected, StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "text/plain; charset=utf-8";
                await ctx.Response.WriteAsync("自动化令牌无效：请在请求头携带 Authorization: Bearer <token>");
                return;
            }

            await next();
        });

        // 显式指定路径：MapMcp 的默认 pattern 未在 SDK 文档中承诺（实测无参调用不匹配 /mcp），
        // 而令牌文件对外公布的就是 /mcp，必须确定性一致
        app.MapMcp("/mcp");

        // WebApplication 只有 StartAsync（没有同步 Start）；
        // Studio/Runtime 在 UI 线程启动它，故此处同步等待绑定完成后再返回
        app.StartAsync().GetAwaiter().GetResult();

        var host = new AutomationMcpHost(app);
        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses;
        var first = addresses?.FirstOrDefault();
        host.Port = first != null ? new Uri(first).Port : port;
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        // WebApplication.StopAsync 的签名是 (CancellationToken)，不是 (TimeSpan)：
        // 用带超时的 CTS 保证关闭不会被长连接拖住
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await _app.StopAsync(cts.Token);
        await _app.DisposeAsync();
    }
}
