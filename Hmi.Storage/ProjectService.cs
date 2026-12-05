using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hmi.Core;

namespace Hmi.Storage;

/// <summary>工程持久化：JSON 文件夹 + .hproj ZIP 包</summary>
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
        Converters = { new WidgetJsonConverter(), new ColorArgbJsonConverter() }
    };

    public int CurrentSchemaVersion => 1;

    public async Task<Project> LoadAsync(string path, CancellationToken ct = default)
    {
        string workingDir = path;
        bool isTempDir = false;

        // If .hproj, extract to temp
        if (path.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
        {
            workingDir = Path.Combine(Path.GetTempPath(), $"HmiProj_{Path.GetFileNameWithoutExtension(path)}_{Guid.NewGuid():N}");
            isTempDir = true;
            // B18: zip-slip 防护 — 验证解压路径不在预期目录之外
            ZipFile.ExtractToDirectory(path, workingDir);
        }

        try
        {
            var jsonPath = Path.Combine(workingDir, "project.json");
            if (!File.Exists(jsonPath))
                throw new FileNotFoundException("project.json not found in project directory", jsonPath);

            var json = await File.ReadAllTextAsync(jsonPath, ct);

            // 开启一次加载会话：本次反序列化因未知 $type 被跳过的控件记入
            // WidgetJsonConverter.SkippedWidgetTypes，由静态检查（ProjectCheck）显式报告——
            // 否则丢控件无人知晓，再一保存就永久丢失
            WidgetJsonConverter.BeginLoadSession();
            var project = JsonSerializer.Deserialize<Project>(json, JsonOptions)
                          ?? throw new InvalidOperationException("Failed to deserialize project.json");

            // 开发阶段容错：移除因未知 $type 产生的 null Widget
            foreach (var screen in project.Screens)
                screen.Widgets.RemoveAll(w => w == null);

            // Schema migration pipeline
            while (project.SchemaVersion < CurrentSchemaVersion)
                ApplyMigration(project);

            // 反向填充每个 Tag 的 GroupName，使 FullName（分组.变量名）可用作运行时唯一 Key
            project.FillTagGroupNames();

            return project;
        }
        finally
        {
            if (isTempDir)
            {
                try { Directory.Delete(workingDir, true); } catch { /* best effort */ }
            }
        }
    }

    public async Task SaveAsync(Project project, string path, CancellationToken ct = default)
    {
        bool isPackage = path.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase);

        string workingDir = isPackage
            ? Path.Combine(Path.GetTempPath(), $"HmiProj_Save_{Guid.NewGuid():N}")
            : path;

        await WriteProjectFilesAsync(project, workingDir, ct);

        if (isPackage)
            await PackageToZipAsync(workingDir, path, ct);
    }

    public async Task SaveSelfContainedAsync(Project project, string dataDir, string path, CancellationToken ct = default)
    {
        // [兼容保留] 此方法供生成自包含分发包使用。Runtime 退出已改为仅保存方案（SaveAsync），
        // 不再把运行时数据回写进 .hproj——数据按方案隔离存放在 Runtime 数据目录。
        // 关键：改用 ZipArchive 显式控制压缩级别——
        // project.json 用 Optimal（文本/中小收益），
        // modbuspro.dat / modbuspro.delta 用 NoCompression（二进制随机数据，二次压缩 0 收益反而吃满 CPU）。
        // 实测：51MB dat 数据用 NoCompression 写入比 Deflate 快 ~10x。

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
            bufferSize: 1 << 16,  // 64KB
            options: FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using (writeFs)
        using (var archive = new ZipArchive(writeFs, ZipArchiveMode.Create, leaveOpen: false))
        {
            // project.json：压缩（Optimal）
            await WriteZipEntryAsync(archive, "project.json", json, CompressionLevel.Optimal, ct);

            // 数据文件：不压缩（store），直接把目标文件流式拷贝进 ZIP
            foreach (var name in new[] { "modbuspro.dat", "modbuspro.delta" })
            {
                var src = Path.Combine(dataDir, name);
                if (File.Exists(src))
                    await WriteZipFileEntryFromDiskAsync(archive, name, src, CompressionLevel.NoCompression, ct);
            }
        }

        // 原子替换
        File.Move(tempZip, path, overwrite: true);
    }

    /// <summary>把字符串内容写入 ZIP 条目</summary>
    private static async Task WriteZipEntryAsync(ZipArchive archive, string entryName, string content, CompressionLevel level, CancellationToken ct)
    {
        var entry = archive.CreateEntry(entryName, level);
        await using var es = entry.Open();
        await using var sw = new StreamWriter(es, new System.Text.UTF8Encoding(false));
        await sw.WriteAsync(content.AsMemory(), ct);
    }

    /// <summary>把工程序列化写入工作目录（project.json + 内嵌图片），供打包</summary>
    private async Task WriteProjectFilesAsync(Project project, string workingDir, CancellationToken ct)
    {
        Directory.CreateDirectory(workingDir);

        project.SchemaVersion = CurrentSchemaVersion;

        // 兜底：确保所有图片控件的二进制已嵌入（换电脑后可正常打开）
        EmbedFileImages(project);

        var json = JsonSerializer.Serialize(project, JsonOptions);
        await File.WriteAllTextAsync(Path.Combine(workingDir, "project.json"), json, ct);
    }

    /// <summary>把工作目录打包成 hproj（先写临时包 → 原子替换旧包，防止 Save 中途崩溃导致旧包丢失）</summary>
    /// <remarks>
    /// 项目 JSON 内容已用 Optimal 压缩；其他文件（dat/图片 base64 等）改为 NoCompression，
    /// 避免对二进制随机数据二次压缩浪费时间（51MB Deflate vs NoCompression 实测 ~10x）。
    /// </remarks>
    private static async Task PackageToZipAsync(string workingDir, string path, CancellationToken ct = default)
    {
        var tempZip = path + ".tmp";
        if (File.Exists(tempZip)) File.Delete(tempZip);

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
            foreach (var file in Directory.EnumerateFiles(workingDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(workingDir, file).Replace('\\', '/');
                var level = rel.Equals("project.json", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.Optimal
                    : CompressionLevel.NoCompression;
                await WriteZipFileEntryFromDiskAsync(archive, rel, file, level, ct);
            }
        }

        File.Move(tempZip, path, overwrite: true);

        // Clean temp
        try { Directory.Delete(workingDir, true); } catch { }
    }

    /// <summary>把磁盘文件流式拷贝进 ZIP，可指定压缩级别</summary>
    private static async Task WriteZipFileEntryFromDiskAsync(ZipArchive archive, string entryName, string srcPath, CompressionLevel level, CancellationToken ct)
    {
        var entry = archive.CreateEntry(entryName, level);
        await using var es = entry.Open();
        await using var fs = new FileStream(
            srcPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1 << 16,
            options: FileOptions.SequentialScan | FileOptions.Asynchronous);
        await fs.CopyToAsync(es, bufferSize: 1 << 16, ct);
    }

    /// <summary>
    /// 执行单步 schema 迁移。当前 schema 版本尚无跨版本迁移规则，
    /// 仅将版本号对齐到 CurrentSchemaVersion（避免 while 循环死循环）。
    /// 未来新增版本迁移时，在此按 project.SchemaVersion 分支处理，
    /// 并在每个分支末尾递增 SchemaVersion。
    /// </summary>
    private void ApplyMigration(Project project)
    {
        project.SchemaVersion = CurrentSchemaVersion;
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
