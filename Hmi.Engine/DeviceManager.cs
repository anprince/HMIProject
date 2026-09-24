using System.Collections.Concurrent;
using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>设备管理器——持有驱动实例、连接/重连状态机、工厂方法</summary>
public sealed class DeviceManager : IAsyncDisposable
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly ConcurrentDictionary<string, IDeviceDriver> _drivers = new();
    private readonly ConcurrentDictionary<string, DeviceConfig> _configs = new();
    private readonly ConcurrentDictionary<string, ReconnectState> _reconnectStates = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _reconnectCts = new();
    private readonly object _createLock = new(); // B26: 保护 GetOrCreateAsync 并发创建

    /// <summary>设备连接状态变化事件</summary>
    public event Action<string, bool>? ConnectionStateChanged;

    /// <summary>注册已创建的驱动实例</summary>
    public void Register(IDeviceDriver driver)
    {
        _drivers[driver.DriverId] = driver;
        Logger.Info("Driver registered: {DriverId}", driver.DriverId);
    }

    /// <summary>获取或创建驱动（工厂模式）：如果已缓存则直接返回，否则用工厂创建并连接</summary>
    public async Task<IDeviceDriver> GetOrCreateAsync(DeviceConfig config,
        Func<DeviceConfig, IDeviceDriver> factory, CancellationToken ct = default)
    {
        if (_drivers.TryGetValue(config.Id, out var existing))
            return existing;

        // B26: lock 保护 TryGetValue→Add 区间防止并发重复创建
        IDeviceDriver driver;
        lock (_createLock)
        {
            if (_drivers.TryGetValue(config.Id, out var existing2))
                return existing2;

            _configs[config.Id] = config;
            driver = factory(config);
            _drivers[config.Id] = driver;
        }

        try
        {
            await driver.ConnectAsync(ct);
            Logger.Info("Device {DeviceId} connected via GetOrCreate", config.Id);
            ConnectionStateChanged?.Invoke(config.Id, true);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Device {DeviceId} initial connect failed, will auto-reconnect", config.Id);
            StartReconnect(config.Id, driver);
        }

        return driver;
    }

    public IDeviceDriver? Get(string id) => _drivers.TryGetValue(id, out var d) ? d : null;

    /// <summary>
    /// 更新已注册设备的配置副本（不重建驱动）。
    /// 供「仅改超时」等不影响连接目标、无需重建驱动的参数即时生效：
    /// 更新 _configs，使后续读/写与 CheckAndReconnect 触发重连时能拿到新参数。
    /// </summary>
    public void TryUpdateConfig(DeviceConfig config)
    {
        if (_configs.ContainsKey(config.Id))
            _configs[config.Id] = config;
    }

    public async Task ConnectAllAsync(CancellationToken ct = default)
    {
        foreach (var (id, driver) in _drivers)
        {
            try
            {
                await driver.ConnectAsync(ct);
                Logger.Info("Device {DeviceId} connected", id);
                ConnectionStateChanged?.Invoke(id, true);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Device {DeviceId} connect failed, will auto-reconnect", id);
                StartReconnect(id, driver);
            }
        }
    }

    public async Task DisconnectAllAsync()
    {
        foreach (var id in _reconnectCts.Keys.ToList())
            StopReconnect(id);

        foreach (var (_, driver) in _drivers)
            await driver.DisconnectAsync();
    }

    public IReadOnlyDictionary<string, bool> GetConnectionStates()
        => _drivers.ToDictionary(kv => kv.Key, kv => kv.Value.IsConnected);

    /// <summary>
    /// 按新 config 重建单个设备的驱动并重连（系统控制台修改设备连接参数后热应用）。
    /// 流程：停止旧重连循环 → 断开并释放旧驱动 → 用 factory 创建新驱动并注册 →
    /// 连接新驱动。连接成功即即时生效；失败则进入自动重连兜底并返回 false（供 UI 提示重启）。
    /// 期间该设备轮询可能短暂返回 CommError，不影响其他设备（符合失败隔离原则）。
    /// </summary>
    /// <returns>true=新驱动连接成功并即时生效；false=连接失败，已进入自动重连，需重启 Runtime 保证生效</returns>
    public async Task<bool> ReconfigureDeviceAsync(DeviceConfig config,
        Func<DeviceConfig, IDeviceDriver> factory, CancellationToken ct = default)
    {
        // 1. 停止该设备的自动重连循环，避免旧循环与新驱动竞争
        StopReconnect(config.Id);

        // 2. 断开并释放旧驱动
        if (_drivers.TryGetValue(config.Id, out var oldDriver))
        {
            try
            {
                await oldDriver.DisconnectAsync();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Device {DeviceId} disconnect during reconfigure failed", config.Id);
            }
            try
            {
                await oldDriver.DisposeAsync();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Device {DeviceId} dispose during reconfigure failed", config.Id);
            }
        }

        // 3. 用新 config 创建并注册驱动
        var newDriver = factory(config);
        _configs[config.Id] = config;
        _drivers[config.Id] = newDriver;
        Logger.Info("Device {DeviceId} driver rebuilt with new config (Host={Host}, Port={Port}, PlcType={PlcType})",
            config.Id, config.Host, config.Port, config.PlcType);

        // 4. 连接新驱动
        try
        {
            await newDriver.ConnectAsync(ct);
            if (newDriver.IsConnected)
            {
                Logger.Info("Device {DeviceId} reconfigured and connected", config.Id);
                ConnectionStateChanged?.Invoke(config.Id, true);
                return true;
            }

            Logger.Warn("Device {DeviceId} reconfigured but connect failed: {Error}, will auto-reconnect",
                config.Id, newDriver.LastError);
            StartReconnect(config.Id, newDriver);
            return false;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Device {DeviceId} reconfigure connect exception, will auto-reconnect", config.Id);
            StartReconnect(config.Id, newDriver);
            return false;
        }
    }

    /// <summary>获取设备最后一次连接错误信息（null=无错误）</summary>
    public string? GetLastError(string deviceId)
        => _drivers.TryGetValue(deviceId, out var d) ? d.LastError : null;

    // ─── 重连状态机（指数退避） ───

    private void StartReconnect(string deviceId, IDeviceDriver driver)
    {
        if (_reconnectCts.ContainsKey(deviceId)) return; // already reconnecting

        var cts = new CancellationTokenSource();
        _reconnectCts[deviceId] = cts;
        _reconnectStates[deviceId] = new ReconnectState();
        _ = ReconnectLoopAsync(deviceId, driver, cts.Token);
    }

    private void StopReconnect(string deviceId)
    {
        if (_reconnectCts.TryRemove(deviceId, out var cts))
            cts.Cancel();
        _reconnectStates.TryRemove(deviceId, out _);
    }

    /// <summary>
    /// 重连退避（毫秒）：1s、2s、4s、8s…，上限 <see cref="MaxReconnectBackoffMs"/>。
    /// 上限取 10s 而非 60s：退避过长时，线路恢复后要等满当前退避才会再试一次——
    /// 实测 60s 上限下曾出现"线路恢复后仍等 15.4s 才回 Good"，操作员无法接受。
    /// </summary>
    public static int ReconnectDelayMs(int attemptCount)
    {
        // 先把尝试次数夹到 10：1000 << 10 已远超上限，再往上算会 int 溢出
        // （原实现 1000 * (int)Math.Pow(2, attempt) 在 attempt≥31 时得到负值，
        //  Task.Delay(负值) 抛 ArgumentOutOfRangeException 并被重连循环的 catch 吞掉 →
        //  "无延迟自旋"：不重连、纯烧 CPU。10s 上限下离线约 5 分钟就会走到这一步。）
        var attempt = Math.Clamp(attemptCount, 0, 10);
        return Math.Min(1000 << attempt, MaxReconnectBackoffMs);
    }

    /// <summary>重连退避上限：离线期间最坏 10s 内必再试一次连接</summary>
    public const int MaxReconnectBackoffMs = 10_000;

    private async Task ReconnectLoopAsync(string deviceId, IDeviceDriver driver, CancellationToken ct)
    {
        var state = _reconnectStates.GetOrAdd(deviceId, _ => new ReconnectState());

        while (!ct.IsCancellationRequested && !driver.IsConnected)
        {
            try
            {
                var delay = ReconnectDelayMs(state.AttemptCount);
                Logger.Info("Device {DeviceId} reconnect attempt #{Attempt} in {Delay}ms",
                    deviceId, state.AttemptCount + 1, delay);

                await Task.Delay(delay, ct);
                await driver.ConnectAsync(ct);

                if (driver.IsConnected)
                {
                    state.AttemptCount = 0;
                    Logger.Info("Device {DeviceId} reconnected after {Attempts} attempts",
                        deviceId, state.TotalAttempts);
                    ConnectionStateChanged?.Invoke(deviceId, true);
                    // 清理重连状态，允许后续断线再次触发重连
                    _reconnectCts.TryRemove(deviceId, out _);
                    _reconnectStates.TryRemove(deviceId, out _);
                    break;
                }
                else
                {
                    Interlocked.Increment(ref state.AttemptCount);
                    Interlocked.Increment(ref state.TotalAttempts);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref state.AttemptCount);
                Interlocked.Increment(ref state.TotalAttempts);
                Logger.Debug(ex, "Device {DeviceId} reconnect attempt failed", deviceId);
            }
        }
    }

    /// <summary>检测连接断开并自动重连（由 PollEngine 每次轮询后调用）</summary>
    public void CheckAndReconnect(string deviceId, IDeviceDriver driver)
    {
        if (!driver.IsConnected && _configs.TryGetValue(deviceId, out _))
        {
            ConnectionStateChanged?.Invoke(deviceId, false);
            StartReconnect(deviceId, driver);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAllAsync();
        foreach (var (_, cts) in _reconnectCts)
            cts.Cancel();
    }

    private sealed class ReconnectState
    {
        public int AttemptCount;
        public int TotalAttempts;
    }
}
