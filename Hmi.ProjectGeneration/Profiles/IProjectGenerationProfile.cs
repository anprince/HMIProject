using Hmi.Core;
using Hmi.ProjectGeneration.Services;

namespace Hmi.ProjectGeneration.Profiles;

/// <summary>画面构建结果：画面列表 + 变量表里缺失的绑定名。</summary>
public sealed record ScreenGenerationResult(
    IReadOnlyList<Screen> Screens,
    IReadOnlyList<string> MissingTags);

/// <summary>
/// 项目生成 profile：把“版式、报警、配方、关键扫描变量”从通用流水线中分离。
/// 新项目优先新增配置；版式/规则不同时在同一个 <c>Hmi.ProjectGeneration</c> 库内增加 profile，
/// 不复制新的 C# 项目。
/// </summary>
public interface IProjectGenerationProfile
{
    string Name { get; }

    ScreenGenerationResult BuildScreens(IReadOnlyList<ImportedTag> tags, ImportOptions options);

    AlarmGroup? BuildAlarmGroup(IReadOnlyList<ImportedTag> tags, ImportOptions options);

    RecipeGroup? BuildRecipeGroup(IReadOnlyList<ImportedTag> tags, ImportOptions options);

    /// <summary>该变量是否必须用更快的扫描周期（关键状态/报警/产量等）。</summary>
    bool IsCriticalTag(string name);
}
