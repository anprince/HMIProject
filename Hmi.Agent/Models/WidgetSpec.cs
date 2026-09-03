using System.Text.Json.Serialization;

namespace Hmi.Agent.Models;

/// <summary>LLM 输出的单个控件描述</summary>
public sealed class WidgetSpec
{
    /// <summary>控件类型，如 "Button", "Lamp", "Numeric"</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    /// <summary>控件名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>X 坐标（像素）</summary>
    [JsonPropertyName("x")]
    public double X { get; set; }

    /// <summary>Y 坐标（像素）</summary>
    [JsonPropertyName("y")]
    public double Y { get; set; }

    /// <summary>宽度（像素），默认 100</summary>
    [JsonPropertyName("width")]
    public double Width { get; set; } = 100;

    /// <summary>高度（像素），默认 40</summary>
    [JsonPropertyName("height")]
    public double Height { get; set; } = 40;

    /// <summary>子类特有属性（key=属性名, value=属性值）</summary>
    [JsonPropertyName("properties")]
    public Dictionary<string, object?> Properties { get; set; } = new();
}
