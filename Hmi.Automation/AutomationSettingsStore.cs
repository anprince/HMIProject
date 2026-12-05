// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Automation;

/// <summary>
/// 自动化设置持久化：<c>%APPDATA%\HmiStudio\automation-settings.{role}.json</c>。
/// </summary>
/// <remarks>
/// <para>
/// 刻意与工程文件分离——工程会被分享/提交，而这里的开关与权限是本机本用户的策略。
/// **令牌不落盘**（每次进程启动随机生成），只写到 %LOCALAPPDATA% 的连接信息文件供本机 agent 发现。
/// </para>
/// <para>
/// 按角色分文件的原因：设计端需要「写入工程」权限、运行端需要「写入运行时变量」权限，
/// 共用一份时勾一边会连带影响另一边。分文件后各自独立，代价是运行端没有设置界面——
/// 它的配置由使用者直接编辑 JSON（字段写法见首次运行落盘时写入的 <c>_note</c>），改完重启生效。
/// </para>
/// <para>
/// 两端默认值刻意不同：Studio 保持 <c>enable=false</c>（必须显式开启）；
/// 运行端 <c>enable=true</c> + 仅只读——产线机通常只装运行端，若默认关闭则自动化永远开不起来。
/// 缓解措施一条没少：只绑 127.0.0.1、令牌随机不落盘、写运行时变量仍需显式授权。
/// </para>
/// </remarks>
public static class AutomationSettingsStore
{
    private const string RuntimeNote =
        "permissions 可选 Read / WriteProject / WriteRuntime，多个用逗号分隔（如 \"Read, WriteRuntime\"）；"
        + "留空按只读处理，要完全关闭请把 enable 设为 false；"
        + "port=0 表示由系统自动分配；改完本文件后重启运行端生效。";

    private sealed class Persisted
    {
        public bool Enable { get; set; }
        public int Port { get; set; }
        public AutomationPermissions Permissions { get; set; }

        /// <summary>写给「手改 JSON」的人看的字段说明（仅运行端模板写入，不影响解析）。</summary>
        [JsonPropertyName("_note")]
        public string? Note { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 手改友好：权限写成 "Read, WriteRuntime"（同时兼容旧文件里的数字位掩码），允许注释与尾逗号
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly string DefaultDirectory = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HmiStudio");

    private static string _directory = DefaultDirectory;

    /// <summary>设置文件所在目录（默认 <c>%APPDATA%\HmiStudio</c>）。</summary>
    public static string DirectoryPath => _directory;

    /// <summary>测试专用：临时替换目录；传 null 恢复默认。返回替换前的目录。</summary>
    public static string OverrideDirectoryForTest(string? directory)
    {
        var previous = _directory;
        _directory = directory ?? DefaultDirectory;
        return previous;
    }

    /// <summary>某角色的设置文件路径。</summary>
    /// <exception cref="ArgumentException">角色未知。</exception>
    public static string PathFor(string role)
    {
        var normalized = AutomationRoles.Normalize(role)
            ?? throw new ArgumentException($"未知的自动化角色: {role}", nameof(role));

        return System.IO.Path.Combine(_directory, $"automation-settings.{normalized}.json");
    }

    /// <summary>
    /// 读取启动配置。文件缺失/损坏一律回退到该角色的安全默认
    /// （Studio：关闭 + 只读；Runtime：开启 + 只读）。
    /// </summary>
    /// <remarks>
    /// 幂等：运行端首次启动会落一份带字段说明的模板，便于手改。
    /// <para>
    /// 不采纳已废弃的共用设置文件（automation-settings.json）：那属于"旧格式 → 当前格式"的迁移，
    /// 运行时不保留兼容分支。升级后请在该角色下重新勾选自动化开关（默认值是安全侧）。
    /// </para>
    /// </remarks>
    public static AutomationOptions LoadForStartup(string role)
    {
        var o = LoadPersistedOrDefaults(role);

        // 无人值守启动（CLI 的 `hmi studio --wait-ready`）需要端点真的起来，而 Studio 默认关闭——
        // 没有这个开关，干净机器上只能人工点设置，自动化脚本永远等不到 ready。
        // 只影响本次进程：不写回设置文件；令牌仍然随机生成、仍然只绑回环。
        if (IsForceEnabled()) o.Enable = true;

        return o;
    }

    /// <summary>强制启用自动化的环境变量名（值为 <c>1</c> 或 <c>true</c> 时生效，仅本次进程）。</summary>
    public const string ForceEnableEnvironmentVariable = "HMI_AUTOMATION_FORCE";

    private static bool IsForceEnabled()
    {
        var value = Environment.GetEnvironmentVariable(ForceEnableEnvironmentVariable);
        return value is not null
            && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>读设置文件；缺失/损坏回退到该角色的安全默认值。</summary>
    private static AutomationOptions LoadPersistedOrDefaults(string role)
    {
        var normalized = AutomationRoles.Normalize(role)
            ?? throw new ArgumentException($"未知的自动化角色: {role}", nameof(role));

        var o = new AutomationOptions
        {
            Enable = normalized == AutomationRoles.Runtime,   // 运行端默认打开（只读），Studio 默认关闭
            Permissions = AutomationPermissions.Read,
            Token = GenerateToken(),
            Role = normalized,
        };

        var path = PathFor(normalized);

        try
        {
            if (!File.Exists(path))
            {
                if (normalized == AutomationRoles.Runtime) Save(o);   // 落模板：字段说明直接写在文件里
                return o;
            }

            var p = ReadPersisted(path);
            if (p is null) return o;

            o.Enable = p.Enable;
            o.Port = p.Port;
            o.Permissions = NormalizePermissions(p.Permissions);
            return o;
        }
        catch
        {
            return o;
        }
    }

    /// <summary>保存设置到 <see cref="AutomationOptions.Role"/> 对应的文件。</summary>
    public static void Save(AutomationOptions options)
    {
        var role = AutomationRoles.Normalize(options.Role)
            ?? throw new ArgumentException($"未知的自动化角色: {options.Role}", nameof(options));

        var path = PathFor(role);
        System.IO.Directory.CreateDirectory(_directory);

        var p = new Persisted
        {
            Enable = options.Enable,
            Port = options.Port,
            Permissions = options.Permissions,
            // 手改过的运行端文件保留原说明；Studio 侧不写说明字段
            Note = role == AutomationRoles.Runtime ? ReadNote(path) ?? RuntimeNote : null,
        };

        File.WriteAllText(path, JsonSerializer.Serialize(p, Options));
    }

    /// <summary>生成 32 字节随机令牌（Base64Url 无填充，可安全放在 URL/命令行）。</summary>
    public static string GenerateToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>
    /// 权限为空时的兜底：与设置页同一条规则（<see cref="AutomationPermissionPolicy.Compose"/>）——
    /// 至少保留只读。否则手改出空权限会让端点连得上但每个工具都报无权限，比直接关掉更容易让人误判。
    /// 要完全关闭请设 <c>enable=false</c>。
    /// </summary>
    private static AutomationPermissions NormalizePermissions(AutomationPermissions permissions)
        => permissions == AutomationPermissions.None ? AutomationPermissions.Read : permissions;

    private static Persisted? ReadPersisted(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<Persisted>(File.ReadAllText(path), Options);
        }
        catch
        {
            return null;   // 损坏/半写状态 → 由调用方回退到安全默认
        }
    }

    private static string? ReadNote(string path) => ReadPersisted(path)?.Note;
}
