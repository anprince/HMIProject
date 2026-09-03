namespace Hmi.Core;

/// <summary>AI Agent 配置（纯数据模型，下沉到 Core 以消除循环依赖）</summary>
public sealed class AgentSettings
{
    /// <summary>API 兼容服务端点（如 https://token.sensenova.cn/v1 或 http://localhost:11434）</summary>
    public string Endpoint { get; set; } = "https://token.sensenova.cn/v1";

    /// <summary>API Key（Ollama 本地可留空）</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>
    /// 默认模型名称。
    /// 下拉框从中选取，也可通过 AvailableModels 扩展可用列表。
    /// </summary>
    public string Model { get; set; } = "sensenova-6.7-flash-lite";

    /// <summary>
    /// 可用模型列表（逗号分隔，如 "sensenova-6.7-flash-lite,deepseek-v4-flash"）。
    /// 解析后供 UI 下拉框使用。注：sensenova-6.8-flash-lite 是 2026-08-11 上线的预览版，
    /// Token Plan 公测 API 暂未提供，使用会返回 NOT_FOUND。
    /// </summary>
    public string AvailableModels { get; set; } = "sensenova-6.7-flash-lite,deepseek-v4-flash";

    /// <summary>是否启用 AI Agent 功能</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Chat Completions 接口路径（相对于 Endpoint）。
    /// 默认 "/chat/completions"：配合 Endpoint "https://token.sensenova.cn/v1" 拼成
    /// "https://token.sensenova.cn/v1/chat/completions"，即商汤公测平台/DeepSeek 等
    /// OpenAI-compatible 服务的完整地址。
    /// 若 Endpoint 不含 "/v1"（如 "https://api.openai.com"），则应填 "/v1/chat/completions"。
    /// 留空或空串时回退到 OpenAI 默认路径 "/v1/chat/completions"。
    /// </summary>
    public string ApiPath { get; set; } = "/chat/completions";

    /// <summary>
    /// 模型温度参数（0.0~2.0），控制输出随机性。
    /// 值越高输出越随机，值越低输出越确定。
    /// </summary>
    public double Temperature { get; set; } = 0.7;

    /// <summary>单次请求最大 Token 数（0 表示使用模型默认值）</summary>
    public int MaxTokens { get; set; } = 4096;

    /// <summary>
    /// 聊天历史保留轮数（每轮 = 1 user + 1 assistant）。
    /// 发送给 LLM 时取最近 N 轮历史，0 表示不发送历史。
    /// </summary>
    public int MaxHistoryRounds { get; set; } = 10;

    /// <summary>
    /// 是否启用严格 JSON 模式（发送 response_format: { type: "json_object" }）。
    /// 这是 OpenAI 专有扩展，部分兼容 API（如 SenseNova 轻量模型）不支持此参数会导致 400 错误。
    /// 默认 false：依赖 Prompt 指令让 LLM 输出纯 JSON + 客户端 StripCodeFences 剥离代码块。
    /// 设为 true：仅用于原生 OpenAI / CodeBuddy2API 等完全兼容的端点。
    /// </summary>
    public bool UseStrictJsonMode { get; set; } = false;

    /// <summary>解析 AvailableModels 为列表（去空白 / 去空串）</summary>
    public List<string> GetAvailableModelList()
    {
        if (string.IsNullOrWhiteSpace(AvailableModels))
            return new List<string> { Model };
        return AvailableModels
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(m => m.Trim())
            .Where(m => m.Length > 0)
            .ToList();
    }
}
