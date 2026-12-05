using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Hmi.Core;

/// <summary>一条待生成的词条：控件、文本属性、配对 Key 属性、建议 Key 与原文。</summary>
public sealed record WidgetTextKeyEntry(
    Widget Widget,
    string ScreenName,
    string WidgetName,
    string PropertyName,
    string KeyPropertyName,
    string Key,
    string Text);

/// <summary>扫描结果；<see cref="WidgetTextKeyGenerator.Apply"/> 之前不修改工程。</summary>
public sealed class WidgetTextKeyPlan
{
    public List<WidgetTextKeyEntry> Entries { get; } = new();
    public int Total => Entries.Count;
}

/// <summary>
/// 把画面字面量批量生成显式词条 Key：只填空 Key，不覆盖已有配置；
/// 原文写入默认语言词条表，其它语言建空条目（待翻译）。
/// </summary>
/// <remarks>
/// 纯 Core 逻辑（不依赖 WPF），Studio 只负责确认框与调用。配对规则与
/// <see cref="WidgetTextKeyMigration"/> 一致：字符串属性 <c>Foo</c> 对应 <c>FooKey</c>，
/// 没有配对 Key 的属性（如 <c>TagName</c>、<c>DirectAddress</c>）自动跳过。
/// </remarks>
public static class WidgetTextKeyGenerator
{
    private static readonly ConcurrentDictionary<Type, Widget> DefaultInstances = new();

    /// <summary>扫描工程，返回待生成的词条计划（不修改工程）。</summary>
    public static WidgetTextKeyPlan Scan(Project? project)
    {
        var plan = new WidgetTextKeyPlan();
        if (project?.Screens == null) return plan;

        var used = new HashSet<string>(BuiltInLanguagePack.AllKeys(project.Languages), StringComparer.Ordinal);
        foreach (var widget in AllWidgets(project))
            foreach (var keyProp in KeyProperties(widget))
                if (keyProp.GetValue(widget) is string key && !string.IsNullOrWhiteSpace(key))
                    used.Add(key);

        foreach (var screen in project.Screens)
        {
            if (screen?.Widgets == null) continue;
            var screenName = string.IsNullOrWhiteSpace(screen.Name) ? "Screen" : screen.Name;

            foreach (var widget in EnumerateDeep(screen.Widgets))
            {
                if (widget == null) continue;
                var widgetName = string.IsNullOrWhiteSpace(widget.Name) ? widget.GetType().Name : widget.Name;

                foreach (var (textProp, keyProp) in TextKeyPairs(widget))
                {
                    if (textProp.GetValue(widget) is not string text || string.IsNullOrWhiteSpace(text)) continue;
                    if (text.StartsWith("@lang:", StringComparison.Ordinal)) continue;
                    if (IsDefaultText(widget, textProp, text)) continue;
                    if (keyProp.GetValue(widget) is string existing && !string.IsNullOrWhiteSpace(existing)) continue;

                    var baseKey = $"{screenName}.{widgetName}.{textProp.Name}";
                    var key = MakeUnique(baseKey, used);
                    used.Add(key);
                    plan.Entries.Add(new WidgetTextKeyEntry(
                        widget, screenName, widgetName, textProp.Name, keyProp.Name, key, text));
                }
            }
        }

        return plan;
    }

    /// <summary>
    /// 把计划写入工程：设置 Key，原文写进默认语言词条表，其它语言建空词条（待翻译）。返回写入条数。
    /// </summary>
    public static int Apply(Project? project, WidgetTextKeyPlan? plan)
    {
        if (project == null || plan == null || plan.Entries.Count == 0) return 0;

        var sourceLang = string.IsNullOrWhiteSpace(project.DefaultLanguage) ? "zh" : project.DefaultLanguage;
        project.Languages ??= new Dictionary<string, string>();
        var tables = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        // 默认语言表损坏必须中止（保留用户可手工修复的 JSON）；其它语言损坏则整表跳过，不覆盖
        tables[sourceLang] = ReadTable(project.Languages, sourceLang);
        foreach (var lang in project.Languages.Keys.ToList())
        {
            if (string.Equals(lang, sourceLang, StringComparison.Ordinal)) continue;
            if (TryReadTable(project.Languages, lang) is { } table)
                tables[lang] = table;
        }

        var sourceTable = tables[sourceLang];
        var written = 0;

        foreach (var entry in plan.Entries)
        {
            var keyProp = entry.Widget.GetType().GetProperty(
                entry.KeyPropertyName, BindingFlags.Public | BindingFlags.Instance);
            if (keyProp == null || !keyProp.CanWrite || keyProp.PropertyType != typeof(string)) continue;

            keyProp.SetValue(entry.Widget, entry.Key);
            sourceTable[entry.Key] = entry.Text;

            // 其它语言建空条目：翻译管理里能直接看到"这条还没翻译"，运行时空译文回退默认语言
            foreach (var (lang, table) in tables)
            {
                if (string.Equals(lang, sourceLang, StringComparison.Ordinal)) continue;
                if (!table.ContainsKey(entry.Key)) table[entry.Key] = "";
            }

            written++;
        }

        if (written == 0) return 0;

        foreach (var (lang, table) in tables)
            project.Languages[lang] = JsonSerializer.Serialize(table);
        return written;
    }

