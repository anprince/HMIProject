// 注意：UseWPF=true 的项目，ImplicitUsings 用的是 WPF 命名空间集合（System/System.Linq/
// System.Windows.* 等），**不含 System.IO**——所以凡是用到 File/Directory/Path 的文件都要显式 using。
using System.IO;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Automation;

/// <summary>
/// 工程文件加载器：把 .hproj 包或开发模式目录加载成完整 Project 对象图，
/// 供离线工具（无 Studio/Runtime 进程）与联机宿主共用。
/// </summary>
/// <remarks>
/// 反序列化控件依赖 <c>WidgetJsonConverter</c> 的类型映射，而映射注册在
/// <see cref="WidgetTypeRegistration"/> 的静态构造里。不触发它，所有控件的 <c>$type</c>
/// 都无法解析 → 反序列化为 null → 被 <c>ProjectService</c> 静默 <c>RemoveAll</c>，
/// 表现为「画面还在、控件全没了」这种最难排查的静默数据缺失。
/// </remarks>
public static class ProjectFileLoader
{
    /// <summary>加载工程（.hproj 包或含 project.json 的目录）。</summary>
    /// <exception cref="ArgumentException">路径为空。</exception>
    /// <exception cref="FileNotFoundException">路径不存在。</exception>
    public static async Task<Project> LoadAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("工程路径为空", nameof(path));

        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException($"工程路径不存在: {path}", path);

        WidgetTypeRegistration.EnsureRegistered();

        return await new ProjectService().LoadAsync(path, ct);
    }
}
