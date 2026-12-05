using System.Text.RegularExpressions;
using Hmi.Core;

namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// 从导入的变量生成报警定义与配方组。报警消息优先使用 PLC/HMI 注释；
/// 气缸、伺服、安全、其它四个 Alarm_ 数组按位展开，轴报警按 A0~A11 的报警位生成。
/// </summary>
public sealed class AlarmRecipeBuilder
{
    private static readonly Regex AxisAlarmRegex = new(
        @"^A\d+\.A\.(AxisAlarm|PosLimitAlm|NegLimitAlm|NotPowerOK|NotHomeOK|PosTimeout|TorQueAlm)$",
        RegexOptions.Compiled);

    /// <summary>占位文本（如「气缸报警 #12」）：表示该位在 PLC 里没有定义报警文本。</summary>
    private static readonly Regex PlaceholderMessageRegex = new(
        @"^(气缸|伺服|安全|其它)报警 #\d+$", RegexOptions.Compiled);

    private static readonly HashSet<string> SafetyTagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "安全门被打开", "EStopButton1", "EStopButton2", "EStopButton3"
    };

    private readonly List<ImportedTag> _tags;
    private readonly Dictionary<string, ImportedTag> _byName;
    private readonly ImportOptions _options;

    public AlarmRecipeBuilder(IEnumerable<ImportedTag> tags, ImportOptions options)
    {
        _tags = tags.ToList();
        _options = options;
        _byName = new Dictionary<string, ImportedTag>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in _tags)
            _byName.TryAdd(tag.Name, tag);
    }

    public AlarmGroup BuildAlarmGroup()
    {
        var group = new AlarmGroup { Name = "越南螺丝机报警" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tag in _tags)
        {
            if (!TryBuildAlarm(tag, out var alarm) || alarm == null) continue;
            if (!seen.Add(alarm.TagName)) continue;
            group.Alarms.Add(alarm);
        }

        return group;
    }

    public RecipeGroup BuildRecipeGroup()
    {
        var group = new RecipeGroup { Id = "recipe-product", Name = "产品配方" };
        var recipe = new Recipe { Name = "当前产品" };
        AddField(recipe, "ProductType", 0, 0, 999);
        AddField(recipe, "配方号", 0, 0, 9999);
        AddField(recipe, "配方选择", 0, 0, 9999);
        AddField(recipe, "下载的配方号", 0, 0, 9999);
        if (recipe.Fields.Count > 0)
            group.Recipes.Add(recipe);
        return group;
    }

    private void AddField(Recipe recipe, string tagName, object value, double? min, double? max)
    {
        if (!_byName.TryGetValue(tagName, out var tag)) return;
        recipe.Fields.Add(new RecipeField
        {
            TagName = FullName(tag),
            Value = value,
            Min = min,
            Max = max
        });
    }

    private bool TryBuildAlarm(ImportedTag tag, out AlarmDef? alarm)
    {
        alarm = null;
        if (tag.DataType != DataType.Bool) return false;

        var isAlarmArray = tag.Group == "报警" && tag.Name.StartsWith("Alarm_", StringComparison.OrdinalIgnoreCase);
        var isAxisAlarm = _options.Alarm.IncludeAxisAlarms && AxisAlarmRegex.IsMatch(tag.Name);
        var isSafety = SafetyTagNames.Contains(tag.Name);
        if (!isAlarmArray && !isAxisAlarm && !isSafety) return false;

        var priority = ResolvePriority(tag);
        var message = string.IsNullOrWhiteSpace(tag.Comment)
            ? $"{tag.Name} 报警"
            : tag.Comment!;

        // 报警数组里 PLC 未定义文本的位（占位「气缸报警 #12」这种）不生成报警定义：
        // PLC 实际只用到 Alarm_0 前 12 位、Alarm_1 前 7 位、Alarm_2 前 4 位、Alarm_3 前 22 位。
        if (isAlarmArray && PlaceholderMessageRegex.IsMatch(message)) return false;

        alarm = new AlarmDef
        {
            Id = $"alm-{tag.Group}-{tag.Name}".Replace('.', '-').Replace('[', '-').Replace(']', '-'),
            DataSource = DataSourceType.Variable,
            TagName = FullName(tag),
            Condition = CompareOp.Equal,
            Threshold = 1,
            Priority = priority,
            Message = message,
            RequiresAck = true,
            Group = tag.Group,
            DelayMs = priority >= 9 ? 0 : 500,
            Deadband = 0,
            DisplayColor = priority >= 9
                ? new ColorArgb(255, 255, 77, 79)
                : new ColorArgb(255, 255, 169, 64),
            Enabled = true
        };
        return true;
    }

    private static int ResolvePriority(ImportedTag tag)
    {
        if (tag.Group == "报警")
        {
            if (tag.Name.StartsWith("Alarm_2", StringComparison.OrdinalIgnoreCase)) return 9; // 安全
            if (tag.Name.StartsWith("Alarm_1", StringComparison.OrdinalIgnoreCase)) return 7; // 伺服
            if (tag.Name.StartsWith("Alarm_3", StringComparison.OrdinalIgnoreCase)) return 4; // 其它
            return 5; // 气缸
        }

        if (SafetyTagNames.Contains(tag.Name)) return 10;
        return 6;
    }

    private static string FullName(ImportedTag tag) => $"{tag.Group}.{tag.Name}";
}
