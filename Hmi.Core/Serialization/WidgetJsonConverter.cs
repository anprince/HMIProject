using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>Widget 多态序列化/反序列化转换器</summary>
/// <remarks>
/// Widget 是抽象类，子类分布在 Hmi.Controls 中。
/// 该转换器通过 $type 类型鉴别字段，在序列化时写入具体类型名，
/// 在反序列化时根据 $type 字段查找具体类型并创建实例。
/// </remarks>
public class WidgetJsonConverter : JsonConverter<Widget>
{
    private const string TypeDiscriminator = "$type";

    /// <summary>已知 Widget 类型映射（鉴别名 → 具体 Type）</summary>
    public static readonly Dictionary<string, Type> KnownTypes = new(StringComparer.OrdinalIgnoreCase);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _skippedTypes =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 进入一次工程加载会话：清空上次会话累计的未知类型记录。
    /// 由 <c>ProjectService.LoadAsync</c> 在反序列化前调用，保证统计口径是「本次加载」。
    /// </summary>
    public static void BeginLoadSession() => _skippedTypes.Clear();

    /// <summary>
    /// 本次加载会话中因未知鉴别名被跳过的控件类型（鉴别名 → 出现次数）。
    /// 这些控件不会出现在内存工程里，再一保存就**永久丢失**——调用方（静态检查/UI）必须显式报告。
    /// </summary>
    public static IReadOnlyDictionary<string, int> SkippedWidgetTypes => _skippedTypes;

    /// <summary>
    /// 计算某个 Widget 子类在序列化时写入 <c>$type</c> 的默认鉴别名：类名去掉 "Widget" 后缀。
    /// 写入侧只认这个名字（历史工程即由此生成），因此注册时必须保证它可被解析，
    /// 否则会出现「保存成功但重新加载时控件丢失」的静默数据损失。
    /// </summary>
    public static string ComputeDiscriminator(Type widgetType)
    {
        var name = widgetType.Name;
        return name.EndsWith("Widget", StringComparison.Ordinal)
            ? name[..^"Widget".Length]
            : name;
    }

    /// <summary>注册 Widget 子类类型</summary>
    /// <param name="discriminator">类型鉴别名（如 "TextLabel"）</param>
    /// <param name="widgetType">具体 Widget 子类 Type</param>
    public static void Register(string discriminator, Type widgetType)
    {
        if (!typeof(Widget).IsAssignableFrom(widgetType))
            throw new ArgumentException($"Type {widgetType.Name} does not inherit from Widget", nameof(widgetType));
        KnownTypes[discriminator] = widgetType;
    }

    public override Widget? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected StartObject when deserializing Widget");

        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        if (!root.TryGetProperty(TypeDiscriminator, out var typeProp))
            throw new JsonException($"Missing '{TypeDiscriminator}' property in Widget JSON");

        var discriminator = typeProp.GetString()!;

        if (!KnownTypes.TryGetValue(discriminator, out var concreteType))
        {
            // 开发阶段容错：未知控件类型不中断整个项目加载，而是记录下来供静态检查/UI 显式报告
            //（本程序集零依赖不能用 NLog；_skippedTypes 由 ProjectCheck.Run 汇总成检查项）
            _skippedTypes.AddOrUpdate(discriminator, 1, (_, n) => n + 1);
            System.Diagnostics.Debug.WriteLine($"[WidgetJsonConverter] 跳过未知控件类型: '{discriminator}'");
            return null;
        }

        // 使用不带本转换器的选项进行反序列化，避免递归死循环
        var cleanOptions = CopyOptionsWithoutSelf(options);
        return (Widget?)JsonSerializer.Deserialize(root.GetRawText(), concreteType, cleanOptions);
    }

    public override void Write(Utf8JsonWriter writer, Widget value, JsonSerializerOptions options)
    {
        var concreteType = value.GetType();

        // 计算类型鉴别名：去掉 "Widget" 后缀（与 ComputeDiscriminator 保持一致）
        var discriminator = ComputeDiscriminator(concreteType);

        // 使用不带本转换器的选项进行序列化，避免递归死循环
        var cleanOptions = CopyOptionsWithoutSelf(options);
        var json = JsonSerializer.Serialize(value, concreteType, cleanOptions);
        using var tempDoc = JsonDocument.Parse(json);

        writer.WriteStartObject();

        // 先写入 $type 鉴别字段
        writer.WriteString(TypeDiscriminator, discriminator);

        // 然后写入 Widget 的所有属性
        foreach (var prop in tempDoc.RootElement.EnumerateObject())
        {
            prop.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    /// <summary>复制 JsonSerializerOptions 但移除本转换器，避免递归</summary>
    private static JsonSerializerOptions CopyOptionsWithoutSelf(JsonSerializerOptions options)
    {
        var copy = new JsonSerializerOptions(options);
        for (int i = copy.Converters.Count - 1; i >= 0; i--)
        {
            if (copy.Converters[i] is WidgetJsonConverter)
                copy.Converters.RemoveAt(i);
        }
        return copy;
    }
}
