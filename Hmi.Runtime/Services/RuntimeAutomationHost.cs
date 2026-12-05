using System.Windows.Threading;
using Hmi.Automation;
using Hmi.Runtime.Views;
using Microsoft.Extensions.DependencyInjection;
using NLog;

namespace Hmi.Runtime.Services;

/// <summary>
/// 运行端自动化宿主：与 Studio 侧同构，但作用于 Runtime 主窗口。
/// </summary>
/// <remarks>
/// 运行端连着真实设备，因此这里的权限边界更关键：默认关闭、只读优先，
/// 写运行时变量需显式授权（等价于把操作员的手伸到画面上）。
/// </remarks>
public sealed class RuntimeAutomationHost
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    private readonly MainWindow _window;
    private readonly Dispatcher _dispatcher;
    private AutomationMcpHost? _host;

    public RuntimeAutomationHost(MainWindow window, Dispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public MainWindow Window => _window;

    public T OnUi<T>(Func<T> f) => _dispatcher.CheckAccess() ? f() : _dispatcher.Invoke(f);

    /// <summary>启动自动化端点；未启用时直接返回 false（默认关闭）。</summary>
    public bool Start(AutomationOptions options)
    {
        if (!options.Enable)
        {
            Log.Info("[Automation] Runtime 自动化未启用（automation-settings.runtime.json 里 enable=false）");
            return false;
        }

        AutomationContext.Initialize(options);
        AutomationTokenFile.DeleteObsoleteFiles();   // 旧的单文件已废弃，留着会把 agent 引到废弃路径
        _host = AutomationMcpHost.Start(
            options.Port,
            options.Token,
            services =>
            {
                // MCP 宿主用的是自己的 WebApplication 容器，这里必须显式注册实例工具类
                services.AddSingleton(this);
                services.AddSingleton<RuntimeMcpTools>();
            },
            typeof(RuntimeMcpTools).Assembly);

        options.Port = _host.Port;
        AutomationTokenFile.Write(options, _host.Url);

        // 运行端的 Start 由 App.RunStartupSequenceAsync 在「主窗口 Show + 首帧渲染完成」之后调用，
        // 所以这里一标记就是真就绪（工程已加载）。将来若把 Start 提前到加载之前，
        // 必须同时把这条就绪语义搬走，否则 `hmi runtime --wait-ready` 会过早返回。
        AutomationTokenFile.MarkReady(AutomationRoles.Runtime, options.ProjectPath);

        Log.Info("[Automation] Runtime 已启动: {Url} pid={Pid} 连接信息={TokenFile}",
            _host.Url, Environment.ProcessId, AutomationTokenFile.PathFor(AutomationRoles.Runtime));
        return true;
    }

    public async Task StopAsync()
    {
        if (_host != null)
        {
            await _host.DisposeAsync();
            _host = null;
        }

        // 只删自己那份连接信息：运行端退出不该影响 Studio（反之亦然）。
        // Delete 内部校验文件里的 pid 是否是自己，避免删掉后来者写的内容。
        AutomationTokenFile.Delete(AutomationRoles.Runtime, Environment.ProcessId);
    }
}
