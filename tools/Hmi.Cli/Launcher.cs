// UseWPF 项目的隐式 using 不含 System.IO
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Hmi.Automation;

namespace Hmi.Cli;

/// <summary>
/// 进程生命周期命令：打印连接信息、启动目标并等待「真正就绪」。
/// </summary>
/// <remarks>
/// <para>
/// 为什么需要 <c>--wait-ready</c>：Studio 的自动化端点在 <c>OnStartup</c> 里先于工程加载启动，
/// 连接信息文件在工程还没打开时就存在了。只等文件出现会让 agent 在「端点已起、工程未开」
/// 的窗口里调工具，拿到的全是空工程。真正的就绪信号由宿主侧的
/// <see cref="AutomationTokenFile.MarkReady"/> 落盘（<c>ready:true</c>）。
/// </para>
/// <para>
/// 启动时会给子进程设置 <c>HMI_AUTOMATION_FORCE=1</c>：Studio 的自动化默认关闭，不强制开启的话
/// 干净机器上这两个命令必然超时，而修复它需要人点设置——那就失去了自动化的意义。
/// 只影响本次子进程：令牌仍随机生成、仍只绑回环。
/// </para>
/// </remarks>
internal static class Launcher
{
    private const int PollIntervalMs = 200;

    public static int Status(CliArgs a)
    {
        string? role = null;
        if (!string.IsNullOrWhiteSpace(a.Role))
        {
            role = AutomationRoles.Normalize(a.Role);
            if (role is null)
                return Program.Fail(Program.ExitUsage,
                    $"未知角色 \"{a.Role}\"（只支持 {AutomationRoles.Studio} / {AutomationRoles.Runtime}）");
        }

        // 刻意不输出 Token：stdout 常被写进日志或粘进对话，令牌泄露等于把端点交出去
        var processes = AutomationTokenFile.ReadAll()
            .Where(dto => role == null || AutomationRoles.Normalize(dto.Role) == role)
            .Select(dto => new
            {
                dto.Pid,
                dto.Role,
                dto.Url,
                dto.ProjectPath,
                dto.Ready,
                dto.StartedAt,
                alive = AutomationTokenFile.IsProcessAlive(dto.Pid),
            })
            .ToArray();

        Program.WriteJson(AutomationJson.Serialize(new
        {
            ok = true,
            directory = AutomationTokenFile.DirectoryPath,
            processes,
        }));

        return Program.ExitOk;
    }

    public static int Run(CliArgs a, string role, string exeName)
    {
        var exe = ResolveExecutable(a.Exe, exeName);
        if (exe is null)
            return Program.Fail(Program.ExitIo,
                $"找不到 {exeName}.exe：先在仓库根运行 dotnet build -m:1，或用 --exe 指定完整路径");

        string? projectPath = null;
        if (!string.IsNullOrWhiteSpace(a.Project))
        {
            projectPath = Path.GetFullPath(a.Project);
            if (!File.Exists(projectPath) && !Directory.Exists(projectPath))
                return Program.Fail(Program.ExitIo, $"工程路径不存在: {projectPath}");
        }

        // 清掉上一次残留的连接信息（进程被硬杀时文件会留下），免得把它误判成本次启动的实例
        if (AutomationTokenFile.TryRead(role) is { } stale && !AutomationTokenFile.IsProcessAlive(stale.Pid))
            AutomationTokenFile.Delete(role, stale.Pid);

        Process process;
        try
        {
            var startInfo = new ProcessStartInfo(exe, projectPath is null ? "" : $"\"{projectPath}\"")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                // 目标进程的日志必须重定向：不重定向时它直接继承本进程的 stdout，
                // 于是 NLog 的启动日志混进「只有 JSON」的 stdout（实测会被 agent 当成解析失败）。
                // 注意**不要**在这里设 StandardOutputEncoding：子进程写的是系统 OEM 代码页
                // 编码的字节（NLog 的 Console target 即使在 nlog.config 里写了 utf-8 也仍走这条路径），
                // 按 UTF-8 解码只会得到一片乱码——统一由 PumpChildOutputAsync 按 OEM 解码后转 UTF-8。
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            startInfo.Environment[AutomationSettingsStore.ForceEnableEnvironmentVariable] = "1";
            process = Process.Start(startInfo)!;

            var childEncoding = ResolveChildConsoleEncoding();
            _ = PumpChildOutputAsync(process.StandardOutput.BaseStream, childEncoding);
            _ = PumpChildOutputAsync(process.StandardError.BaseStream, childEncoding);
        }
        catch (Exception ex)
        {
            return Program.Fail(Program.ExitIo, $"启动 {exeName} 失败: {ex.Message}");
        }

        var deadline = DateTime.UtcNow.AddSeconds(a.TimeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            if (process.HasExited)
                return Program.Fail(Program.ExitIo,
                    $"{exeName} 已退出（exit={process.ExitCode}），未达到就绪状态");

            var dto = AutomationTokenFile.TryRead(role);

            // 必须同时匹配 pid：机器上可能还开着另一个同角色的实例，它的 ready 不代表这次的进程
            if (dto is { Ready: true } && dto.Pid == process.Id && Matches(dto.ProjectPath, projectPath))
            {
                Program.WriteJson(AutomationJson.Serialize(new
                {
                    ok = true,
                    dto.Pid,
                    dto.Role,
                    dto.Url,
                    dto.ProjectPath,
                    dto.StartedAt,
                }));
                return Program.ExitOk;
            }

            Thread.Sleep(PollIntervalMs);
        }

        return Program.Fail(Program.ExitTimeout,
            $"等待就绪超时（{a.TimeoutSeconds}s）：进程 {process.Id} 仍在运行，但没等到 ready 标记（可加大 --timeout）",
            AutomationEndpointResolver.EnableHint(role));
    }

