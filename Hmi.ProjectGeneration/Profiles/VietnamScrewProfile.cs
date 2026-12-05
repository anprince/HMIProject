using Hmi.Core;
using Hmi.ProjectGeneration.Services;

namespace Hmi.ProjectGeneration.Profiles;

/// <summary>
/// 越南螺丝机默认 profile：复用现有 19 屏版式、报警/配方规则与关键扫描变量判定。
/// </summary>
public sealed class VietnamScrewProfile : IProjectGenerationProfile
{
    public const string ProfileName = "vietnam-screw";

    public string Name => ProfileName;

    public ScreenGenerationResult BuildScreens(IReadOnlyList<ImportedTag> tags, ImportOptions options)
    {
        var builder = new ScreenBuilder(tags, options);
        return new ScreenGenerationResult(builder.Build(), builder.MissingTags);
    }

    public AlarmGroup? BuildAlarmGroup(IReadOnlyList<ImportedTag> tags, ImportOptions options)
    {
        var group = new AlarmRecipeBuilder(tags, options).BuildAlarmGroup();
        return group.Alarms.Count > 0 ? group : null;
    }

    public RecipeGroup? BuildRecipeGroup(IReadOnlyList<ImportedTag> tags, ImportOptions options)
    {
        var group = new AlarmRecipeBuilder(tags, options).BuildRecipeGroup();
        return group.Recipes.Count > 0 ? group : null;
    }

    /// <summary>关键状态位/关键数值提到 200ms；其余被画面引用的一律 500ms。</summary>
    public bool IsCriticalTag(string name)
    {
        if (name is "AutoMode" or "ManualMode" or "Automatic" or "Manually"
            or "Faulting" or "E_Stoping" or "Pausing" or "MachineState1" or "总颗数")
            return true;

        if (name.StartsWith("Alarm_", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("afactPosition[", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("PowerStatus[", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Contains("有料", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Contains("进料", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
