// UseWPF 项目的隐式 using 不含 System.IO / System.Diagnostics / System.Linq
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Automation;

/// <summary>连接信息文件中对外暴露的连接信息（agent 读它拿端口与令牌，无需人工复制粘贴）。</summary>
public sealed record AutomationTokenFileDto(
    int Pid, string Role, int Port, string Url, string Token, string? ProjectPath, string StartedAt);

/// <summary>
/// 本机自动化连接信息文件：<c>%LOCALAPPDATA%\HmiStudio\automation.token.{role}.json</c>。
/// agent 通过它发现「有没有实例在跑、是哪个角色、端口多少、令牌是什么」。
/// </summary>
/// <remarks>
/// <para>
/// **按角色分文件**是硬要求，不是偏好：两个进程可同时运行（一边改画面、一边看运行效果），
/// 而端口由系统分配（port=0），这份文件是唯一的发现途径。原先共用一份时有两个实测缺陷：
/// ① 谁后启动就覆盖谁——先启动者端点仍活着但 agent 再也找不到；
/// ② 退出时无条件删除——关掉后启动的那个会把先启动者的连接信息一起删掉。
/// </para>
/// <para>
/// 令牌每次进程启动随机生成，除了本文件不落到任何地方；文件可读性依赖
/// <c>%LOCALAPPDATA%</c> 的默认 ACL（仅当前用户 + SYSTEM + Administrators）。
/// </para>
/// </remarks>
public static class AutomationTokenFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly string DefaultDirectory = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HmiStudio");

    private static string _directory = DefaultDirectory;

    /// <summary>连接信息文件所在目录（默认 <c>%LOCALAPPDATA%\HmiStudio</c>）。</summary>
    public static string DirectoryPath => _directory;

    /// <summary>测试专用：临时替换目录（顺带隔离文件）；传 null 恢复默认。返回替换前的目录。</summary>
    public static string OverrideDirectoryForTest(string? directory)
    {
        var previous = _directory;
        _directory = directory ?? DefaultDirectory;
        return previous;
    }

    /// <summary>某角色的连接信息文件路径。</summary>
    /// <exception cref="ArgumentException">角色未知。</exception>
    public static string PathFor(string role)
    {
        var normalized = AutomationRoles.Normalize(role)
            ?? throw new ArgumentException($"未知的自动化角色: {role}", nameof(role));

        return System.IO.Path.Combine(_directory, $"automation.token.{normalized}.json");
    }

    /// <summary>
    /// 已废弃的单一连接信息文件路径。新版本按角色分文件，不再写它；
    /// 保留公开只是为了退出时清理（残留会把 agent 引到废弃路径）与测试使用。
    /// </summary>
    public static string ObsoletePath => System.IO.Path.Combine(_directory, "automation.token.json");

    /// <summary>写出本角色的连接信息（角色取自 <see cref="AutomationOptions.Role"/>）。</summary>
    public static void Write(AutomationOptions options, string url)
    {
        var role = AutomationRoles.Normalize(options.Role)
            ?? throw new ArgumentException($"未知的自动化角色: {options.Role}", nameof(options));

        System.IO.Directory.CreateDirectory(_directory);

        var dto = new AutomationTokenFileDto(
            Environment.ProcessId, role, options.Port, url, options.Token, options.ProjectPath,
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

        File.WriteAllText(PathFor(role), JsonSerializer.Serialize(dto, Options));
    }

    /// <summary>读取某角色的连接信息；文件不存在或损坏（含半写状态）时返回 null。不判进程存活。</summary>
    public static AutomationTokenFileDto? TryRead(string role) => TryReadFile(PathFor(role));

    /// <summary>全部已知角色当前落盘的连接信息（不判进程存活，可能含残留条目）。</summary>
    public static AutomationTokenFileDto[] ReadAll()
    {
        var list = new List<AutomationTokenFileDto>();

        foreach (var role in AutomationRoles.All)
        {
            var dto = TryReadFile(PathFor(role));
            if (dto is not null) list.Add(dto);
        }

        return list.ToArray();
    }

    /// <summary>仅返回 pid 仍存活的条目（进程被硬杀时文件会残留）。</summary>
    public static AutomationTokenFileDto[] ReadAlive()
        => ReadAll().Where(dto => IsProcessAlive(dto.Pid)).ToArray();

    /// <summary>
    /// 删除某角色的连接信息。**仅当文件内 pid 与传入 pid 一致时**才删除——
    /// 否则「后启动的进程退出」会把「先启动的进程」的连接信息一起删掉。
    /// </summary>
    public static void Delete(string role, int pid)
    {
        try
        {
            var path = PathFor(role);
            if (!File.Exists(path)) return;
            if (TryReadFile(path)?.Pid != pid) return;

            File.Delete(path);
        }
        catch
        {
            // best effort：删除失败不影响退出流程
        }
    }

    /// <summary>
    /// 清理已废弃的单一连接信息文件（留着会把 agent 引到废弃路径）。
    /// 这不是"读旧格式"，只是删一个陈旧文件——所以保留，但改成语义明确的命名。
    /// </summary>
    public static void DeleteObsoleteFiles()
    {
        try
        {
            if (File.Exists(ObsoletePath)) File.Delete(ObsoletePath);
        }
        catch
        {
            // best effort
        }
    }

    /// <summary>进程是否仍存活（进程被硬杀时连接信息文件会残留，据此识别）。</summary>
    public static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static AutomationTokenFileDto? TryReadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<AutomationTokenFileDto>(File.ReadAllText(path), Options);
        }
        catch
        {
            return null;
        }
    }
}
