using System.IO;

namespace Hmi.Runtime;

/// <summary>
/// Runtime 方案文件(.hproj)与运行时数据的路径解析。
/// 数据统一存放到 exe 同级 <c>Data\RuntimeData\&lt;方案标识&gt;\</c>，按方案名隔离，
/// 与方案文件位置完全解耦，从而支持"只更新方案不动数据"与"迁移整目录即迁移全部"。
/// </summary>
public static class RuntimePaths
{
    /// <summary>数据根目录：exe 同级 \Data\RuntimeData</summary>
    public static string DataRoot =>
        System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "RuntimeData");

    /// <summary>
    /// 方案标识：取 .hproj 文件名（不含扩展名）；空/非法路径回退 "default"。
    /// 稳定且无需解析工程，替换文件即换方案。
    /// </summary>
    public static string GetSchemeKey(string? projectSourcePath)
        => string.IsNullOrWhiteSpace(projectSourcePath)
            ? "default"
            : System.IO.Path.GetFileNameWithoutExtension(projectSourcePath);

    /// <summary>数据目录：&lt;DataRoot&gt;\&lt;方案标识&gt;，确保目录存在后返回。</summary>
    public static string GetDataDirectory(string? projectSourcePath)
    {
        var dir = System.IO.Path.Combine(DataRoot, GetSchemeKey(projectSourcePath));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
