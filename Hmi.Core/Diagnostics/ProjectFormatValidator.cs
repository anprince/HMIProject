using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>
/// 工程 JSON 的结构校验器。**只在严格加载失败后走一次**（慢路径），正常打开零额外开销，
/// 因此可以放心用反射逐节点比对，换取"一次把所有问题说清楚"。
/// </summary>
/// <remarks>
/// 校验口径就是当前 CLR 模型本身：成员表由 <see cref="Project"/> 及各控件类型的公开属性/字段反射生成，
/// 不维护第二份 schema，避免文档与实际行为漂移。
/// 控件类型的已知集合来自 <see cref="WidgetJsonConverter.KnownTypes"/>（由 Hmi.Controls 静态注册）。
/// </remarks>
public static class ProjectFormatValidator
{
    /// <summary>递归深度上限（防御畸形文件）。</summary>
    public const int MaxDepth = 64;

    /// <summary>节点访问上限（防御超大文件把诊断拖死）。</summary>
    public const int MaxNodes = 500_000;

    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, MemberInfo>> MemberMapCache = new();
    private static readonly ConcurrentDictionary<MemberInfo, bool> NonNullableCache = new();
    private static readonly NullabilityInfoContext NullabilityContext = new();

    /// <summary>
    /// 校验已解析的工程 JSON，收集**全部**结构问题。
    /// </summary>
    /// <param name="document">project.json 的解析结果。</param>
    /// <param name="expectedSchemaVersion">当前程序支持的格式版本。</param>
    /// <param name="knownWidgetTypes">已知控件类型；默认取已注册的 <see cref="WidgetJsonConverter.KnownTypes"/>。</param>
    /// <param name="projectPath">工程路径（写入报告，便于 UI 展示）。</param>
    public static ProjectFormatReport Validate(
        JsonDocument document,
        int expectedSchemaVersion,
        IReadOnlyDictionary<string, Type>? knownWidgetTypes = null,
        string? projectPath = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var report = new ProjectFormatReport
        {
            ProjectPath = projectPath,
            GeneratedAt = DateTime.Now,
            SchemaVersionExpected = expectedSchemaVersion,
        };

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.InvalidJson,
                Severity = IssueSeverity.Error,
                JsonPath = "$",
                FixKind = IssueFixKind.NeedsAiRewrite,
                Message = "工程根节点不是 JSON 对象",
                Actual = root.ValueKind.ToString(),
                Expected = "Object",
            });
            return report;
        }

        report.SchemaVersionFound = ReadSchemaVersion(root);
        if (report.SchemaVersionFound != expectedSchemaVersion)
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.SchemaVersionMismatch,
                Severity = IssueSeverity.Warning,
                JsonPath = "schemaVersion",
                Expected = expectedSchemaVersion.ToString(),
                Actual = report.SchemaVersionFound.ToString(),
                FixKind = IssueFixKind.AutoFixable,
                Message = $"工程格式版本为 {report.SchemaVersionFound}，当前程序为 {expectedSchemaVersion}",
                Hint = "结构兼容时可直接打开；保存时会自动升级为当前版本。若结构不兼容，请先用升级工具转换",
            });
        }

        var ctx = new Ctx(report, knownWidgetTypes ?? WidgetJsonConverter.KnownTypes);

        if (!root.TryGetProperty("screens", out _))
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.MissingRequired,
                Severity = IssueSeverity.Error,
                JsonPath = "screens",
                FixKind = IssueFixKind.NeedsAiRewrite,
                Message = "工程缺少画面列表（screens），无法打开",
                Hint = "补一个至少包含一个画面的 screens 数组，或从备份恢复该字段",
            });
        }

        WalkObject(root, typeof(Project), "", ctx, 0, screenId: null);

        if (ctx.TooManyNodes)
        {
            report.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.InvalidJson,
                Severity = IssueSeverity.Warning,
                JsonPath = "$",
                FixKind = IssueFixKind.ManualReview,
                Message = $"工程结构过大（已访问超过 {MaxNodes} 个节点），诊断未覆盖全部内容",
            });
        }

        return report;
    }

    /// <summary>读取文件里的格式版本；缺失时按历史默认 1 处理。</summary>
    private static int ReadSchemaVersion(JsonElement root)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (!prop.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)) continue;
            return prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var v) ? v : 1;
        }
        return 1;
    }

    // ─── 遍历 ───

    private sealed class Ctx
    {
        public Ctx(ProjectFormatReport report, IReadOnlyDictionary<string, Type> knownTypes)
        {
            Report = report;
            KnownTypes = knownTypes;
        }

        public ProjectFormatReport Report { get; }
        public IReadOnlyDictionary<string, Type> KnownTypes { get; }
        public int Nodes { get; set; }
        public bool TooManyNodes => Nodes > MaxNodes;

        public void Add(ProjectFormatIssue issue)
        {
            if (!TooManyNodes) Report.Add(issue);
        }
    }

    private static void WalkObject(
        JsonElement value,
        Type type,
        string path,
        Ctx ctx,
        int depth,
        string? screenId,
        bool skipTypeDiscriminator = false)
    {
        if (depth > MaxDepth) return;

        var members = GetMemberMap(type);
        var widgetTypeName = typeof(Widget).IsAssignableFrom(type)
            ? WidgetJsonConverter.ComputeDiscriminator(type)
            : null;

        foreach (var prop in value.EnumerateObject())
        {
            if (++ctx.Nodes > MaxNodes) return;
            if (skipTypeDiscriminator && prop.Name == "$type") continue;

            if (!members.TryGetValue(prop.Name, out var member))
            {
                var suggestion = Suggest(prop.Name, members.Keys);
                ctx.Add(new ProjectFormatIssue
                {
                    Code = ProjectFormatCodes.UnmappedProperty,
                    Severity = IssueSeverity.Error,
                    JsonPath = Child(path, prop.Name),
                    ScreenId = screenId,
                    WidgetType = widgetTypeName,
                    Actual = prop.Name,
                    Expected = suggestion,
                    FixKind = IssueFixKind.NeedsAiRewrite,
                    Message = $"字段 \"{prop.Name}\" 不属于当前模型 {type.Name}（已改名、已删除，或来自更高版本）",
                    Hint = suggestion != null
                        ? $"疑似改名为 \"{suggestion}\"，请确认语义后映射"
                        : "确认该字段已废弃后可从文件中删除，否则需补回映射规则",
                });
                continue;
            }

            if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                // 显式 null 落在不可空引用类型上 → 加载后必空引用（如 "widgets": null）
                if (IsNonNullableReference(GetMemberType(member), member))
                {
                    ctx.Add(new ProjectFormatIssue
                    {
                        Code = ProjectFormatCodes.MissingRequired,
                        Severity = IssueSeverity.Error,
                        JsonPath = Child(path, prop.Name),
                        ScreenId = screenId,
                        WidgetType = widgetTypeName,
                        Expected = GetMemberType(member).Name,
                        Actual = "null",
                        FixKind = IssueFixKind.AutoFixable,
                        Message = $"必填成员 \"{prop.Name}\" 被写成了 null（应为 {GetMemberType(member).Name}）",
                        Hint = "删除该字段即可让模型使用默认值",
                    });
                }
                continue;
            }

            WalkValue(prop.Value, GetMemberType(member), Child(path, prop.Name), ctx, depth + 1, screenId, member);
        }
    }

    private static void WalkValue(
        JsonElement value,
        Type type,
        string path,
        Ctx ctx,
        int depth,
        string? screenId,
        MemberInfo? member = null)
    {
        if (depth > MaxDepth) return;
        if (++ctx.Nodes > MaxNodes) return;

        type = Nullable.GetUnderlyingType(type) ?? type;

        // byte[] 序列化为 base64 字符串，必须在集合分支之前拦下
        if (type == typeof(byte[])) return;

        if (value.ValueKind == JsonValueKind.Null)
        {
            if (IsNonNullableReference(type, member))
            {
                ctx.Add(new ProjectFormatIssue
                {
                    Code = ProjectFormatCodes.MissingRequired,
                    Severity = IssueSeverity.Error,
                    JsonPath = path,
                    ScreenId = screenId,
                    Expected = type.Name,
                    Actual = "null",
                    FixKind = IssueFixKind.AutoFixable,
                    Message = $"必填成员被写成了 null（应为 {type.Name}）",
                });
            }
            return;
        }

        // 字典：键是用户数据，不能按成员名校验；只校验值
        if (TryGetDictionaryValueType(type, out var dictValueType))
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                AddKindMismatch(ctx, path, screenId, type, value);
                return;
            }
            foreach (var entry in value.EnumerateObject())
                WalkValue(entry.Value, dictValueType, Child(path, entry.Name), ctx, depth + 1, screenId);
            return;
        }

        // 集合：逐元素校验
        if (TryGetCollectionElementType(type, out var elementType))
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                AddKindMismatch(ctx, path, screenId, type, value);
                return;
            }

            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (++ctx.Nodes > MaxNodes) return;

                // 数组里的 null 元素（如 List<Widget> 中出现 null）会在运行期引发空引用
                if (item.ValueKind == JsonValueKind.Null && IsNullElementInvalid(elementType))
                {
                    ctx.Add(new ProjectFormatIssue
                    {
                        Code = ProjectFormatCodes.MissingRequired,
                        Severity = IssueSeverity.Error,
                        JsonPath = Index(path, index),
                        ScreenId = screenId,
                        Expected = elementType.Name,
                        Actual = "null",
                        FixKind = IssueFixKind.AutoFixable,
                        Message = $"数组元素为 null（应为 {elementType.Name}）",
                        Hint = "删除该 null 元素即可",
                    });
                    index++;
                    continue;
                }

                // 画面元素自带 Id：用它做后续问题的画面归属
                var itemScreenId = screenId;
                if (typeof(Screen).IsAssignableFrom(elementType) && item.ValueKind == JsonValueKind.Object)
                    itemScreenId = ReadString(item, "id") ?? screenId;

                WalkValue(item, elementType, Index(path, index), ctx, depth + 1, itemScreenId);
                index++;
            }
            return;
        }

        // 控件多态：按 $type 决定具体类型
        if (typeof(Widget).IsAssignableFrom(type))
        {
            WalkWidget(value, type, path, ctx, depth, screenId);
            return;
        }

        if (IsLeaf(type)) return;

        if (value.ValueKind != JsonValueKind.Object)
        {
            AddKindMismatch(ctx, path, screenId, type, value);
            return;
        }

        WalkObject(value, type, path, ctx, depth, screenId);
    }

    private static void WalkWidget(JsonElement value, Type declaredType, string path, Ctx ctx, int depth, string? screenId)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            AddKindMismatch(ctx, path, screenId, declaredType, value);
            return;
        }

        var concrete = declaredType;
        if (declaredType == typeof(Widget) || declaredType.IsAbstract)
        {
            if (!value.TryGetProperty("$type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            {
                ctx.Add(new ProjectFormatIssue
                {
                    Code = ProjectFormatCodes.MissingTypeDiscriminator,
                    Severity = IssueSeverity.Error,
                    JsonPath = Child(path, "$type"),
                    ScreenId = screenId,
                    FixKind = IssueFixKind.NeedsAiRewrite,
                    Message = "控件缺少 $type 类型鉴别字段，无法确定控件类型",
                    Hint = "补回控件类型名（类名去掉 Widget 后缀，如 TextLabel / Button）",
                });
                return;
            }

            var discriminator = typeProp.GetString() ?? "";
            if (!ctx.KnownTypes.TryGetValue(discriminator, out var known))
            {
                var suggestion = Suggest(discriminator, ctx.KnownTypes.Keys);
                ctx.Add(new ProjectFormatIssue
                {
                    Code = ProjectFormatCodes.UnknownWidgetType,
                    Severity = IssueSeverity.Error,
                    JsonPath = Child(path, "$type"),
                    ScreenId = screenId,
                    WidgetType = discriminator,
                    Actual = discriminator,
                    Expected = suggestion,
                    FixKind = IssueFixKind.NeedsAiRewrite,
                    Message = $"未知控件类型 \"{discriminator}\"（当前程序支持 {ctx.KnownTypes.Count} 个鉴别名）",
                    Hint = suggestion != null
                        ? $"疑似改名为 \"{suggestion}\"，确认后可整体替换该控件的 $type"
                        : "该控件可能已被删除或来自更高版本；需人工确认等价控件后改写",
                });
                return;
            }

            concrete = known;
        }

        WalkObject(value, concrete, path, ctx, depth, screenId, skipTypeDiscriminator: true);
    }

    private static void AddKindMismatch(Ctx ctx, string path, string? screenId, Type expectedType, JsonElement actual)
    {
        var expectedKind = JsonKindOf(expectedType) ?? actual.ValueKind.ToString();
        ctx.Add(new ProjectFormatIssue
        {
            Code = ProjectFormatCodes.ValueTypeMismatch,
            Severity = IssueSeverity.Error,
            JsonPath = path,
            ScreenId = screenId,
            Expected = expectedKind,
            Actual = actual.ValueKind.ToString(),
            FixKind = IsCoercible(actual.ValueKind, expectedType) ? IssueFixKind.AutoFixable : IssueFixKind.NeedsAiRewrite,
            Message = $"值的类型不匹配：应为 {expectedKind}（{expectedType.Name}），实际为 {actual.ValueKind}",
        });
    }

    private static string? JsonKindOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string) || type == typeof(Guid) || type == typeof(DateTime)
            || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(byte[]))
            return JsonValueKind.String.ToString();
        if (type == typeof(bool)) return JsonValueKind.True.ToString();
        if (type.IsPrimitive || type == typeof(decimal)) return JsonValueKind.Number.ToString();
        if (type.IsEnum) return $"{JsonValueKind.String}/{JsonValueKind.Number}";
        if (type == typeof(ColorArgb)) return JsonValueKind.String.ToString();
        return JsonValueKind.Object.ToString();
    }

    private static bool IsCoercible(JsonValueKind actual, Type expectedType)
    {
        expectedType = Nullable.GetUnderlyingType(expectedType) ?? expectedType;
        if (actual == JsonValueKind.String)
            return expectedType.IsPrimitive || expectedType == typeof(decimal) || expectedType.IsEnum || expectedType == typeof(Guid);
        if (actual is JsonValueKind.Number)
            return expectedType == typeof(string) || expectedType.IsPrimitive || expectedType == typeof(decimal) || expectedType.IsEnum;
        if (actual is JsonValueKind.True or JsonValueKind.False) return expectedType == typeof(string);
        return false;
    }

    // ─── 类型判定 ───

    private static bool IsLeaf(Type type)
    {
        if (type.IsPrimitive || type.IsEnum) return true;
        if (type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime)
            || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid)
            || type == typeof(object) || type == typeof(ColorArgb))
            return true;

        // 接口/抽象（除 Widget 外）无法推断具体形状，不做猜测
        return type.IsInterface || type.IsAbstract;
    }

    private static bool TryGetDictionaryValueType(Type type, out Type valueType)
    {
        valueType = typeof(object);

        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(Dictionary<,>) || def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
            {
                valueType = type.GetGenericArguments()[1];
                return true;
            }
        }

        foreach (var contract in type.GetInterfaces())
        {
            if (!contract.IsGenericType) continue;
            var def = contract.GetGenericTypeDefinition();
            if (def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
            {
                valueType = contract.GetGenericArguments()[1];
                return true;
            }
        }

        return false;
    }

    private static bool TryGetCollectionElementType(Type type, out Type elementType)
    {
        elementType = typeof(object);

        if (type == typeof(string)) return false;

        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return elementType != null;
        }

        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(List<>) || def == typeof(IList<>) || def == typeof(ICollection<>)
                || def == typeof(IEnumerable<>) || def == typeof(IReadOnlyList<>) || def == typeof(IReadOnlyCollection<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }
        }

        foreach (var contract in type.GetInterfaces())
        {
            if (!contract.IsGenericType) continue;
            if (contract.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                elementType = contract.GetGenericArguments()[0];
                return true;
            }
        }

        return false;
    }

    // ─── 成员表 ───

    private static IReadOnlyDictionary<string, MemberInfo> GetMemberMap(Type type)
        => MemberMapCache.GetOrAdd(type, BuildMemberMap);

    private static IReadOnlyDictionary<string, MemberInfo> BuildMemberMap(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var map = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);

        // 属性优先（与 System.Text.Json 的成员解析顺序一致），字段用 TryAdd 补位
        foreach (var prop in type.GetProperties(flags))
        {
            if (prop.GetIndexParameters().Length > 0) continue;
            if (prop.GetMethod is not { IsPublic: true }) continue;
            if (Attribute.IsDefined(prop, typeof(JsonIgnoreAttribute))) continue;
            map[JsonNamingPolicy.CamelCase.ConvertName(prop.Name)] = prop;
        }

        foreach (var field in type.GetFields(flags))
        {
            if (Attribute.IsDefined(field, typeof(JsonIgnoreAttribute))) continue;
            map.TryAdd(JsonNamingPolicy.CamelCase.ConvertName(field.Name), field);
        }

        return map;
    }

    private static Type GetMemberType(MemberInfo member) => member switch
    {
        PropertyInfo p => p.PropertyType,
        FieldInfo f => f.FieldType,
        _ => typeof(object),
    };

    /// <summary>数组元素是否不允许为 null（string/object 允许）。</summary>
    private static bool IsNullElementInvalid(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsClass && type != typeof(string) && type != typeof(object);
    }

    /// <summary>不可空引用类型（显式 null 会引发运行期空引用）。可空注解（如 AgentSettings?）返回 false。</summary>
    private static bool IsNonNullableReference(Type type, MemberInfo? member)
    {
        if (!type.IsClass) return false;
        if (type == typeof(string) || type == typeof(object)) return false;

        if (member == null) return !IsNullableAnnotated(null);

        return NonNullableCache.GetOrAdd(member, m => !IsNullableAnnotated(m));
    }

    private static bool IsNullableAnnotated(MemberInfo? member)
    {
        if (member == null) return true;
        try
        {
            NullabilityInfo? info = member switch
            {
                PropertyInfo p => NullabilityContext.Create(p),
                FieldInfo f => NullabilityContext.Create(f),
                _ => null,
            };
            // 反射信息不完整时按"可空"处理，宁可少报也不要误报必填
            return info == null || info.ReadState == NullabilityState.Nullable;
        }
        catch
        {
            return true;
        }
    }

    // ─── 路径与相似度 ───

    private static string Child(string path, string name)
        => string.IsNullOrEmpty(path) ? name : path + "." + name;

    private static string Index(string path, int index)
        => string.IsNullOrEmpty(path) ? $"[{index}]" : $"{path}[{index}]";

    private static string? ReadString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    /// <summary>在候选名中找编辑距离最近的一个（≤2 才认为可能是改名）。</summary>
    private static string? Suggest(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var candidate in candidates)
        {
            if (candidate.Equals(name, StringComparison.OrdinalIgnoreCase))
                return candidate;

            var distance = Distance(name, candidate, bestDistance);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return bestDistance <= 2 ? best : null;
    }

    /// <summary>Levenshtein 距离（带提前截断，阈值外直接返回阈值+1）。</summary>
    private static int Distance(string a, string b, int cutoff)
    {
        if (Math.Abs(a.Length - b.Length) > cutoff) return cutoff + 1;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            var rowMin = current[0];
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                if (current[j] < rowMin) rowMin = current[j];
            }

            if (rowMin > cutoff) return cutoff + 1;

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
