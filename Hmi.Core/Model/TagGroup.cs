namespace Hmi.Core;

/// <summary>变量分组：一组变量的容器（仿 RecipeGroup），每个分组是一个独立的小变量表</summary>
public sealed class TagGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public List<Tag> Tags { get; set; } = new();
}

/// <summary>
/// 变量表的展示辅助项（纯字符串、零依赖，供 Studio 属性面板下拉 / 弹窗列表显示"分组.变量名"用）。
/// 仅用于 UI 展示与回填定位，不参与序列化与运行时解析。
/// </summary>
public sealed class TagItem
{
    public string GroupName { get; set; } = "";
    public string TagName { get; set; } = "";

    /// <summary>全局唯一展示/索引 Key：分组.变量名（如 IO.Start）；无分组时退化为纯变量名。</summary>
    public string FullName => string.IsNullOrEmpty(GroupName) ? TagName : $"{GroupName}.{TagName}";

    /// <summary>ComboBox DisplayMemberPath 显示用（= FullName）。</summary>
    public string DisplayName => FullName;

    /// <summary>把一个分组展平成其 TagItem 集合。</summary>
    public static IEnumerable<TagItem> FromGroup(TagGroup group)
    {
        if (group == null) yield break;
        foreach (var t in group.Tags)
        {
            if (t == null || string.IsNullOrEmpty(t.Name)) continue;
            yield return new TagItem { GroupName = group.Name, TagName = t.Name };
        }
    }

    /// <summary>在集合中按 FullName 精确定位 TagItem（用于回填当前已绑定变量）。</summary>
    public static TagItem? FindByFullName(IEnumerable<TagItem> items, string? fullName)
    {
        if (string.IsNullOrEmpty(fullName) || items == null) return null;
        return items.FirstOrDefault(i => string.Equals(i.FullName, fullName, System.StringComparison.OrdinalIgnoreCase));
    }
}
