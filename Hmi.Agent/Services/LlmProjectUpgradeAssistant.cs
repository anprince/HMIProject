using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hmi.Core;

namespace Hmi.Agent.Services;

/// <summary>
/// 通过 OpenAI 兼容接口做"片段补丁"式的工程升级。
/// <para>
/// 与控件生成共用同一套端点配置（<see cref="OpenAiEndpoint"/>），但响应契约不同：
/// 这里只收 <c>[{jsonPath, action, value, reason}]</c>。模型若返回整包工程 JSON，
/// 会被判为无效提案——整包重写既不可控，也会把图片 base64 改坏。
/// </para>
/// </summary>
public sealed class LlmProjectUpgradeAssistant : IProjectUpgradeAssistant
{
    /// <summary>格式升级需要"读完片段再改"，比生成几个控件更耗时，超时放宽到 3 分钟。</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(3);

    private const int DefaultMaxTokens = 8192;

    private static readonly JsonSerializerOptions ResponseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HttpClient _http = new();

    private string? _configCacheKey;

    public async Task<ProjectUpgradeProposal> ProposePatchesAsync(
        string prompt, AgentSettings settings, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentNullException.ThrowIfNull(settings);

        EnsureConfigured(settings);

        var payload = new
        {
            model = settings.Model,
            messages = new[]
            {
                new
                {
                    role = "system",
                    content = "你是 HMI 组态软件的工程文件升级器。只输出 JSON 补丁数组，不要解释、不要重写整份工程。",
                },
                new { role = "user", content = prompt },
            },
            // 升级是"照契约改"，不需要创造力
            temperature = 0.1,
            max_tokens = settings.MaxTokens > 0 ? Math.Max(settings.MaxTokens, DefaultMaxTokens) : DefaultMaxTokens,
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);

        using var response = await _http.PostAsJsonAsync(
            OpenAiEndpoint.ResolveApiPath(settings), payload, timeout.Token);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            throw new HttpRequestException(
                $"AI 升级接口返回 {(int)response.StatusCode}（{response.ReasonPhrase}）。\n" +
                $"端点：{settings.Endpoint}\n模型：{settings.Model}\n" +
                $"响应：{(body.Length > 500 ? body[..500] + "…" : body)}");
        }

        var completion = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: timeout.Token);
        var content = completion?.Choices?.FirstOrDefault()?.Message?.Content
                      ?? throw new InvalidOperationException("AI 返回了空响应");

        return ParseProposal(OpenAiEndpoint.StripCodeFence(content), content);
    }

    /// <summary>
    /// 解析模型响应。容忍三种常见形态：纯数组、<c>{"patches":[...]}</c>、带 explanation 的对象。
    /// </summary>
    public static ProjectUpgradeProposal ParseProposal(string payload, string raw)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(payload);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"AI 返回的内容不是合法 JSON：{ex.Message}", ex);
        }

        JsonArray? array = node switch
        {
            JsonArray direct => direct,
            JsonObject obj when obj["patches"] is JsonArray patches => patches,
            _ => null,
        };

        if (array == null)
            throw new InvalidOperationException(
                "AI 未按约定返回补丁数组（[{jsonPath, action, value}]）。" +
                "若模型返回了整份工程 JSON，请改用 Hmi.ProjectDoctor 的 --fix 或人工改写。");

        var list = new List<ProjectUpgradePatch>();
        foreach (var item in array)
        {
            if (item is not JsonObject obj) continue;

            var patch = new ProjectUpgradePatch
            {
                JsonPath = obj["jsonPath"]?.GetValue<string>() ?? "",
                Action = obj["action"]?.GetValue<string>() ?? ProjectPatchAction.Replace,
                Reason = obj["reason"]?.GetValue<string>(),
                Value = obj["value"]?.DeepClone(),
            };

            if (patch.JsonPath.Length == 0) continue;
            list.Add(patch);
        }

        var explanation = node is JsonObject root ? root["explanation"]?.GetValue<string>() : null;

        return new ProjectUpgradeProposal
        {
            Patches = list,
            RawResponse = raw,
            Explanation = explanation,
        };
    }

    private void EnsureConfigured(AgentSettings settings)
    {
        var cacheKey = $"{settings.Endpoint}|{settings.ApiKey}|{settings.Model}";
        if (cacheKey == _configCacheKey) return;

        _http.BaseAddress = OpenAiEndpoint.ResolveBaseAddress(settings);
        OpenAiEndpoint.ApplyAuthorization(_http, settings);

        _configCacheKey = cacheKey;
    }
}
