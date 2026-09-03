using Hmi.Core;

namespace Hmi.Storage;

/// <summary>最近工程持久化接口</summary>
public interface IRecentProjectRepository
{
    /// <summary>加载最近工程列表</summary>
    Task<List<RecentProjectInfo>> LoadAsync(CancellationToken ct = default);

    /// <summary>添加或更新一条工程记录（自动去重、排序、截断到上限）</summary>
    Task AddOrUpdateAsync(string filePath, string name, CancellationToken ct = default);

    /// <summary>保存整个列表</summary>
    Task SaveAsync(List<RecentProjectInfo> list, CancellationToken ct = default);

    /// <summary>移除指定的工程记录</summary>
    Task RemoveAsync(string filePath, CancellationToken ct = default);

    /// <summary>存储路径</summary>
    string StoragePath { get; }
}
