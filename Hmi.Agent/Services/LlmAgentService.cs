using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hmi.Agent.Models;
using Hmi.Core;

namespace Hmi.Agent.Services;

public sealed partial class LlmAgentService : IAgentService
{
    private readonly WidgetSchemaExporter _schemaExporter;
    private readonly PromptBuilder _promptBuilder;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    // 匹配 ```json ... ``` 或 ``` ... ``` 代码块
    [GeneratedRegex(@"```(?:json)?\s*\n?(.*?)\n?```", RegexOptions.Singleline)]
    private static partial Regex CodeFenceRegex();


    // 缓存 HttpClient 配置，避免每次请求都重建；key = endpoint|apiKey|model
    private string? _configCacheKey;
    private string _currentModel = "";

    public LlmAgentService(WidgetSchemaExporter schemaExporter)
    {
        _schemaExporter = schemaExporter;
        _promptBuilder = new PromptBuilder(schemaExporter);
    }

    /// <summary>按调用时传入的配置刷新 HttpClient（幂等，仅在配置变化时重建）</summary>
    private void EnsureConfigured(AgentSettings settings)
    {
        var cacheKey = $"{settings.Endpoint}|{settings.ApiKey}|{settings.Model}";
        if (cacheKey == _configCacheKey) return;

        // ⚠️ 关键修复：BaseAddress 必须以 "/" 结尾，否则 .NET 的 Uri 解析会
        // 按 RFC 3986 把 ApiPath（绝对路径）当作 BaseAddress 最后一段的替换，
        // 导致 "https://token.sensenova.cn/v1" + "/chat/completions" 被错误解析为
        // "https://token.sensenova.cn/chat/completions"（v1 被吞掉），从而 404。
        // 解决方案：保证 BaseAddress 末尾为 "/"；ApiPath 在调用前同样 TrimEnd('/')
        // 避免双斜杠，然后去掉前导 "/" 让其成为相对路径（与 BaseAddress 末 / 配合）。
        var endpoint = settings.Endpoint.TrimEnd('/') + "/";
        _http.BaseAddress = new Uri(endpoint);

        _http.DefaultRequestHeaders.Remove("Authorization");
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            _http.DefaultRequestHeaders.Add("Authorization", $"Bearer {settings.ApiKey}");

        _configCacheKey = cacheKey;
        _currentModel = settings.Model;
    }

    public async Task<AgentResponse> GenerateWidgetsAsync(
        AgentRequest request, CancellationToken ct = default)
    {
        var settings = request.Settings
            ?? throw new InvalidOperationException("未配置 AI Agent 连接信息，请在系统设置中配置端点与 API Key");
        EnsureConfigured(settings);

        // 1. 构造 System + User Prompt
        var systemPrompt = _promptBuilder.BuildSystemPrompt(request);
        var userPrompt = _promptBuilder.BuildUserPrompt(request);

        // 2. 调用 OpenAI 兼容 API (Chat Completions)
        // response_format 仅在使用 StrictJsonMode 时发送（SenseNova 轻量模型等不支持此参数）
        object payload;
        if (settings.UseStrictJsonMode)
        {
            payload = new
            {
                model = settings.Model,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                temperature = settings.Temperature,
                max_tokens = settings.MaxTokens > 0 ? settings.MaxTokens : 4096,
                response_format = new { type = "json_object" }
            };
        }
        else
        {
            payload = new
            {
                model = settings.Model,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                temperature = settings.Temperature,
                max_tokens = settings.MaxTokens > 0 ? settings.MaxTokens : 4096
            };
        }

        var apiPath = string.IsNullOrWhiteSpace(settings.ApiPath) ? "/v1/chat/completions" : settings.ApiPath.Trim();
        // ⚠️ 与 EnsureConfigured 配合：去掉前导 "/" 让 ApiPath 成为相对路径，
        // 配合 BaseAddress 末尾的 "/" 正确拼接。否则 .NET 会按绝对路径解析吞掉 /v1。
        if (apiPath.StartsWith("/")) apiPath = apiPath.Substring(1);
        var response = await _http.PostAsJsonAsync(apiPath, payload, ct);

        // 非成功状态码时，读取响应体附加到异常信息中以便诊断
        if (!response.IsSuccessStatusCode)
        {
            var errBody = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(
                $"AI API 返回 {(int)response.StatusCode} ({response.ReasonPhrase})。\n" +
                $"端点: {settings.Endpoint}\n模型: {settings.Model}\n" +
                $"响应内容: {(errBody.Length > 500 ? errBody[..500] + "..." : errBody)}\n\n" +
                $"提示: 如使用 SenseNova 等非 OpenAI 原生 API，请关闭「严格 JSON 模式」（系统设置 → AI Agent 设置）。");
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: ct);
        var content = result?.Choices?.FirstOrDefault()?.Message?.Content
                      ?? throw new InvalidOperationException("LLM 返回了空响应");

        // 诊断日志：输出 LLM 原始响应到 Visual Studio 输出窗口
        System.Diagnostics.Debug.WriteLine($"[Hmi.Agent] LLM raw response ({content.Length} chars):\n{content}");

        // 剥离可能的 ```json ... ``` 代码块包裹（DeepSeek / 代理常见行为）
        content = StripCodeFences(content);

        // 3. 反序列化 JSON → AgentResponse（PropertyNameCaseInsensitive：兼容 LLM 的小写字段名）
        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var agentResponse = JsonSerializer.Deserialize<AgentResponse>(content, jsonOptions)
                            ?? throw new InvalidOperationException("LLM 返回的 JSON 格式无效");

        // 如果 Widgets 为空 + Explanation 也为空，附加原始内容用于诊断
        if (agentResponse.Widgets.Count == 0 && string.IsNullOrWhiteSpace(agentResponse.Explanation))
        {
            var preview = content.Length <= 300 ? content : content[..300] + "...";
            agentResponse.Explanation = $"[诊断] LLM 已返回但未包含有效控件。原始响应前 300 字符: {preview}";
        }

        return agentResponse;
    }

    /// <summary>剥离 Markdown 代码块（```json ... ``` 或 ``` ... ```）的包裹</summary>
    private static string StripCodeFences(string content)
    {
        var match = CodeFenceRegex().Match(content);
        return match.Success ? match.Groups[1].Value.Trim() : content;
    }

    public async Task<bool> TestConnectionAsync(AgentSettings settings, CancellationToken ct = default)
    {
        try
        {
            EnsureConfigured(settings);
            var payload = new
            {
                model = settings.Model,
                messages = new[] { new { role = "user", content = "ping" } },
                max_tokens = 5
            };
            var apiPath = string.IsNullOrWhiteSpace(settings.ApiPath) ? "/v1/chat/completions" : settings.ApiPath.Trim();
            // 同 GenerateWidgetsAsync：去掉前导 "/" 让其成为相对路径，配合 BaseAddress 末 "/"
            if (apiPath.StartsWith("/")) apiPath = apiPath.Substring(1);
            var response = await _http.PostAsJsonAsync(apiPath, payload, ct);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public string CurrentModel => _currentModel;
}

/// <summary>OpenAI Chat Completions 响应 DTO（仅提取必要字段）</summary>
internal sealed class ChatCompletionResponse
{
    public List<Choice>? Choices { get; set; }

    internal sealed class Choice
    {
        public Message? Message { get; set; }
    }

    internal sealed class Message
    {
        public string? Content { get; set; }
    }
}
