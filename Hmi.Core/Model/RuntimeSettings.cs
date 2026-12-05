namespace Hmi.Core;

/// <summary>运行态参数</summary>
public sealed class RuntimeSettings
{
    public string DefaultScreenId { get; set; } = "";

    /// <summary>工程默认数字键盘画面 Id（空 = 系统小键盘）。NumericWidget.KeypadScreenId 优先。</summary>
    public string DefaultKeypadScreenId { get; set; } = "";

    /// <summary>
    /// 运行端上次选择的界面语种（如 "zh"/"en"/"vi"）。null = 从未选择过，按
    /// <see cref="Project.DefaultLanguage"/> 启动。运行端切换语言时只改内存，
    /// 退出时随工程一起写回 .hproj，换机跟着走。
    /// </summary>
    public string? LastLanguage { get; set; }

    public bool KioskMode { get; set; } = true;

    /// <summary>
    /// 运行端是否显示标题栏+状态栏。false = 无边框全屏（两者一起隐藏），
    /// 用 Ctrl+Alt+F12 呼出系统设置窗口。默认 true：旧工程缺少该字段时保持原行为。
    /// </summary>
    public bool ShowTitleBar { get; set; } = true;

    public bool AutoStart { get; set; }
    public bool PasswordExit { get; set; } = true;
    public bool HideCursor { get; set; }
    public int ScreenSaverMinutes { get; set; } = 10;
    public int SessionTimeoutMinutes { get; set; } = 30;
    public string LogLevel { get; set; } = "Info";
    public string DataDirectory { get; set; } = "Data";
    public string LogDirectory { get; set; } = "Logs";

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

    // ─── 历史采样（历史趋势的数据来源） ───

    /// <summary>
    /// 采样记录保留天数。运行端启动时清理更早的采样记录；**≤0 表示不清理**（无限保留）。默认 30。
    /// 只作用于采样表（<see cref="SampleRecord"/>），报警历史与事件日志不受影响。
    /// </summary>
    public int SampleRetentionDays { get; set; } = 30;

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