    /// <summary>生成确认框文本：总数、按画面统计、前 N 条 Key 预览。</summary>
    public static string BuildSummary(WidgetTextKeyPlan? plan, string? language, int previewLimit = 10)
    {
        if (plan == null || plan.Entries.Count == 0) return "";
        var lang = string.IsNullOrWhiteSpace(language) ? "zh" : language;
        var limit = Math.Max(0, previewLimit);

        var sb = new StringBuilder();
        sb.AppendLine($"将生成 {plan.Total} 个词条 Key（原文写入 {lang}，其它语言建空词条待翻译，缺译文时运行端回退 {lang}）：");
        foreach (var group in plan.Entries.GroupBy(e => e.ScreenName, StringComparer.Ordinal))
            sb.AppendLine($"  {group.Key}: {group.Count()}");

        if (limit > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"前 {Math.Min(limit, plan.Total)} 条：");
            foreach (var entry in plan.Entries.Take(limit))
                sb.AppendLine($"  {entry.ScreenName}.{entry.WidgetName}.{entry.PropertyName} → {entry.Key}");

            if (plan.Total > limit) sb.AppendLine($"  … 其余 {plan.Total - limit} 条");
        }
        return sb.ToString().TrimEnd();
    }

    private static IEnumerable<Widget> AllWidgets(Project project)
        => project.Screens.Where(s => s?.Widgets != null).SelectMany(s => EnumerateDeep(s!.Widgets));

    private static IEnumerable<Widget> EnumerateDeep(IEnumerable<Widget> widgets)
    {
        foreach (var widget in widgets)
        {
            if (widget == null) continue;
            yield return widget;
            foreach (var child in EnumerateDeep(GetChildWidgets(widget)))
                yield return child;
        }
    }

    /// <summary>Hmi.Core 不能引用 Hmi.Controls，组容器的子控件按“IEnumerable&lt;Widget&gt; 属性”反射取。</summary>
    private static IEnumerable<Widget> GetChildWidgets(Widget widget)
    {
        foreach (var prop in widget.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            if (!typeof(IEnumerable<Widget>).IsAssignableFrom(prop.PropertyType)) continue;
            if (prop.GetValue(widget) is not IEnumerable<Widget> children) continue;

            foreach (var child in children)
                if (child != null) yield return child;
        }
    }

    private static IEnumerable<PropertyInfo> KeyProperties(Widget widget)
        => TextKeyPairs(widget).Select(pair => pair.Key);

    private static IEnumerable<(PropertyInfo Text, PropertyInfo Key)> TextKeyPairs(Widget widget)
    {
        var props = widget.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.CanRead && p.CanWrite
                        && p.GetIndexParameters().Length == 0)
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        foreach (var textProp in props)
        {
            if (textProp.Name.EndsWith("Key", StringComparison.Ordinal)) continue;
            var keyProp = props.FirstOrDefault(p => p.Name == textProp.Name + "Key");
            if (keyProp == null && textProp.Name.EndsWith("Text", StringComparison.Ordinal)
                                && textProp.Name.Length > 4)
            {
                keyProp = props.FirstOrDefault(p => p.Name == textProp.Name[..^4] + "Key");
            }
            if (keyProp != null) yield return (textProp, keyProp);
        }
    }

    private static string MakeUnique(string baseKey, HashSet<string> used)
    {
        if (!used.Contains(baseKey)) return baseKey;
        for (var n = 2; ; n++)
        {
            var candidate = $"{baseKey}_{n}";
            if (!used.Contains(candidate)) return candidate;
        }
    }

    private static Dictionary<string, string> ReadTable(Dictionary<string, string> languages, string lang)
    {
        if (!languages.TryGetValue(lang, out var json) || string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"默认语言 '{lang}' 的词条表不是合法 JSON，已中止写入以免覆盖：" + ex.Message, ex);
        }
    }

    /// <summary>读取非默认语言词条表；表损坏时返回 null（调用方跳过该语言，保留原 JSON 供人工修复）。</summary>
    private static Dictionary<string, string>? TryReadTable(Dictionary<string, string> languages, string lang)
    {
        try
        {
            return ReadTable(languages, lang);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsDefaultText(Widget widget, PropertyInfo prop, string text)
    {
        var fresh = DefaultInstances.GetOrAdd(widget.GetType(), type =>
        {
            try { return (Widget)Activator.CreateInstance(type)!; }
            catch { return widget; }
        });

        if (ReferenceEquals(fresh, widget)) return false;
        return prop.GetValue(fresh) is string def && string.Equals(def, text, StringComparison.Ordinal);
    }
}
