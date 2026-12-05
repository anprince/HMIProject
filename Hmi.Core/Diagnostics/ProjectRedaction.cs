using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hmi.Core;

/// <summary>
/// 脱敏工具。诊断包、AI prompt、片段导出**三条路径都必须经过这里**：
/// <see cref="AgentSettings.ApiKey"/> 是 <see cref="Project.RuntimeSettings"/> 的一部分，
/// 会随 project.json 一起落盘；把方案发给 AI 而不脱敏，等于把密钥发给第三方。
/// </summary>
public static class ProjectRedaction
{
    /// <summary>需要脱敏的字段名（不含大小写与分隔符，比较时统一小写去下划线）。</summary>
    private static readonly string[] SensitiveNames =
    {
        "apikey", "password", "passwordhash", "pwd", "secret", "clientsecret",
        "token", "accesstoken", "refreshtoken", "credential", "credentials", "privatekey",
    };

    /// <summary>脱敏后的占位文本。</summary>
    public const string Mask = "***REDACTED***";

    /// <summary>判断字段名是否需要脱敏（忽略大小写、下划线、连字符）。</summary>
    public static bool IsSensitiveName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;

        var normalized = Normalize(name);
        foreach (var sensitive in SensitiveNames)
        {
            // 精确匹配，或带前缀/后缀的复合名（如 DbPassword / api_key_v2）
            if (normalized.Equals(sensitive, StringComparison.Ordinal)
                || normalized.EndsWith(sensitive, StringComparison.Ordinal)
                || normalized.StartsWith(sensitive, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>判断 JSON 路径的最后一段是否是敏感字段（如 <c>runtime.agentSettings.apiKey</c>）。</summary>
    public static bool IsSensitivePath(string? jsonPath)
    {
        if (string.IsNullOrEmpty(jsonPath)) return false;

        var last = jsonPath;
        var dot = last.LastIndexOf('.');
        if (dot >= 0) last = last[(dot + 1)..];
        // 去掉数组下标
        var bracket = last.IndexOf('[');
        if (bracket >= 0) last = last[..bracket];
        return IsSensitiveName(last);
    }

    /// <summary>
    /// 对 JSON 文本脱敏：把所有敏感字段的值替换为 <see cref="Mask"/>。
    /// 解析失败时退化为纯文本替换（仍然比不脱敏安全）。
    /// </summary>
    public static string RedactJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return json ?? "";

        try
        {
            var node = JsonNode.Parse(json);
            if (node == null) return RedactTextual(json);
            RedactNode(node);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return RedactTextual(json);
        }
    }

    private static void RedactNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (IsSensitiveName(key))
                    {
                        obj[key] = Mask;
                        continue;
                    }
                    if (obj[key] is { } child) RedactNode(child);
                }
                break;

            case JsonArray array:
                foreach (var item in array)
                {
                    if (item != null) RedactNode(item);
                }
                break;
        }
    }

    /// <summary>纯文本兜底脱敏：匹配 <c>"name": "value"</c> 形态。</summary>
    public static string RedactTextual(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var result = text;
        foreach (var name in SensitiveNames)
        {
            result = Regex.Replace(
                result,
                $"(\"{name}\"\\s*:\\s*)\"[^\"]*\"",
                m => m.Groups[1].Value + "\"" + Mask + "\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return result;
    }

    private static string Normalize(string name)
    {
        Span<char> buffer = name.Length <= 64 ? stackalloc char[name.Length] : new char[name.Length];
        var length = 0;
        foreach (var ch in name)
        {
            if (ch is '_' or '-' or ' ') continue;
            buffer[length++] = char.ToLowerInvariant(ch);
        }
        return new string(buffer[..length]);
    }
}
