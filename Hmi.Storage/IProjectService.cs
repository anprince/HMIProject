using Hmi.Core;

namespace Hmi.Storage;

/// <summary>工程持久化服务</summary>
public interface IProjectService
{
    Task<Project> LoadAsync(string path, CancellationToken ct = default);
    Task SaveAsync(Project project, string path, CancellationToken ct = default);

    /// <summary>
    /// [兼容保留] 把工程连同运行时数据（如 modbuspro.dat / modbuspro.delta）一起打包回 .hproj 单文件，
    /// 使 .hproj 成为自包含文件（拷贝单文件即不遗漏数据）。
    /// dataDir 中存在的 modbuspro.dat / modbuspro.delta 会被一并纳入 ZIP。
    /// 注意：Runtime 退出路径已改为仅保存方案（SaveAsync），不再调用本方法回写数据；
    /// 仅当需要生成自包含分发包时才调用。
    /// </summary>
    Task SaveSelfContainedAsync(Project project, string dataDir, string path, CancellationToken ct = default);

    int CurrentSchemaVersion { get; }
}
