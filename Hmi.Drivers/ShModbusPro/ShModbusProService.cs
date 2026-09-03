using System.Net.Sockets;
using Hmi.Core;
using HslCommunication.ShModbusPro;
using NLog;

namespace Hmi.Drivers;

/// <summary>
/// SHModbusPro 生命周期服务（从 Runtime MainWindow 逐字搬移，2026-09-03）：
/// 内存数据池 + 本地驱动（恒注册，DriverId=LocalMemory.DeviceId）+ 外部 ModbusTCP Server（可选）。
/// 铁律：Server 启动失败只降级为仅本地内存，绝不释放数据池——那会导致本机 Tag 读写全失效。
/// </summary>
public sealed class ShModbusProService : IShModbusProService
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    private readonly object _saveLock = new();
    private ShModbusProDataPool? _pool;
    private ShModbusProServer? _server;
    private CancellationTokenSource? _flushCts;
    private System.Threading.Timer? _flushTimer;
    private string? _dataDir;

    public event Action<string>? Degraded;

    /// <summary>基线文件路径（dataDir 下，全量）；null = 不持久化</summary>
    private string? PersistPath
        => string.IsNullOrEmpty(_dataDir) ? null : System.IO.Path.Combine(_dataDir, "modbuspro.dat");

    /// <summary>增量日志路径（dataDir 下，追加式）；null = 不持久化</summary>
    private string? DeltaPath
        => string.IsNullOrEmpty(_dataDir) ? null : System.IO.Path.Combine(_dataDir, "modbuspro.delta");

    public void Start(ModbusProSettings settings, string? dataDir, Action<IDeviceDriver> registerDriver)
    {
        if (_pool != null) return; // 已启动
        _dataDir = dataDir;

        var cfg = settings ?? new ModbusProSettings();

        try
        {
            _pool = new ShModbusProDataPool();
            Logger.Info("[SHModbusPro] 数据池已创建, Enabled={Enabled}, Port={Port}, Station={Station}",
                cfg.Enabled, cfg.Port, cfg.Station);

            // 从持久化文件恢复上次保存的内存区间（基线 dat + 增量 delta，掉电保持）
            TryLoad();

            // 注册本地驱动：本机 Tag 读写内存区间（始终启用，不依赖端口）
            // 驱动 ID 复用 Core 常量 LocalMemory.DeviceId，与 Studio 设备选择保持一致
            var driver = new ModbusProDriver(_pool, driverId: LocalMemory.DeviceId);
            registerDriver(driver);

            // 写操作产生脏块 → 防抖落盘（数据变化即写）
            _pool.DirtyChanged = ScheduleFlush;

            // 周期兜底：每 30s 若有未 flush 脏块则补一次（防防抖被持续写入饿死/漏写）
            _flushTimer = new System.Threading.Timer(
                _ => { try { FlushDelta(); } catch { } },
                null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
            // 数据池/驱动注册失败：这是本地内存核心，失败无法降级，彻底清理并记录
            Logger.Error(ex, "[SHModbusPro] 数据池初始化失败，本地内存驱动不可用");
            Stop();
            return;
        }

        // 开放端口给外部主站（由 Enabled 控制，默认开放）。
        // ⚠ 外部 ModbusTCP 设备（如 Dev1/Dev2 连 127.0.0.1:502）与本机 Server 端口冲突时，
        //   ServerStart 抛 SocketException(10048) 端口占用。此时只降级为"仅本地内存、不开外部端口"，
        //   绝不能 Stop()——那会连本地驱动正在使用的数据池一起释放，导致本机 Tag 读写全失效。
        if (cfg.Enabled)
        {
            try
            {
                _server = new ShModbusProServer(_pool, cfg.Station);
                _server.ServerStart(cfg.Port, modeTcp: true);
                Logger.Info("[SHModbusPro] 外部访问端口已开启, Port={Port}, Station={Station}", cfg.Port, cfg.Station);
            }
            catch (Exception ex)
            {
                // 仅关闭 Server，保留数据池与本地驱动（本机读写不受影响）
                try { _server?.ServerClose(); } catch { }
                _server = null;
                Logger.Warn(ex, "[SHModbusPro] 外部端口 {Port} 启动失败，已降级为仅本地内存模式（本机 Tag 读写不受影响）", cfg.Port);

                // 通知宿主：端口被占用，已降级为仅本地内存模式，本机 Tag 读写不受影响
                string hint = ex is SocketException
                    ? $"[SHModbusPro] 外部端口 {cfg.Port} 已被占用，无法开放给外部主站。\n已降级为仅本地内存模式，本机 Tag 读写不受影响。\n\n请释放端口 {cfg.Port} 或修改 SHModbusPro 端口配置后重启。"
                    : $"[SHModbusPro] 外部端口 {cfg.Port} 启动失败：{ex.Message}\n已降级为仅本地内存模式，本机 Tag 读写不受影响。";
                Degraded?.Invoke(hint);
            }
        }
        else
        {
            Logger.Info("[SHModbusPro] 仅本地内存模式，未开放外部端口");
        }
    }

    /// <summary>关闭 SHModbusPro Server，保存内存区间到文件并释放数据池（幂等）</summary>
    public void Stop()
    {
        _flushTimer?.Dispose();
        _flushTimer = null;
        _flushCts?.Cancel();
        _flushCts = null;

        try
        {
            _server?.ServerClose();
        }
        catch { /* 忽略关闭异常 */ }

        // 掉电保持：退出前全量落盘（写基线 + 清空 delta）
        TrySave();

        _server = null;
        _pool?.Dispose();
        _pool = null;
    }

    /// <summary>从持久化文件加载内存区间：先载入基线 dat，再叠加 delta 增量日志</summary>
    private void TryLoad()
    {
        if (_pool == null) return;
        var basePath = PersistPath;
        var deltaPath = DeltaPath;
        try
        {
            if (basePath != null && System.IO.File.Exists(basePath))
            {
                byte[] data = System.IO.File.ReadAllBytes(basePath);
                if (_pool.Deserialize(data))
                    System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已恢复基线 ({data.Length} 字节)");
                else
                    System.Diagnostics.Debug.WriteLine("[SHModbusPro] 基线文件无效，忽略基线");
            }

            if (deltaPath != null && System.IO.File.Exists(deltaPath))
            {
                foreach (var seg in SplitDeltaSegments(System.IO.File.ReadAllBytes(deltaPath)))
                {
                    if (!_pool.DeserializeIncremental(seg))
                    {
                        System.Diagnostics.Debug.WriteLine("[SHModbusPro] delta 段无效，忽略后续增量");
                        break;
                    }
                }
                System.Diagnostics.Debug.WriteLine("[SHModbusPro] 已叠加增量日志");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 恢复失败: {ex.Message}");
        }
    }

    /// <summary>把内存区间全量保存到基线文件，并清空 delta 日志</summary>
    private void TrySave()
    {
        if (_pool == null) return;
        var basePath = PersistPath;
        if (basePath == null) return;
        try
        {
            byte[] data = _pool.Serialize();
            System.IO.File.WriteAllBytes(basePath, data);
            var deltaPath = DeltaPath;
            if (deltaPath != null && System.IO.File.Exists(deltaPath))
                System.IO.File.Delete(deltaPath);
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已保存基线 ({data.Length} 字节)");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 保存失败: {ex.Message}");
        }
    }

    // ───────────── 增量落盘：防抖 + 周期兜底 + 基线重建 ─────────────

    /// <summary>写操作产生脏块后调用：防抖 ~500ms 后追加写 delta</summary>
    private void ScheduleFlush()
    {
        _flushCts?.Cancel();
        _flushCts = new CancellationTokenSource();
        var token = _flushCts.Token;
        _ = Task.Delay(500, token).ContinueWith(t =>
        {
            if (!t.IsCanceled) { try { FlushDelta(); } catch { } }
        }, token);
    }

    /// <summary>把当前脏块追加写入 delta；delta 过大则重建基线。返回是否发生了写盘。</summary>
    private bool FlushDelta()
    {
        if (_pool == null) return false;
        var deltaPath = DeltaPath;
        var basePath = PersistPath;
        if (deltaPath == null || basePath == null) return false;

        lock (_saveLock)
        {
            byte[]? delta = _pool.SerializeIncremental();
            if (delta == null || delta.Length == 0) return false; // 无脏块

            try
            {
                // 追加写入 delta 日志
                using (var fs = new System.IO.FileStream(deltaPath, FileMode.Append, FileAccess.Write))
                    fs.Write(delta, 0, delta.Length);

                // 若 delta 过大（超过基线一半），重建基线并清空 delta，防止日志无限膨胀
                long baseLen = System.IO.File.Exists(basePath) ? new System.IO.FileInfo(basePath).Length : 0;
                if (System.IO.File.Exists(deltaPath) && new System.IO.FileInfo(deltaPath).Length > baseLen / 2)
                    RebuildBaseline(basePath, deltaPath);

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 增量保存失败: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>重建基线（全量写 dat）并清空 delta</summary>
    private void RebuildBaseline(string basePath, string deltaPath)
    {
        if (_pool == null) return;
        try
        {
            byte[] full = _pool.Serialize();
            System.IO.File.WriteAllBytes(basePath, full);
            if (System.IO.File.Exists(deltaPath))
                System.IO.File.Delete(deltaPath);
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 已重建基线 ({full.Length} 字节)，清空 delta");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SHModbusPro] 重建基线失败: {ex.Message}");
        }
    }

    /// <summary>把 delta 追加日志按段切分（每段以 DeltaMagic 开头，顺序扫描）</summary>
    private static IEnumerable<byte[]> SplitDeltaSegments(byte[] raw)
    {
        const int magic = 0x44534D50; // 与数据池 DeltaMagic 一致
        var list = new List<byte[]>();
        int i = 0;
        while (i + 12 <= raw.Length)
        {
            if (ReadI32(raw, i) != magic) break;
            int spanCount = ReadI32(raw, i + 8);
            int pos = i + 12;
            bool ok = true;
            for (int s = 0; s < spanCount; s++)
            {
                if (pos + 9 > raw.Length) { ok = false; break; }
                int len = ReadI32(raw, pos + 5);
                pos += 9 + len;
                if (pos > raw.Length) { ok = false; break; }
            }
            if (!ok) break;
            byte[] seg = new byte[pos - i];
            Buffer.BlockCopy(raw, i, seg, 0, seg.Length);
            list.Add(seg);
            i = pos;
        }
        return list;
    }

    private static int ReadI32(byte[] b, int idx)
        => (b[idx] << 24) | (b[idx + 1] << 16) | (b[idx + 2] << 8) | b[idx + 3];
}
