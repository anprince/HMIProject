namespace Hmi.Core;

/// <summary>
/// LLM 流式响应的单个增量数据块。
/// 用于支持 UI 逐字显示 AI 回复（打字机效果）。
/// </summary>
public sealed class StreamChunk
{
    /// <summary>增量文本内容（可能为空，特别是最后一个只含 IsComplete 的块）</summary>
    public string Content { get; set; } = "";

    /// <summary>是否为流式响应的最后一个块</summary>
    public bool IsComplete { get; set; }

    /// <summary>出错时的错误信息（正常流无错误时为空）</summary>
    public string? Error { get; set; }
}
