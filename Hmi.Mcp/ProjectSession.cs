// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using Hmi.Automation;
using Hmi.Core;

namespace Hmi.Mcp;

/// <summary>
/// 工程加载缓存：同一路径在上次加载时间戳未变时复用对象图，避免每次工具调用都重读大工程。
/// </summary>
/// <remarks>
/// 时间戳按「包文件 mtime」或「目录下 project.json 的 mtime」计算——
/// 目录本身的 mtime 在 Windows 上不随内部文件修改而更新，用它会导致改了工程读到的还是旧缓存。
/// </remarks>
internal static class ProjectSession
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _path;
    private static DateTime _stampUtc;
    private static Project? _project;

    public static async Task<Project> GetAsync(string path, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        var stampUtc = File.Exists(full)
            ? File.GetLastWriteTimeUtc(full)
            : Directory.Exists(full)
                ? File.GetLastWriteTimeUtc(Path.Combine(full, "project.json"))
                : throw new FileNotFoundException($"工程路径不存在: {full}", full);

        await Gate.WaitAsync(ct);
        try
        {
            if (_project != null
                && string.Equals(_path, full, StringComparison.OrdinalIgnoreCase)
                && _stampUtc == stampUtc)
            {
                return _project;
            }

            _project = await ProjectFileLoader.LoadAsync(full, ct);
            _path = full;
            _stampUtc = stampUtc;
            return _project;
        }
        finally
        {
            Gate.Release();
        }
    }
}
