using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>Widget 多态序列化/反序列化转换器</summary>
/// <remarks>
/// Widget 是抽象类，子类分布在 Hmi.Controls 中。
/// 该转换器通过 $type 类型鉴别字段，在序列化时写入具体类型名，
/// 在反序列化时根据 $type 字段查找具体类型并创建实例。
/// <para>
/// ⚠️ 严格语义：未知/缺失 <c>$type</c> 一律抛 <see cref="JsonException"/>，绝不静默跳过。
/// 静默跳过会让控件从工程里消失，再保存一次即永久丢失——这类"能打开但变少"的失败
/// 比打不开更糟。旧格式请走离线升级工具（Hmi.ProjectDoctor），运行时不保留兼容分支。
/// </para>
/// </remarks>
public class WidgetJsonConverter : JsonConverter<Widget>
{
    private const string TypeDiscriminator = "$type";

    /// <summary>已知 Widget 类型映射（鉴别名 → 具体 Type）</summary>
    public static readonly Dictionary<string, Type> KnownTypes = new(StringComparer.OrdinalIgnoreCase);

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
            throw new JsonException($"控件 JSON 应为对象，实际为 {reader.TokenType}");

        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        if (!root.TryGetProperty(TypeDiscriminator, out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            throw new JsonException("控件缺少 '$type' 类型鉴别字段，无法确定控件类型");

        var discriminator = typeProp.GetString() ?? "";
        if (!KnownTypes.TryGetValue(discriminator, out var concreteType))
            throw new JsonException(
                $"未知控件类型 '$type' = \"{discriminator}\"（当前程序注册了 {KnownTypes.Count} 个鉴别名）。" +
                "该工程可能是旧版本，请先用 Hmi.ProjectDoctor 升级。");

        // 用不带本转换器的选项进行反序列化，避免递归死循环。
        // $type 必须先从负载里剥离：严格模式下（UnmappedMemberHandling.Disallow）
        // 它会被当作未知成员而使每个控件都报错。
        var payload = StripTypeDiscriminator(root);
        var cleanOptions = CopyOptionsWithoutSelf(options);

        try
        {
            return (Widget?)JsonSerializer.Deserialize(payload, concreteType, cleanOptions);
        }
        catch (JsonException ex)
        {
            throw new JsonException($"控件 \"{discriminator}\" 结构不合法：{ex.Message}", ex);
        }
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

    /// <summary>去掉 <c>$type</c> 后的控件 JSON 文本</summary>
    private static string StripTypeDiscriminator(JsonElement root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (!prop.NameEquals(TypeDiscriminator))
                    prop.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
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
