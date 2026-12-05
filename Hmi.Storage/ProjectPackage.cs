using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Hmi.Storage;

/// <summary>
/// <c>.hproj</c> 包（明文 ZIP）的解包 / 打包。
/// 抽出来是为了让 <see cref="ProjectService"/> 与离线升级工具（Hmi.ProjectDoctor）共用同一份
/// 压缩策略与原子替换逻辑——压缩级别选错会让 50MB 的 dat 文件打包慢 10 倍，这种知识不该有第二份拷贝。
/// </summary>
public static class ProjectPackage
{
    /// <summary>工程包内固定入口文件名。</summary>
    public const string ProjectEntry = "project.json";

    /// <summary>工程包扩展名。</summary>
    public const string Extension = ".hproj";

    /// <summary>是否为 <c>.hproj</c> 单文件包（否则按开发模式目录处理）。</summary>
    public static bool IsPackage(string path)
        => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>创建一个唯一的临时工作目录（调用方负责清理）。</summary>
    public static string CreateTempDirectory(string prefix)
        => Path.Combine(Path.GetTempPath(), $"{prefix}_{DateTime.Now:yyyyMMddHHmmss}_{Guid.NewGuid():N}");

    /// <summary>把 <c>.hproj</c> 解压到指定目录（目录不存在时创建）。</summary>
    public static string ExtractToDirectory(string packagePath, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        ZipFile.ExtractToDirectory(packagePath, targetDirectory);
        return targetDirectory;
    }

    /// <summary>
    /// 把整个工程（包或目录）复制到临时工作目录。调用方负责删除。
    /// 升级/修复必须在副本上进行：原工程在校验通过之前一个字节都不能动。
    /// </summary>
    public static string CreateWorkingCopy(string projectPath, string prefix = "HmiProj_Work")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var work = CreateTempDirectory(prefix);

        if (IsPackage(projectPath))
        {
            ExtractToDirectory(projectPath, work);
        }
        else
        {
            CopyDirectory(projectPath, work);
        }

        return work;
    }

    /// <summary>递归复制目录（目标不存在时创建）。</summary>
    public static void CopyDirectory(string sourceDirectory, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);

        foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDirectory, file);
            var destination = Path.Combine(targetDirectory, relative);
            var directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.Copy(file, destination, overwrite: true);
        }
    }

    /// <summary>
    /// 读取工程 JSON 根节点；文件缺失或坏到无法解析时返回 <c>null</c>。
    /// <para>
    /// 诊断/升级材料的生成方（CLI、Studio 诊断对话框）都走这里，避免各自写一遍
    /// "读包 → 解析 → 失败就降级成只有问题清单"的样板代码。
    /// </para>
    /// </summary>
    public static async Task<JsonNode?> TryReadProjectRootAsync(string projectPath, CancellationToken ct = default)
    {
        try
        {
            return JsonNode.Parse(await ReadProjectJsonAsync(projectPath, ct));
        }
        catch
        {
            // 路径不存在 / 包损坏 / JSON 截断：调用方按"没有片段可用"处理
            return null;
        }
    }

    /// <summary>
    /// 读取工程里的 project.json 文本（<c>.hproj</c> 包或开发模式目录）。
    /// 供诊断/升级材料生成使用——不需要完整解包，只取一个入口文件。
    /// </summary>
    public static async Task<string> ReadProjectJsonAsync(string projectPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        if (!IsPackage(projectPath))
            return await File.ReadAllTextAsync(Path.Combine(projectPath, ProjectEntry), ct);

        using var archive = ZipFile.OpenRead(projectPath);
        var entry = archive.GetEntry(ProjectEntry);
        if (entry == null) return "{}";

        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct);
    }

    /// <summary>
    /// 把目录打包成 <c>.hproj</c>。
    /// <para>
    /// 写入策略：<c>project.json</c> 用 Optimal（文本收益高），其余文件（dat / 内嵌图片 base64）
    /// 用 NoCompression——二进制随机数据二次压缩 0 收益，实测反而慢约 10 倍。
    /// 先写 <c>.tmp</c> 再原子替换，避免中途失败毁掉旧包。
    /// </para>
    /// </summary>
    public static async Task PackDirectoryAsync(string sourceDirectory, string packagePath, CancellationToken ct = default)
    {
        var parentDirectory = Path.GetDirectoryName(Path.GetFullPath(packagePath));
        if (!string.IsNullOrEmpty(parentDirectory)) Directory.CreateDirectory(parentDirectory);

        var tempZip = packagePath + ".tmp";
        if (File.Exists(tempZip)) File.Delete(tempZip);

        var writeStream = new FileStream(
            tempZip,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1 << 16,
            options: FileOptions.SequentialScan | FileOptions.Asynchronous);

        // 目标包/临时包可能就在源目录里（把工程目录直接打包到自身旁边是很常见的用法），
        // 枚举时必须跳过它们，否则会把正在写入的 .tmp 当成输入文件 → 文件被占用
        var tempFullPath = Path.GetFullPath(tempZip);
        var targetFullPath = Path.GetFullPath(packagePath);

        await using (writeStream)
        using (var archive = new ZipArchive(writeStream, ZipArchiveMode.Create, leaveOpen: false))
        {
            foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
            {
                var fullPath = Path.GetFullPath(file);
                if (fullPath == tempFullPath || fullPath == targetFullPath) continue;

                var relative = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
                var level = relative.Equals(ProjectEntry, StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.Optimal
                    : CompressionLevel.NoCompression;
                await WriteFileEntryAsync(archive, relative, file, level, ct);
            }
        }

        File.Move(tempZip, packagePath, overwrite: true);
    }

    /// <summary>把字符串内容写入 ZIP 条目。</summary>
    public static async Task WriteEntryAsync(
        ZipArchive archive, string entryName, string content, CompressionLevel level, CancellationToken ct = default)
    {
        var entry = archive.CreateEntry(entryName, level);
        await using var entryStream = entry.Open();
        await using var writer = new StreamWriter(entryStream, new UTF8Encoding(false));
        await writer.WriteAsync(content.AsMemory(), ct);
    }

    /// <summary>把磁盘文件流式拷贝进 ZIP，可指定压缩级别。</summary>
    public static async Task WriteFileEntryAsync(
        ZipArchive archive, string entryName, string sourcePath, CompressionLevel level, CancellationToken ct = default)
    {
        var entry = archive.CreateEntry(entryName, level);
        await using var entryStream = entry.Open();
        await using var fileStream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1 << 16,
            options: FileOptions.SequentialScan | FileOptions.Asynchronous);
        await fileStream.CopyToAsync(entryStream, bufferSize: 1 << 16, ct);
    }
}
