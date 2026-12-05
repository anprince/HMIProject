using System.Windows.Threading;
using Hmi.Automation;
using Hmi.Core;
using Hmi.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using NLog;

namespace Hmi.Studio.Services;

/// <summary>
/// Studio 侧自动化宿主：持有 MCP 端点生命周期，并提供「回到 UI 线程」的统一入口。
/// </summary>
/// <remarks>
/// Kestrel 的请求线程直接碰 WPF 对象（ViewModel/画布/控件）会引发难以复现的偶发崩溃，
/// 因此**所有**对 VM 的访问都必须经 <see cref="OnUi{T}"/> / <see cref="OnUiAsync{T}"/>。
/// </remarks>
public sealed class StudioAutomationHost
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    private readonly MainWindowViewModel _vm;
    private readonly Dispatcher _dispatcher;
    private AutomationMcpHost? _host;

    public StudioAutomationHost(MainWindowViewModel vm, Dispatcher dispatcher)
    {
        _vm = vm;
        _dispatcher = dispatcher;
    }

    public MainWindowViewModel ViewModel => _vm;

    public T OnUi<T>(Func<T> f) => _dispatcher.CheckAccess() ? f() : _dispatcher.Invoke(f);

    public Task<T> OnUiAsync<T>(Func<Task<T>> f)
        => _dispatcher.CheckAccess() ? f() : _dispatcher.InvokeAsync(f).Task.Unwrap();

    public Task OnUiAsync(Func<Task> f)
        => _dispatcher.CheckAccess() ? f() : _dispatcher.InvokeAsync(f).Task.Unwrap();

    /// <summary>在 UI 线程取当前工程引用（工具调用入口统一用它）。</summary>
    public Project? CurrentProject => OnUi(() => _vm.Project);

    /// <summary>启动自动化端点；未启用时直接返回 false（默认关闭）。</summary>
    public bool Start(AutomationOptions options)
    {
        if (!options.Enable)
        {
            Log.Info("[Automation] Studio 自动化未启用（设置中开启后可用）");
            return false;
        }

        AutomationContext.Initialize(options);
        AutomationTokenFile.DeleteObsoleteFiles();   // 旧的单文件已废弃，留着会把 agent 引到废弃路径
        _host = AutomationMcpHost.Start(
            options.Port,
            options.Token,
            services =>
            {
                // MCP 宿主用的是自己的 WebApplication 容器——Prism/DryIoc 里的注册不会流入。
                // 实例工具类必须在这里注册，否则工具调用统一返回 "An error occurred invoking 'xxx'."。
                services.AddSingleton(this);
                // 写工具直接操作 ViewModel（改工程/走撤销栈），VM 也必须在 MCP 容器里可用——
                // 只注册工具类会因构造依赖解析失败，表现为所有写工具统一返回通用错误
                services.AddSingleton(_vm);
                services.AddSingleton<StudioMcpTools>();
                services.AddSingleton<StudioMcpWriteTools>();
                services.AddSingleton<StudioMcpUserTools>();
            },
            typeof(StudioMcpTools).Assembly);

        options.Port = _host.Port;
        AutomationTokenFile.Write(options, _host.Url);

        Log.Info("[Automation] Studio 已启动: {Url} pid={Pid} 连接信息={TokenFile}",
            _host.Url, Environment.ProcessId, AutomationTokenFile.PathFor(AutomationRoles.Studio));
        return true;
    }

    public async Task StopAsync()
    {
        if (_host != null)
        {
            await _host.DisposeAsync();
            _host = null;
        }

        // 只删自己那份连接信息：Studio 退出不该影响运行端（反之亦然）。
        // Delete 内部校验文件里的 pid 是否是自己，避免删掉后来者写的内容。
        AutomationTokenFile.Delete(AutomationRoles.Studio, Environment.ProcessId);
    }
}
