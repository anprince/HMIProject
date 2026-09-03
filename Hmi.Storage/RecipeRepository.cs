using System.Text.Json;
using Hmi.Core;

namespace Hmi.Storage;

/// <summary>配方仓储——JSON 文件持久化（与工程持久化模式一致）</summary>
public sealed class RecipeRepository : IRecipeRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public Task<List<RecipeGroup>> LoadGroupsAsync(string basePath, CancellationToken ct = default)
    {
        var recipesDir = Path.Combine(basePath, "Recipes");
        var groups = new List<RecipeGroup>();

        if (!Directory.Exists(recipesDir))
            return Task.FromResult(groups);

        foreach (var file in Directory.GetFiles(recipesDir, "*.json"))
        {
            try
            {
                var json = File.ReadAllText(file);
                var group = JsonSerializer.Deserialize<RecipeGroup>(json, JsonOptions);
                if (group != null) groups.Add(group);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load recipe file {file}: {ex.Message}");
            }
        }

        return Task.FromResult(groups);
    }

    public async Task SaveGroupsAsync(string basePath, List<RecipeGroup> groups, CancellationToken ct = default)
    {
        var recipesDir = Path.Combine(basePath, "Recipes");
        Directory.CreateDirectory(recipesDir);

        foreach (var group in groups)
        {
            var filePath = Path.Combine(recipesDir, $"{group.Id}.json");
            var json = JsonSerializer.Serialize(group, JsonOptions);
            await File.WriteAllTextAsync(filePath, json, ct);
        }
    }
}
