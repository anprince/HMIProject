using System.Text.Json.Serialization;

namespace Hmi.Agent.Models;

/// <summary>LLM 完整响应</summary>
public sealed class AgentResponse
{
    /// <summary>生成的控件列表</summary>
    [JsonPropertyName("widgets")]
    public List<WidgetSpec> Widgets { get; set; } = new();

    /// <summary>AI 的文字说明（可选）</summary>
    [JsonPropertyName("explanation")]
    public string? Explanation { get; set; }

    /// <summary>建议新建的 Tag 列表（当用户提到未定义的 Tag 时）</summary>
    [JsonPropertyName("suggested_tags")]
    public List<TagSuggestion>? SuggestedTags { get; set; }
}

/// <summary>AI 建议新建的变量</summary>
public sealed class TagSuggestion
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("data_type")]
    public string DataType { get; set; } = "Bool";

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}
