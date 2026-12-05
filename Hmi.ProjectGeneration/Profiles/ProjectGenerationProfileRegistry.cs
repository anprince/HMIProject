namespace Hmi.ProjectGeneration.Profiles;

/// <summary>profile 名称解析。未识别的名称直接报错，避免静默生成错误版式。</summary>
public static class ProjectGenerationProfileRegistry
{
    public static IProjectGenerationProfile Resolve(string? name)
    {
        var profile = string.IsNullOrWhiteSpace(name) ? VietnamScrewProfile.ProfileName : name.Trim();
        return profile.ToLowerInvariant() switch
        {
            VietnamScrewProfile.ProfileName => new VietnamScrewProfile(),
            _ => throw new InvalidOperationException(
                $"未知的工程生成 profile：{profile}（当前可用：{VietnamScrewProfile.ProfileName}）")
        };
    }
}
