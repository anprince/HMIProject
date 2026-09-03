using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Hmi.Engine;

/// <summary>
/// NLog 程序化配置工具类——封装日志初始化、级别切换、路径设置。
/// 与静态 nlog.config 互为补充：程序化配置可在运行时动态调整。
/// </summary>
public static class NLogConfig
{
    private static readonly Lazy<LoggingConfiguration> _config = new(() =>
    {
        var cfg = new LoggingConfiguration();

        // 文件目标：按日期滚动，保留 30 个归档
        var fileTarget = new FileTarget("file")
        {
            FileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs", "${shortdate}.log"),
            Layout = "${longdate}|${level:uppercase=true}|${logger}|${message:withexception=true}",
            MaxArchiveFiles = 30,
            ArchiveAboveSize = 10_000_000,  // 10 MB
            ArchiveEvery = FileArchivePeriod.Day,
            Encoding = System.Text.Encoding.UTF8
        };
        var asyncFile = new AsyncTargetWrapper(fileTarget, 100, AsyncTargetWrapperOverflowAction.Discard);

        cfg.AddRule(LogLevel.Info, LogLevel.Fatal, asyncFile);

        return cfg;
    });

    /// <summary>获取当前日志目录</summary>
    public static string LogDirectory => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

    /// <summary>初始化 NLog（首次调用时自动执行）</summary>
    public static void Initialize(string? logDirectory = null)
    {
        var cfg = _config.Value;
        if (logDirectory == null) return;

        // 动态调整日志路径
        var fileTarget = cfg.FindTargetByName<FileTarget>("file");
        if (fileTarget != null)
            fileTarget.FileName = Path.Combine(logDirectory, "${shortdate}.log");
    }

    /// <summary>运行时切换日志级别</summary>
    public static void SetLogLevel(LogLevel level)
    {
        foreach (var rule in _config.Value.LoggingRules)
        {
            rule.DisableLoggingForLevels(LogLevel.Trace, LogLevel.Fatal);
            rule.EnableLoggingForLevels(level, LogLevel.Fatal);
        }
        LogManager.ReconfigExistingLoggers();
    }

    /// <summary>获取指定名称的 Logger 实例</summary>
    public static ILogger GetLogger(string name) => LogManager.GetLogger(name);
}
