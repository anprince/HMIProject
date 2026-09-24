#if HAS_SHLIB
extern alias shlib;
using XinjieServer = shlib::HslCommunication.Profinet.XINJE.XinjieServer;
#endif

namespace Hmi.PlcBench;

/// <summary>
/// 自建信捷内部协议模拟端点（ShLib.dll 的 <c>XinjieServer</c>，用户自有扩展类）。
/// <para>
/// 断线注入即 <see cref="Stop"/> / <see cref="Start"/>：断线时刻精确可控，且对既有外部端点零侵入。
/// 未引用 ShLib.dll 时该模式不可用（项目仍可编译，只是 <see cref="IsSupported"/> 为 false）。
/// </para>
/// </summary>
internal sealed class ServerHost : IDisposable
{
#if HAS_SHLIB
    private XinjieServer? _server;
#endif

    public bool IsSupported
    {
        get
        {
#if HAS_SHLIB
            return true;
#else
            return false;
#endif
        }
    }

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }

    public void Start(int port)
    {
#if HAS_SHLIB
        _server ??= new XinjieServer();
        _server.ServerStart(port);
        Port = port;
        IsRunning = true;
#else
        throw new NotSupportedException(
            "未引用 ShLib.dll，own-server 模式不可用。请用 -p:ShLibPath=<路径> 指定后重新构建（默认查找 ShLIb\\bin\\Debug\\net8.0-windows\\ShLib.dll）");
#endif
    }

    public void Stop()
    {
#if HAS_SHLIB
        try { _server?.ServerClose(); } catch { /* 已停止 */ }
#endif
        IsRunning = false;
    }

    public void Dispose() => Stop();
}
