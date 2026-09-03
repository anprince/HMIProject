namespace Hmi.Core;

/// <summary>
/// 聊天历史条目（轻量 DTO，用于发送给 LLM API）。
/// 由 ChatMessageRecord 转换而来，不含时间戳等本地元数据。
/// </summary>
public sealed class ChatHistoryEntry
{
    /// <summary>消息角色：user / assistant / system</summary>
    public string Role { get; set; } = "user";

    /// <summary>消息文本内容</summary>
    public string Content { get; set; } = "";

    /// <summary>从 ChatMessageRecord 创建</summary>
    public static ChatHistoryEntry FromRecord(ChatMessageRecord record)
        => new() { Role = record.Role, Content = record.Content };
}
