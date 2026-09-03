namespace Hmi.Core;

/// <summary>
/// AI Agent 聊天会话。
/// 每个会话包含一组有序的聊天消息记录，支持跨 UI 会话持久化。
/// </summary>
public sealed class ChatSession
{
    /// <summary>会话唯一标识</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>会话标题（可由用户编辑或由 AI 自动生成）</summary>
    public string Title { get; set; } = "";

    /// <summary>会话创建时间</summary>
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>会话最后活动时间</summary>
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    /// <summary>会话中的消息记录列表（按时间顺序）</summary>
    public List<ChatMessageRecord> Messages { get; set; } = new();

    /// <summary>添加一条消息并更新 UpdatedAt</summary>
    public void AddMessage(ChatMessageRecord message)
    {
        Messages.Add(message);
        UpdatedAt = message.Timestamp;
    }
}

/// <summary>聊天消息记录（持久化存储用）</summary>
public sealed class ChatMessageRecord
{
    /// <summary>消息角色：system / user / assistant</summary>
    public string Role { get; set; } = "user";

    /// <summary>消息文本内容</summary>
    public string Content { get; set; } = "";

    /// <summary>消息时间戳</summary>
    public DateTime Timestamp { get; set; } = DateTime.Now;
}
