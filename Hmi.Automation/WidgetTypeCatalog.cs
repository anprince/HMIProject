using System.Reflection;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Automation;

public sealed record WidgetPropertyInfoDto(string Name, string Type, string? Default);

public sealed record WidgetTypeInfoDto(
    string Type, string ClassName, string? Description, IReadOnlyList<WidgetPropertyInfoDto> Properties);

/// <summary>
/// 控件类型目录：扫描 Hmi.Controls 程序集里的全部 Widget 子类，导出「类型名 + 可写属性」。
/// </summary>
/// <remarks>
/// agent 必须先查它拿到准确的类型名与属性名——名字猜错时 add_widget 会失败或静默丢属性。
/// 结果进程级缓存（反射 50+ 类型开销不小，而控件类型在运行期不会变）。
/// </remarks>
public static class WidgetTypeCatalog
{
    private static readonly Lazy<IReadOnlyList<WidgetTypeInfoDto>> Cache = new(Build);

    public static IReadOnlyList<WidgetTypeInfoDto> List(string? type = null)
    {
        var all = Cache.Value;
        if (string.IsNullOrWhiteSpace(type)) return all;

        return all.Where(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase)
                           || string.Equals(t.ClassName, type, StringComparison.OrdinalIgnoreCase))
                  .ToList();
    }

    private static IReadOnlyList<WidgetTypeInfoDto> Build()
    {
        var assembly = typeof(WidgetTypeRegistration).Assembly;

        return assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(Widget).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(BuildInfo)
            .ToList();
    }

    private static WidgetTypeInfoDto BuildInfo(Type t)
    {
        object? instance = null;
        try { instance = Activator.CreateInstance(t); }
        catch { /* 无参构造异常时默认值留空，不影响类型与属性清单 */ }

        var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0)
            .Select(p => new WidgetPropertyInfoDto(p.Name, FriendlyTypeName(p.PropertyType), DefaultOf(instance, p)))
            .ToList();

        var description = t.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;

        return new WidgetTypeInfoDto(Discriminator(t), t.Name, description, props);
    }

    private static string Discriminator(Type t)
        => t.Name.EndsWith("Widget", StringComparison.Ordinal) ? t.Name[..^"Widget".Length] : t.Name;

    private static string FriendlyTypeName(Type t)
    {
        // 可空值类型要拆开看内部类型，否则一律显示成无意义的 "Nullable"
        var underlying = Nullable.GetUnderlyingType(t);
        if (underlying != null) return FriendlyTypeName(underlying) + "?";

        return t.IsEnum ? $"enum({string.Join("/", Enum.GetNames(t))})"
             : t == typeof(ColorArgb) ? "颜色(#RRGGBB)"
             : t == typeof(bool) ? "Bool"
             : t.IsGenericType ? t.Name[..t.Name.IndexOf('`')]
             : t.Name;
    }

    private static string? DefaultOf(object? instance, PropertyInfo prop)
    {
        if (instance == null) return null;

        // Id 每次实例化都不同，作为「默认值」展示会误导
        if (prop.Name == "Id") return null;

        // 集合/复杂类型的 ToString 无意义（会打印 System.Collections.Generic.List`1[...]），不给默认值
        var t = prop.PropertyType;
        if (t != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(t)) return null;

        try
        {
            return prop.GetValue(instance) switch
            {
                null => null,
                ColorArgb c => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}",
                var v => v.ToString(),
            };
        }
        catch { return null; }
    }
}
