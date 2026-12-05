// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;

namespace Hmi.Automation;

/// <summary>
/// 工程路径的形态判定（<c>.hproj</c> 单文件 / 含 <c>project.json</c> 的开发模式目录）。
/// </summary>
/// <remarks>
/// 三个入口都要同一套判断：MCP 离线工具（脚本引用相对路径）、Studio（脚本编辑器）、CLI。
/// 各自抄一份的代价是「目录工程」这类边界只在其中一处被修好——所以集中在这里。
/// </remarks>
public static class ProjectPathHelper
{
    /// <summary>工程路径 → 工程目录（.hproj 文件取所在文件夹；目录原样返回）。</summary>
    /// <param name="path">工程路径；null/空返回 null。</param>
    public static string? DirectoryOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var full = Path.GetFullPath(path);
        return Directory.Exists(full) ? full : Path.GetDirectoryName(full);
    }
}
