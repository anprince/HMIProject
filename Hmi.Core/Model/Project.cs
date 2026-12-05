namespace Hmi.Core;

/// <summary>工程根对象</summary>
public sealed class Project
{
    /// <summary>
    /// 工程格式版本。<see cref="Hmi.Core"/> 不持有"当前版本"常量（它属于 Hmi.Storage 的 IProjectService），
    /// 这里只给新建工程的默认值，须与 <c>ProjectService.CurrentSchemaVersion</c> 保持一致。
    /// </summary>
    public const int CurrentFormatVersion = 2;

    public int SchemaVersion { get; set; } = CurrentFormatVersion;
    public string Name { get; set; } = "";
    public string? Author { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public SizeD BaseResolution { get; set; } = new(1024, 768);
    public string DefaultLanguage { get; set; } = "zh";
    public int GlobalScanIntervalMs { get; set; } = 200;
    public string? StartScreenId { get; set; }
    public List<DeviceConfig> Devices { get; set; } = new();
    public List<TagGroup> TagGroups { get; set; } = new();
    public List<Screen> Screens { get; set; } = new();
    public List<AlarmGroup> AlarmGroups { get; set; } = new();
    public List<SampleGroup> SampleGroups { get; set; } = new();
    public List<RecipeGroup> Recipes { get; set; } = new();
    public List<User> Users { get; set; } = new();
    public Dictionary<string, string> Languages { get; set; } = new();
    public List<ScriptDef> Scripts { get; set; } = new();
    /// <summary>脚本引用的第三方 DLL 路径列表（相对路径或绝对路径）</summary>
    public List<string> ScriptReferences { get; set; } = new();
    public RuntimeSettings Runtime { get; set; } = new();

    // ─── 窗口便捷查询 ───

    /// <summary>按 ID 查找画面（null 安全）</summary>
    public Screen? FindScreen(string? id) =>
        id != null ? Screens.FirstOrDefault(s => s.Id == id) : null;

    /// <summary>全部变量的扁平视图（跨全部分组展平，供轮询/脚本/映射字典等消费）</summary>
    public IEnumerable<Tag> AllTags => TagGroups.SelectMany(g => g.Tags);

    /// <summary>全部报警定义的扁平视图（跨全部报警分组展平，供轮询/报警评估等消费）</summary>
    public IEnumerable<AlarmDef> AllAlarms => AlarmGroups.SelectMany(g => g.Alarms);

    /// <summary>
    /// 确保每个 Tag 的 GroupName 已按所属分组反向填充（幂等）。加载工程后调用，
    /// 使 <see cref="Tag.FullName"/>（分组.变量名）可用作运行时全局唯一 Key。
    /// </summary>
    public void FillTagGroupNames()
    {
        foreach (var g in TagGroups)
        {
            if (g == null || string.IsNullOrEmpty(g.Name)) continue;
            foreach (var t in g.Tags)
            {
                if (t != null)
                    t.GroupName = g.Name;
            }
        }
    }
}
