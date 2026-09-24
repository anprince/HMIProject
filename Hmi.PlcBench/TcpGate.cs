using System.Net;
using System.Net.Sockets;

namespace Hmi.PlcBench;

/// <summary>
/// 断线注入闸门：<see cref="CutAsync"/> 掐断链路，<see cref="RestoreAsync"/> 恢复。
/// 自建端点场景直接停/启服务端即可；外部端点场景用 <see cref="TcpGate"/> 代理实现（对端点零侵入）。
/// </summary>
internal interface IEndpointGate
{
    string Description { get; }
    Task CutAsync();
    Task RestoreAsync();
}

/// <summary>
/// TCP 代理闸门：本机监听一个端口转发到真实端点。
/// "掐线"= 关闭全部现存连接并拒绝新连接（等价于链路中断），"恢复"= 重新接受连接。
/// </summary>
internal sealed class TcpGate : IEndpointGate, IDisposable
{
    private readonly string _upstreamHost;
    private readonly int _upstreamPort;
    private readonly object _lock = new();
    private readonly List<TcpClient> _connections = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _cut;

    public TcpGate(int listenPort, string upstreamHost, int upstreamPort)
    {
        ListenPort = listenPort;
        _upstreamHost = upstreamHost;
        _upstreamPort = upstreamPort;
    }

    public int ListenPort { get; }

    public string Description => $"TCP 闸门 127.0.0.1:{ListenPort} → {_upstreamHost}:{_upstreamPort}";

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Loopback, ListenPort);
        _listener.Start();
        _ = AcceptLoopAsync(_cts.Token);
    }

    public Task CutAsync()
    {
        _cut = true;
        CloseAllConnections();
        return Task.CompletedTask;
    }

    public Task RestoreAsync()
    {
        _cut = false;
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }

            if (_cut)
            {
                // 掐线期间：接受后立即关闭，模拟链路不可用（客户端连接会失败，与真实断线一致）
                client.Close();
                continue;
            }

            _ = HandleConnectionAsync(client, ct);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        TcpClient upstream;
        try
        {
            upstream = new TcpClient();
            await upstream.ConnectAsync(_upstreamHost, _upstreamPort, ct).ConfigureAwait(false);
        }
        catch
        {
            client.Close();
            return;
        }

        lock (_lock)
        {
            _connections.Add(client);
            _connections.Add(upstream);
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var up = PumpAsync(client.GetStream(), upstream.GetStream(), linked.Token);
            var down = PumpAsync(upstream.GetStream(), client.GetStream(), linked.Token);

            await Task.WhenAny(up, down).ConfigureAwait(false);
            linked.Cancel();
        }
        catch { /* 链路异常即断开，无需上报 */ }
        finally
        {
            client.Close();
            upstream.Close();
            lock (_lock)
            {
                _connections.Remove(client);
                _connections.Remove(upstream);
            }
        }
    }

    private static async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken ct)
    {
        var buffer = new byte[8192];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                await to.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private void CloseAllConnections()
    {
        lock (_lock)
        {
            foreach (var connection in _connections)
            {
                try { connection.Close(); } catch { /* 已关闭 */ }
            }
            _connections.Clear();
        }
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { /* 已释放 */ }
        CloseAllConnections();
        try { _listener?.Stop(); } catch { /* 已停止 */ }
        _cts?.Dispose();
    }
}

/// <summary>自建端点闸门：停/启 XinjieServer 即断线/恢复</summary>
internal sealed class ServerHostGate : IEndpointGate
{
    private readonly ServerHost _server;
    private readonly int _port;

    public ServerHostGate(ServerHost server, int port)
    {
        _server = server;
        _port = port;
    }

    public string Description => $"自建 XinjieServer（端口 {_port}，用 ServerClose/ServerStart 注入断线）";

    public Task CutAsync()
    {
        _server.Stop();
        return Task.CompletedTask;
    }

    public Task RestoreAsync()
    {
        _server.Start(_port);
        return Task.CompletedTask;
    }
}
