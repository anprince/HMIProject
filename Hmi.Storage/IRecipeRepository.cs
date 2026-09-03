using Hmi.Core;

namespace Hmi.Storage;

/// <summary>配方仓储接口——JSON 文件持久化</summary>
public interface IRecipeRepository
{
    /// <summary>加载所有配方组</summary>
    Task<List<RecipeGroup>> LoadGroupsAsync(string basePath, CancellationToken ct = default);

    /// <summary>保存配方组列表</summary>
    Task SaveGroupsAsync(string basePath, List<RecipeGroup> groups, CancellationToken ct = default);
}
