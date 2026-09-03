using System.Text.Json;
using Hmi.Core;

namespace Hmi.Storage;

/// <summary>最近工程JSON持久化实现</summary>
public sealed class RecentProjectRepository : IRecentProjectRepository
{
    private const int MaxRecentCount = 10;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly SemaphoreSlim _lock = new(1, 1);

    public string StoragePath { get; }

    public RecentProjectRepository()
    {
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HmiStudio");
        Directory.CreateDirectory(appData);
        StoragePath = Path.Combine(appData, "recent.json");
    }

    public async Task<List<RecentProjectInfo>> LoadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (!File.Exists(StoragePath))
                return new List<RecentProjectInfo>();

            var json = await File.ReadAllTextAsync(StoragePath, ct);
            var list = JsonSerializer.Deserialize<List<RecentProjectInfo>>(json, JsonOptions);
            return list?.Where(p => File.Exists(p.FilePath)).ToList() ?? new List<RecentProjectInfo>();
        }
        catch
        {
            // 文件损坏或不存在时返回空列表
            return new List<RecentProjectInfo>();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddOrUpdateAsync(string filePath, string name, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var list = await LoadUnlockedAsync(ct);

            // 去重：移除同路径的旧记录
            list.RemoveAll(p => string.Equals(p.FilePath, filePath, StringComparison.OrdinalIgnoreCase));

            // 插入新记录到头部
            list.Insert(0, new RecentProjectInfo
            {
                FilePath = filePath,
                Name = name,
                LastOpened = DateTime.Now
            });

            // 截断到上限
            while (list.Count > MaxRecentCount)
                list.RemoveAt(list.Count - 1);

            await SaveUnlockedAsync(list, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(List<RecentProjectInfo> list, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await SaveUnlockedAsync(list, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string filePath, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var list = await LoadUnlockedAsync(ct);
            list.RemoveAll(p => string.Equals(p.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            await SaveUnlockedAsync(list, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<RecentProjectInfo>> LoadUnlockedAsync(CancellationToken ct)
    {
        if (!File.Exists(StoragePath))
            return new List<RecentProjectInfo>();

        var json = await File.ReadAllTextAsync(StoragePath, ct);
        var list = JsonSerializer.Deserialize<List<RecentProjectInfo>>(json, JsonOptions);
        return list?.Where(p => File.Exists(p.FilePath)).ToList() ?? new List<RecentProjectInfo>();
    }

    private async Task SaveUnlockedAsync(List<RecentProjectInfo> list, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(list, JsonOptions);
        await File.WriteAllTextAsync(StoragePath, json, ct);
    }
}
