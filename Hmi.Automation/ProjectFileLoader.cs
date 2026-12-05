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
/// <see cref="WidgetTypeRegistration"/> 的静态构造里。严格模式下"未注册"不再是被静默跳过，
/// 而是**整份工程判为未知控件**（`UNKNOWN_WIDGET_TYPE`），所以这里显式触发一次注册；
/// Hmi.Controls 另有模块初始化器兜底，但工具类不应依赖调用顺序。
/// </remarks>
public static class ProjectFileLoader
{
    /// <summary>加载工程（.hproj 包或含 project.json 的目录）。</summary>
    /// <exception cref="ArgumentException">路径为空。</exception>
    /// <exception cref="FileNotFoundException">路径不存在。</exception>
    /// <exception cref="ProjectFormatException">工程结构与当前程序不兼容（异常里带结构化诊断）。</exception>
    public static async Task<Project> LoadAsync(string path, CancellationToken ct = default)
    {
        var result = await TryLoadAsync(path, ct);
        if (result.Project != null) return result.Project;

        throw new ProjectFormatException(path, result.Report ?? new ProjectFormatReport { ProjectPath = path });
    }

    /// <summary>
    /// 加载工程并返回诊断结果（不抛格式异常）。
    /// 自动化/工具场景用这个，才能把"哪个控件哪个字段不兼容"原样回传给调用方。
    /// </summary>
    public static async Task<ProjectLoadResult> TryLoadAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("工程路径为空", nameof(path));

        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException($"工程路径不存在: {path}", path);

        WidgetTypeRegistration.EnsureRegistered();

        return await new ProjectService().TryLoadAsync(path, ct);
    }
}
