using System.IO;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>
/// 「文件 → 最近打开方案」子菜单里的一条。
/// 纯 UI 投影：注意不要给 <see cref="RecentProjectInfo"/> 加这类字段，那是落盘模型，
/// 加了会被写进 %LOCALAPPDATA%\HmiStudio\recent.json。
/// </summary>
public sealed class RecentProjectMenuItem
{
    /// <summary>菜单显示名（取文件名，落盘里的 Name 只作兜底）</summary>
    public required string Name { get; init; }

    /// <summary>工程文件/工程目录的完整路径</summary>
    public required string FilePath { get; init; }

    /// <summary>是否为当前正在编辑的工程（列表里打勾）</summary>
    public bool IsCurrent { get; init; }
}

/// <summary>把仓库读出的最近记录投影成菜单条目。</summary>
public static class RecentProjectMenuBuilder
{
    /// <summary>
    /// 顺序保持（仓库已按最近打开倒序，新的在前）；路径归一化后忽略大小写判等，
    /// 非法路径按"与当前工程不相同"处理，不抛异常。空路径直接丢弃。
    /// </summary>
    public static IReadOnlyList<RecentProjectMenuItem> Build(
        IEnumerable<RecentProjectInfo>? recent, string? currentPath)
    {
        var result = new List<RecentProjectMenuItem>();
        if (recent == null) return result;

        var current = Normalize(currentPath);

        foreach (var item in recent)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FilePath)) continue;

            var fullPath = Normalize(item.FilePath) ?? item.FilePath;

            // 显示名一律从路径现算：落盘的 Name 是打开当时的文件名，工程改名后会不同步
            var name = Path.GetFileNameWithoutExtension(fullPath);
            if (string.IsNullOrEmpty(name)) name = item.Name;
            if (string.IsNullOrEmpty(name)) name = fullPath;

            result.Add(new RecentProjectMenuItem
            {
                Name = name,
                FilePath = fullPath,
                IsCurrent = current != null
                            && string.Equals(fullPath, current, StringComparison.OrdinalIgnoreCase)
            });
        }

        return result;
    }

    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            // 工程既可能是 .hproj 单文件，也可能是开发模式目录：统一成绝对路径并去掉目录尾分隔符，
            // 否则 "C:\Proj\" 与 "C:\Proj" 会被当成两个不同的工程。
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch
        {
            return path;   // 含非法字符等：原样参与比较，交给打开流程去报错
        }
    }
}
