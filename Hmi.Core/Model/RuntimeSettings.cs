namespace Hmi.Core;

/// <summary>运行态参数</summary>
public sealed class RuntimeSettings
{
    public string DefaultScreenId { get; set; } = "";
    public bool KioskMode { get; set; } = true;
    public bool AutoStart { get; set; }
    public bool PasswordExit { get; set; } = true;
    public bool HideCursor { get; set; }
    public int ScreenSaverMinutes { get; set; } = 10;
    public int SessionTimeoutMinutes { get; set; } = 30;
    public string LogLevel { get; set; } = "Info";
    public string DataDirectory { get; set; } = "Data";
    public string LogDirectory { get; set; } = "Logs";

    // ─── 分层画面默认引用（降级值） ───

    /// <summary>默认底层画面 ID（中层画面未配置 BottomScreenId 时的降级值）</summary>
    public string? DefaultBottomScreenId { get; set; }

    /// <summary>默认上层画面 ID（中层画面未配置 TopScreenId 时的降级值）</summary>
    public string? DefaultTopScreenId { get; set; }

    // ─── 通信优化 ───

    /// <summary>
    /// PLC地址整段间隔(words)。同设备同寄存器类型、地址间隔≤此值的TagRef自动合并为块读取。
    /// 设为 0 禁用合并。默认 5。
    /// 对齐威纶通EBPro的"PLC地址整段间隔"机制。
    /// </summary>
    public int AddressMergeGap { get; set; } = 5;

    /// <summary>
    /// 写入抑制窗口(ms)。控件写入PLC后，在此时间窗口内轮询读回的值不会被缓存，
    /// 防止PLC尚未处理完写入时读回旧值覆盖UI。设为 0 禁用抑制。默认 300。
    /// </summary>
    public int WriteSuppressWindowMs { get; set; } = 300;

    // ─── AI Agent ───

    /// <summary>AI Agent 配置（可为 null，表示未配置）</summary>
    public AgentSettings? AgentSettings { get; set; }

    // ─── SHModbusPro ───

    /// <summary>
    /// SHModbusPro 内存区间配置。非空，默认实例即表示"默认启用 + 端口 502 + 站号 1"。
    /// 新建工程自动带默认 modbusPro 内存区间；旧工程反序列化为 null 时回退到默认实例。
    /// </summary>
    public ModbusProSettings ModbusPro { get; set; } = new();
}
