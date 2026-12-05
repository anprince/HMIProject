using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>
/// 从当前 CLR 模型反射导出"当前格式契约"：每个控件的字段名、JSON 类型、说明。
/// <para>
/// 不另外维护一份 schema 文档——文档会漂移，反射不会。
/// 离线工具（<c>--schema</c>）、AI 修复材料、Studio 的诊断对话框都从这里取，
/// 保证"给人看的"和"给 AI 看的"是同一份事实。
/// </para>
/// </summary>
public static class WidgetSchemaDump
{
    /// <summary>导出全部已注册控件的契约。</summary>
    public static string BuildFull()
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# 当前工程格式契约（schemaVersion = {Project.CurrentFormatVersion}）");
        builder.AppendLine();
        builder.AppendLine($"已注册控件类型 {WidgetJsonConverter.KnownTypes.Count} 个：");
        builder.AppendLine(string.Join("、", WidgetJsonConverter.KnownTypes.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        builder.AppendLine();

        // 同一个 Type 可能注册了多个鉴别名（历史别名），只导一次契约
        foreach (var group in WidgetJsonConverter.KnownTypes
                     .GroupBy(p => p.Value)
                     .OrderBy(g => g.Min(p => p.Key), StringComparer.Ordinal))
        {
            var names = string.Join(" / ", group.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal));
            builder.AppendLine($"## {names}");
            builder.AppendLine(DescribeType(group.Key));
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>只导出指定控件类型的契约（prompt 内联用，控制体积）。</summary>
    public static string BuildForTypes(IEnumerable<Type> types)
    {
        var builder = new StringBuilder();
        foreach (var type in types.Distinct().OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            builder.AppendLine($"## {WidgetJsonConverter.ComputeDiscriminator(type)}");
            builder.AppendLine(DescribeType(type));
            builder.AppendLine();
        }
        return builder.ToString().TrimEnd();
    }

    /// <summary>单个类型的字段清单（含基类继承字段）。</summary>
    public static string DescribeType(Type type)
    {
        var builder = new StringBuilder();
        builder.AppendLine("| 字段 | 类型 | 说明 |");
        builder.AppendLine("|------|------|------|");

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var members = new List<(string Name, string TypeName, string Note)>();

        foreach (var prop in type.GetProperties(flags))
        {
            if (prop.GetIndexParameters().Length > 0) continue;
            if (prop.GetMethod is not { IsPublic: true }) continue;
            if (Attribute.IsDefined(prop, typeof(JsonIgnoreAttribute))) continue;

            members.Add((
                JsonNamingPolicy.CamelCase.ConvertName(prop.Name),
                FriendlyTypeName(prop.PropertyType),
                DescribeFromAttribute(prop) ?? (prop.CanWrite ? "" : "（只读）")));
        }

        foreach (var field in type.GetFields(flags))
        {
            if (Attribute.IsDefined(field, typeof(JsonIgnoreAttribute))) continue;
            members.Add((
                JsonNamingPolicy.CamelCase.ConvertName(field.Name),
                FriendlyTypeName(field.FieldType),
                DescribeFromAttribute(field) ?? ""));
        }

        foreach (var member in members.OrderBy(m => m.Name, StringComparer.Ordinal))
            builder.AppendLine($"| {member.Name} | {member.TypeName} | {member.Note} |");

        return builder.ToString().TrimEnd();
    }

    private static string? DescribeFromAttribute(MemberInfo member)
        => member.GetCustomAttribute<DescriptionAttribute>()?.Description;

    /// <summary>把 CLR 类型渲染成人/模型都能读的类型名。</summary>
    public static string FriendlyTypeName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null) return FriendlyTypeName(underlying) + "?";

        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(int) || type == typeof(long)) return "int";
        if (type == typeof(double) || type == typeof(float) || type == typeof(decimal)) return "number";
        if (type == typeof(DateTime)) return "datetime";
        if (type == typeof(ColorArgb)) return "color";
        if (type == typeof(byte[])) return "base64";
        if (type.IsEnum) return "enum(" + string.Join("/", Enum.GetNames(type)) + ")";

        if (type.IsArray) return FriendlyTypeName(type.GetElementType()!) + "[]";

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();
            if (definition == typeof(List<>) || definition == typeof(IList<>) || definition == typeof(IEnumerable<>))
                return FriendlyTypeName(args[0]) + "[]";
            if (definition == typeof(Dictionary<,>))
                return $"object<{FriendlyTypeName(args[0])}, {FriendlyTypeName(args[1])}>";
        }

        if (typeof(Widget).IsAssignableFrom(type))
            return "widget(" + WidgetJsonConverter.ComputeDiscriminator(type) + ")";

        return type.Name;
    }
}
