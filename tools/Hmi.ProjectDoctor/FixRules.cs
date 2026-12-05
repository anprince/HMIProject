using System.Text.Json.Nodes;
using Hmi.Core;

namespace Hmi.ProjectDoctor;

/// <summary>
/// **兼容知识的唯一存放处**。运行时代码里不允许再出现"为了读旧格式"的分支；
/// 所有历史映射都写在这里，由 <c>--fix</c> 一次性把旧工程改成当前格式。
/// </summary>
/// <remarks>
/// 新增一条规则前先问：这是"旧格式 → 当前格式"的确定性映射吗？
/// <list type="bullet">
/// <item>是 → 加到这里，并在 README 的规则表里登记。</item>
/// <item>不是（语义变了、结构重构了）→ 不加规则，让它以 <c>NeedsAiRewrite</c> 报出来交给 AI。</item>
/// </list>
/// </remarks>
public static class FixRules
{
    /// <summary>控件 <c>$type</c> 改名表（旧鉴别名 → 当前鉴别名）。</summary>
    public static readonly IReadOnlyDictionary<string, string> WidgetTypeRenames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // ScrollTextWidget 已改名为 ScrollLabelWidget（旧工程里写的是 "ScrollText"）
            ["ScrollText"] = "ScrollLabel",
        };

    /// <summary>模型字段改名表（旧字段名 → 当前字段名）。</summary>
    public static readonly IReadOnlyDictionary<string, string> PropertyRenames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 目前没有。示例：["yMaxValue"] = "yMax"
        };

    /// <summary>已确认删除、可安全丢弃的字段名（迁移时直接删掉）。</summary>
    public static readonly IReadOnlySet<string> ObsoleteProperties =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // DeviceConfig.RetryCount 已删除，且从未被驱动读取
            "retryCount",
        };

    /// <summary>
    /// 不参与字段改名/删除的字典属性名——它们的键是**用户数据**（地址、变量名），
    /// 不能当模型字段处理，否则会把用户填的 "Series" 之类误删。
    /// </summary>
    private static readonly HashSet<string> DictionaryValuedProperties =
        new(StringComparer.OrdinalIgnoreCase) { "options", "languages" };

    /// <summary>
    /// 对工程 JSON 应用全部确定性修复。返回改动日志（供命令行与报告展示）。
    /// </summary>
    public static IReadOnlyList<string> Apply(JsonObject root)
    {
        var log = new List<string>();

        StampSchemaVersion(root, log);
        Walk(root, log);
        MigrateDeviceOptions(root, log);

        return log;
    }

    private static void StampSchemaVersion(JsonObject root, List<string> log)
    {
        var current = Project.CurrentFormatVersion;
        var existing = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (existing == current) return;

        root["schemaVersion"] = current;
        log.Add($"schemaVersion: {existing} → {current}");
    }

    /// <summary>递归处理 <c>$type</c> 改名与字段改名/删除。</summary>
    private static void Walk(JsonNode? node, List<string> log)
    {
        switch (node)
        {
            case JsonObject obj:
                RenameTypeDiscriminator(obj, log);

                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (DictionaryValuedProperties.Contains(key))
                        continue; // 字典：键是用户数据，不动

                    var value = obj[key];

                    if (PropertyRenames.TryGetValue(key, out var newName) && !obj.ContainsKey(newName))
                    {
                        obj.Remove(key);
                        obj[newName] = value;
                        log.Add($"字段改名: {key} → {newName}");
                        Walk(value, log);
                        continue;
                    }

                    if (ObsoleteProperties.Contains(key))
                    {
                        obj.Remove(key);
                        log.Add($"删除已废弃字段: {key}");
                        continue;
                    }

                    Walk(value, log);
                }
                break;

            case JsonArray array:
                foreach (var item in array) Walk(item, log);
                break;
        }
    }

    private static void RenameTypeDiscriminator(JsonObject obj, List<string> log)
    {
        if (obj["$type"] is not JsonValue value) return;
        if (!value.TryGetValue<string>(out var discriminator) || discriminator == null) return;
        if (!WidgetTypeRenames.TryGetValue(discriminator, out var renamed)) return;

        obj["$type"] = renamed;
        log.Add($"控件类型改名: \"{discriminator}\" → \"{renamed}\"");
    }

    /// <summary>
    /// 把汇川设备写在 <c>options</c> 里的旧协议/系列键迁到强类型字段，并清掉旧键。
    /// 这是唯一一处"非控件"的旧格式知识。
    /// </summary>
    private static void MigrateDeviceOptions(JsonObject root, List<string> log)
    {
        if (root["devices"] is not JsonArray devices) return;

        foreach (var node in devices)
        {
            if (node is not JsonObject device) continue;
            if (device["options"] is not JsonObject options) continue;

            var deviceId = device["id"]?.GetValue<string>() ?? "(未命名设备)";
            var isInovance = device["plcType"] is JsonValue plcValue
                             && plcValue.TryGetValue<int>(out var plcType)
                             && plcType == (int)PlcType.Inovance;

            var legacyProtocol = TakeOption(options, "Protocol", log, deviceId);
            var legacySeries = TakeOption(options, "Series", log, deviceId);

            if (!isInovance) continue;

            if (legacyProtocol != null)
            {
                if (Enum.TryParse<InovanceProtocol>(legacyProtocol, ignoreCase: true, out var protocol)
                    && Enum.IsDefined(protocol))
                {
                    device["inovanceProtocol"] = (int)protocol;
                    log.Add($"设备 {deviceId}: options.Protocol=\"{legacyProtocol}\" → inovanceProtocol={protocol}");
                }
                else
                {
                    log.Add($"[跳过] 设备 {deviceId}: 无法识别的旧协议 \"{legacyProtocol}\"");
                }
            }

            if (legacySeries != null)
            {
                device["inovanceSeries"] = legacySeries;
                log.Add($"设备 {deviceId}: options.Series=\"{legacySeries}\" → inovanceSeries=\"{legacySeries}\"");
            }

            // 旧工程只有 Series=Easy 而没有协议字段时，等价于 Easy 原生协议
            if (device["inovanceProtocol"] == null
                && string.Equals(legacySeries, "Easy", StringComparison.OrdinalIgnoreCase))
            {
                device["inovanceProtocol"] = (int)InovanceProtocol.InovanceEasyNet;
                log.Add($"设备 {deviceId}: 由 Series=Easy 推断 inovanceProtocol=InovanceEasyNet");
            }
        }
    }

    /// <summary>取出并删除 options 里的某个键（键名大小写不敏感），返回值或 null。</summary>
    private static string? TakeOption(JsonObject options, string key, List<string> log, string deviceId)
    {
        var actualKey = options.Select(p => p.Key)
            .FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (actualKey == null) return null;

        var value = options[actualKey] is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text)
            ? text
            : null;

        options.Remove(actualKey);
        log.Add($"设备 {deviceId}: 移除旧字段 options.{actualKey}");
        return value;
    }
}
