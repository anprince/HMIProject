using Hmi.Core;

namespace Hmi.Agent.Services;

/// <summary>
/// OpenAI 兼容端点的 HTTP 配置。抽出来是因为有两处调用方（控件生成、工程升级），
/// 而 BaseAddress/ApiPath 的拼接规则一旦写错就表现为"404 且没人知道为什么"。
/// </summary>
internal static class OpenAiEndpoint
{
    /// <summary>
    /// 端点基地址。**必须以 "/" 结尾**：否则 .NET 的 Uri 解析会按 RFC 3986 把相对路径
    /// 当作最后一段的替换，导致 "https://host/v1" + "/chat/completions" 被解析成
    /// "https://host/chat/completions"（v1 被吞掉）→ 404。
    /// </summary>
    public static Uri ResolveBaseAddress(AgentSettings settings)
        => new(settings.Endpoint.TrimEnd('/') + "/");

    /// <summary>
    /// 相对路径形式的 ApiPath：去掉前导 "/"，与末尾带 "/" 的 BaseAddress 配合正确拼接。
    /// 留空时回退到 OpenAI 默认的 <c>v1/chat/completions</c>。
    /// </summary>
    public static string ResolveApiPath(AgentSettings settings)
    {
        var apiPath = string.IsNullOrWhiteSpace(settings.ApiPath)
            ? "/v1/chat/completions"
            : settings.ApiPath.Trim();

        return apiPath.StartsWith("/") ? apiPath[1..] : apiPath;
    }

    /// <summary>写入 Authorization 头（本地 Ollama 等可无 Key）。</summary>
    public static void ApplyAuthorization(HttpClient http, AgentSettings settings)
    {
        http.DefaultRequestHeaders.Remove("Authorization");
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            http.DefaultRequestHeaders.Add("Authorization", $"Bearer {settings.ApiKey}");
    }

    private static readonly System.Text.RegularExpressions.Regex CodeFenceRegex = new(
        @"```(?:json)?\s*\n?(.*?)\n?```",
        System.Text.RegularExpressions.RegexOptions.Singleline
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 从模型响应里剥离 ```json ... ``` 代码块包裹（DeepSeek / 代理的常见行为）。
    /// </summary>
    public static string StripCodeFence(string content)
        => CodeFenceRegex.Match(content) is { Success: true } match
            ? match.Groups[1].Value.Trim()
            : content;
}
