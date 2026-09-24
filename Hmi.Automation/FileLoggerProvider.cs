// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using Microsoft.Extensions.Logging;

namespace Hmi.Automation;

/// <summary>
/// MCP 宿主的极简文件日志 provider。
/// </summary>
/// <remarks>
/// 为什么不复用宿主的 NLog：MCP 宿主跑在自己的 <c>WebApplication</c> 里，日志走
/// <c>Microsoft.Extensions.Logging</c>；而宿主应用（Studio/Runtime）的 NLog 配置**不一定生效**
/// （Studio 的 nlog.config 未复制到输出目录时 NLog 全程无配置、日志静默丢弃），
/// 一旦工具内部抛异常，SDK 只回一句 "An error occurred invoking 'xxx'."，真实堆栈就此丢失。
/// 这里独立落盘到 %LOCALAPPDATA%\HmiStudio\automation.log，保证任何时候都能查到原因。
/// </remarks>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly string _path;

    public FileLoggerProvider(string path) => _path = path;

    /// <summary>MCP 宿主日志文件路径（与令牌文件同目录，便于一并定位）。</summary>
    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HmiStudio", "automation.log");

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose() { }

    private void Write(string line)
    {
        lock (_gate)
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch
            {
                // 日志写入失败绝不能影响 MCP 服务本身
            }
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _owner;
        private readonly string _category;

        public FileLogger(FileLoggerProvider owner, string category)
        {
            _owner = owner;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            var message = formatter(state, exception);
            var suffix = exception != null ? $" | {exception}" : "";
            _owner.Write($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {_category} | {message}{suffix}");
        }
    }
}
