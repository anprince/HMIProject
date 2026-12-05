using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hmi.Core;

namespace Hmi.Storage;

/// <summary>
/// 工程持久化：JSON 文件夹 + .hproj ZIP 包。
/// <para>
/// **严格加载**是这里的核心契约：只认当前格式。结构不兼容一律拒绝打开并给出
/// <see cref="ProjectFormatReport"/>，绝不"跳过未知控件/丢弃未知字段"后继续返回一个残缺工程——
/// 那种静默损坏比打不开更难发现（再保存一次就永久丢失）。
/// 旧格式的转换职责在离线升级工具（Hmi.ProjectDoctor），运行时不保留兼容分支。
/// </para>
/// </summary>
public sealed class ProjectService : IProjectService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // 模型里用 double.NaN 表示"未设置"（如 RealtimeTrendWidget 的 YMin/YMax = 自动适应），
        // 而 System.Text.Json 默认拒绝写出 NaN/Infinity —— 结果不是报错就是丢字段：
        // 实测保存带趋势控件的工程时抛「.NET number values such as ... cannot be written as valid JSON」。
        // 允许具名浮点字面量后写成 "NaN"，读回同样是 NaN，往返无损。
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        // 元组属性（NumStateLamp.Thresholds / StateImage.States 的 (a,b,c)）的字段是 public field，
        // 不开 IncludeFields 保存后只剩空对象 {}，重新打开工程阈值/状态映射全部丢失
        IncludeFields = true,
        // 严格：多出来的字段直接报错，而不是默认的静默忽略。
        // 默认的 Skip 会让"字段被改名"表现为"值丢了"，是同一类静默数据的来源。
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new WidgetJsonConverter(), new ColorArgbJsonConverter() }
    };

    public int CurrentSchemaVersion => Project.CurrentFormatVersion;

    /// <summary>加载工程；结构不兼容时抛 <see cref="ProjectFormatException"/>。</summary>
    public async Task<Project> LoadAsync(string path, CancellationToken ct = default)
    {
        var result = await TryLoadAsync(path, ct);
        if (result.Project != null) return result.Project;

        var report = result.Report ?? new ProjectFormatReport
        {
            ProjectPath = path,
            SchemaVersionExpected = CurrentSchemaVersion,
            SchemaVersionFound = 0,
        };
        if (report.Issues.Count == 0)
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.InvalidJson,
                Severity = IssueSeverity.Error,
                JsonPath = "$",
                FixKind = IssueFixKind.ManualReview,
                Message = "无法解析工程文件",
            });
        }

        throw new ProjectFormatException(path, report);
    }

    /// <summary>加载工程并返回诊断结果（不抛格式异常）。</summary>
    public async Task<ProjectLoadResult> TryLoadAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("工程路径为空", nameof(path));

        var workingDirectory = path;
        var isTempDirectory = false;

        // .hproj → 解到临时目录；开发模式目录 → 直接用
        if (ProjectPackage.IsPackage(path))
        {
            workingDirectory = ProjectPackage.CreateTempDirectory("HmiProj_Load");
            ProjectPackage.ExtractToDirectory(path, workingDirectory);
            isTempDirectory = true;
        }

        try
        {
            var jsonPath = Path.Combine(workingDirectory, ProjectPackage.ProjectEntry);
            if (!File.Exists(jsonPath))
                throw new FileNotFoundException("project.json not found in project directory", jsonPath);

            var json = await File.ReadAllTextAsync(jsonPath, ct);

            // ── 快路径：按当前模型严格反序列化，成功即返回（与改造前成本一致）──
            try
            {
                var project = JsonSerializer.Deserialize<Project>(json, JsonOptions)
                              ?? throw new JsonException("工程根节点反序列化为空");

                if (FindStructuralProblem(project) is null)
                {
                    // 旧工程里的 @lang: 前缀文案搬进显式 *Key 字段（幂等；找不到配对字段的原样保留）
                    var migrated = WidgetTextKeyMigration.Apply(project);
                    project.FillTagGroupNames();
                    return new ProjectLoadResult(project, BuildVersionReport(project.SchemaVersion, path), migrated);
                }
            }
            catch (JsonException)
            {
                // 落到慢路径：用校验器把**所有**问题一次说清楚
            }

            // ── 慢路径：只在失败时走一次 ──
            return new ProjectLoadResult(null, Diagnose(json, path));
        }
        finally
        {
            if (isTempDirectory)
            {
                try { Directory.Delete(workingDirectory, true); } catch { /* best effort */ }
            }
        }
    }

    public async Task SaveAsync(Project project, string path, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var isPackage = ProjectPackage.IsPackage(path);
        var workingDirectory = isPackage
            ? ProjectPackage.CreateTempDirectory("HmiProj_Save")
            : path;

        try
        {
            await WriteProjectFilesAsync(project, workingDirectory, ct);

            if (isPackage)
                await ProjectPackage.PackDirectoryAsync(workingDirectory, path, ct);
        }
        finally
        {
            if (isPackage)
            {
                try { Directory.Delete(workingDirectory, true); } catch { /* best effort */ }
            }
        }
    }

    public async Task SaveSelfContainedAsync(Project project, string dataDir, string path, CancellationToken ct = default)
    {
        // 供生成自包含分发包使用。Runtime 退出已改为仅保存方案（SaveAsync），
        // 不再把运行时数据回写进 .hproj——数据按方案隔离存放在 Runtime 数据目录。
        string tempZip = path + ".tmp";
        if (File.Exists(tempZip)) File.Delete(tempZip);

        // 1) 在内存里跑工程序列化（避免落临时目录写 project.json 然后再读回来浪费 IO）
        project.SchemaVersion = CurrentSchemaVersion;
        EmbedFileImages(project);
        var json = JsonSerializer.Serialize(project, JsonOptions);

        // 2) 流式打包 -> tempZip，使用大缓冲 + 顺序写
        var writeFs = new FileStream(
            tempZip,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1 << 16,
            options: FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using (writeFs)
        using (var archive = new ZipArchive(writeFs, ZipArchiveMode.Create, leaveOpen: false))
        {
            // project.json：压缩（Optimal）
            await ProjectPackage.WriteEntryAsync(archive, ProjectPackage.ProjectEntry, json, CompressionLevel.Optimal, ct);

            // 数据文件：不压缩（store），直接把目标文件流式拷贝进 ZIP
            foreach (var name in new[] { "modbuspro.dat", "modbuspro.delta" })
            {
                var src = Path.Combine(dataDir, name);
                if (File.Exists(src))
                    await ProjectPackage.WriteFileEntryAsync(archive, name, src, CompressionLevel.NoCompression, ct);
            }
        }

        // 原子替换
        File.Move(tempZip, path, overwrite: true);
    }

    // ─── 诊断 ───

    /// <summary>把无法反序列化的 JSON 展开成完整报告。</summary>
    private ProjectFormatReport Diagnose(string json, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ProjectFormatValidator.Validate(
                document, CurrentSchemaVersion, WidgetJsonConverter.KnownTypes, path);
        }
        catch (JsonException ex)
        {
            var report = new ProjectFormatReport
            {
                ProjectPath = path,
                SchemaVersionExpected = CurrentSchemaVersion,
            };
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.InvalidJson,
                Severity = IssueSeverity.Error,
                JsonPath = "$",
                FixKind = IssueFixKind.NeedsAiRewrite,
                Message = "工程文件不是合法 JSON：" + ex.Message,
                Hint = "文件可能被截断或手工编辑出错；请从备份恢复后重试",
            });
            return report;
        }
    }

    /// <summary>
    /// 格式版本号检查：**只告警不拦截**（用户明确要求）。
    /// 结构兼容就照常打开，保存时由 <see cref="WriteProjectFilesAsync"/> 统一升级为当前版本。
    /// </summary>
    private ProjectFormatReport BuildVersionReport(int foundVersion, string path)
    {
        var report = new ProjectFormatReport
        {
            ProjectPath = path,
            SchemaVersionFound = foundVersion,
            SchemaVersionExpected = CurrentSchemaVersion,
        };

        if (foundVersion != CurrentSchemaVersion)
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.SchemaVersionMismatch,
                Severity = IssueSeverity.Warning,
                JsonPath = "schemaVersion",
                Expected = CurrentSchemaVersion.ToString(),
                Actual = foundVersion.ToString(),
                FixKind = IssueFixKind.AutoFixable,
                Message = $"工程格式版本为 {foundVersion}，当前程序为 {CurrentSchemaVersion}",
                Hint = "结构兼容已直接打开；保存后会自动升级为当前版本",
            });
        }

        return report;
    }

    /// <summary>
    /// 反序列化成功后的不变量检查。JSON 显式写成 <c>null</c> 时严格模式不会报错，
    /// 但运行期必然空引用（如 <c>"widgets": null</c>），所以这里补一道。
    /// </summary>
    private static string? FindStructuralProblem(Project project)
    {
        if (project.Screens == null) return "screens 为 null";
        if (project.TagGroups == null) return "tagGroups 为 null";
        if (project.AlarmGroups == null) return "alarmGroups 为 null";
        if (project.Devices == null) return "devices 为 null";
        if (project.Runtime == null) return "runtime 为 null";

        foreach (var screen in project.Screens)
        {
            if (screen == null) return "screens 含 null 元素";
            if (screen.Widgets == null) return $"画面 '{screen.Name}' 的 widgets 为 null";
            if (screen.Widgets.Any(w => w == null)) return $"画面 '{screen.Name}' 的 widgets 含 null 元素";
        }

        foreach (var group in project.TagGroups)
        {
            if (group == null) return "tagGroups 含 null 元素";
            if (group.Tags == null) return $"变量分组 '{group.Name}' 的 tags 为 null";
        }

        foreach (var group in project.AlarmGroups)
        {
            if (group == null) return "alarmGroups 含 null 元素";
            if (group.Alarms == null) return $"报警分组 '{group.Name}' 的 alarms 为 null";
        }

        foreach (var device in project.Devices)
        {
            if (device == null) return "devices 含 null 元素";
            if (device.Options == null) return $"设备 '{device.Id}' 的 options 为 null";
        }

        return null;
    }

    // ─── 写入 ───

    /// <summary>把工程序列化写入工作目录（project.json + 内嵌图片）。</summary>
    private static async Task WriteProjectFilesAsync(Project project, string workingDirectory, CancellationToken ct)
    {
        Directory.CreateDirectory(workingDirectory);

        project.SchemaVersion = Project.CurrentFormatVersion;

        // 兜底：确保所有图片控件的二进制已嵌入（换电脑后可正常打开）
        EmbedFileImages(project);

        var json = JsonSerializer.Serialize(project, JsonOptions);
        await File.WriteAllTextAsync(Path.Combine(workingDirectory, ProjectPackage.ProjectEntry), json, ct);
    }

    /// <summary>兜底嵌入图片：遍历所有控件的 ImageData/Source 属性，通过反射读取文件并填充二进制</summary>
    private static void EmbedFileImages(Project project)
    {
        foreach (var screen in project.Screens)
        {
            foreach (var widget in screen.Widgets)
            {
                var type = widget.GetType();
                var imageDataProp = type.GetProperty("ImageData");
                var sourceProp = type.GetProperty("Source");
                if (imageDataProp == null || sourceProp == null)
                    continue;

                // ImageData 不为空 → 已嵌入，跳过
                if (imageDataProp.GetValue(widget) is byte[] { Length: > 0 })
                    continue;

                // Source 是有效文件路径 → 读取二进制并嵌入
                if (sourceProp.GetValue(widget) is string source
                    && !string.IsNullOrEmpty(source)
                    && File.Exists(source))
                {
                    try { imageDataProp.SetValue(widget, File.ReadAllBytes(source)); }
                    catch { /* 文件不存在或读取失败，静默跳过 */ }
                }
            }
        }
    }
}
