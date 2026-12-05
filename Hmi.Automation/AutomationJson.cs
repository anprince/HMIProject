using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Automation;

/// <summary>
/// 工具返回值的统一 JSON 约定：camelCase、缩进、**不转义中文**、忽略 null。
/// 离线（Hmi.Mcp）与联机（Studio/Runtime 内嵌宿主）两条通道共用，保证 agent 看到一致的形状。
/// </summary>
public static class AutomationJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 不转义中文：agent 读起来更省 token，也便于人直接看日志
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        // 控件模型用 double.NaN 表示"未设置"（如趋势的 YMin/YMax = 自动适应），
        // 默认设置下投影这类控件会直接抛 ArgumentException——
        // 实测：工程里加一个实时趋势控件后，get_screen 报 "An error occurred invoking 'get_screen'."
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        // 元组属性（NumStateLamp.Thresholds / StateImage.States 的 (a,b,c)）的字段是 public field，
        // 不开 IncludeFields 会被序列化成 {} —— agent 在 get_screen 里看到空对象会误判写入失败
        IncludeFields = true,
    };

    public static string Serialize(object value) => JsonSerializer.Serialize(value, Options);
}