    /// <summary>把子进程输出按它自己的控制台编码解码，再以 UTF-8 转写到 stderr（stdout 只留给 JSON）。</summary>
    private static async Task PumpChildOutputAsync(Stream source, Encoding encoding)
    {
        try
        {
            using var reader = new StreamReader(source, encoding, detectEncodingFromByteOrderMarks: false);
            while (await reader.ReadLineAsync() is { } line)
                Console.Error.WriteLine(line);
        }
        catch
        {
            // 子进程退出/管道关闭：日志转发失败不影响就绪判定
        }
    }

    /// <summary>子进程写控制台用的编码（中文系统 = 代码页 936）。取不到时退到 UTF-8。</summary>
    private static Encoding ResolveChildConsoleEncoding()
    {
        try
        {
            // .NET Core 默认不带非 Unicode 代码页，必须先注册 provider（936 等才会可用）
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }

    /// <summary>连接信息里的工程路径是否就是本次请求的那个（请求未指定工程时不校验）。</summary>
    private static bool Matches(string? actual, string? expected)
    {
        if (expected is null) return true;
        if (string.IsNullOrWhiteSpace(actual)) return false;

        try
        {
            return string.Equals(Path.GetFullPath(actual), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>定位目标 exe：显式路径 → 与 CLI 同目录 → 仓库里的应用产物目录。</summary>
    /// <remarks>
    /// 不能只探 <c>Hmi.Runtime/bin</c>：运行端的 <c>OutputPath</c> 被重定向到
    /// <c>Hmi.Studio\bin\$(Configuration)\</c>（见 <c>Hmi.Runtime/Hmi.Runtime.csproj</c>），
    /// 两个 exe 实际都躺在 Studio 的产物目录里。
    /// </remarks>
    internal static string? ResolveExecutable(string? explicitPath, string exeName)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath);
            return File.Exists(full) ? full : null;
        }

        var beside = Path.Combine(AppContext.BaseDirectory, exeName + ".exe");
        if (File.Exists(beside)) return beside;

        var root = FindRepositoryRoot();
        if (root is null) return null;

        foreach (var project in new[] { "Hmi.Studio", "Hmi.Runtime" })
        {
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                var candidate = Path.Combine(
                    root, project, "bin", configuration, "net8.0-windows10.0.19041", exeName + ".exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    /// <summary>从 CLI 自身位置向上找含 <c>Hmi.slnx</c> 的目录（开发检出布局）。</summary>
    private static string? FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Hmi.slnx"))) return dir.FullName;
        }

        return null;
    }
}
