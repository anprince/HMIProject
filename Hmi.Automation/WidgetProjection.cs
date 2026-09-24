using System.Reflection;
using System.Text.Json.Serialization;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>Widget → 属性字典投影（反射 + 排除规则）。</summary>
public static class WidgetProjection
{
    private const int MaxStringLength = 512;

    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // 内嵌图片二进制：base64 后可能数 MB，且 agent 无法通过工具写入，导出只会误导
        "ImageData",
    };

    public static IReadOnlyDictionary<string, object?> ToPropertyMap(Widget w)
    {
        var map = new Dictionary<string, object?>();

        foreach (var prop in w.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            if (ExcludedNames.Contains(prop.Name)) continue;
            if (prop.GetCustomAttribute<JsonIgnoreAttribute>() != null) continue;
            // Id/Name 已在 WidgetSummary 顶层，避免重复
            if (prop.Name is nameof(Widget.Id) or nameof(Widget.Name)) continue;

            object? value;
            try { value = prop.GetValue(w); }
            catch { continue; }   // 个别属性的 getter 可能因未初始化状态抛异常，跳过即可

            map[prop.Name] = Simplify(value);
        }

        return map;
    }

    private static object? Simplify(object? value) => value switch
    {
        null => null,
        string s => s.Length > MaxStringLength ? s[..MaxStringLength] + "…(截断)" : s,
        byte[] b => $"<binary {b.Length} bytes>",
        ColorArgb c => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}",
        Enum e => e.ToString(),
        _ => value,
    };
}
