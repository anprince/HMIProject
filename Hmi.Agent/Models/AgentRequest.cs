using Hmi.Core;

namespace Hmi.Agent.Models;

/// <summary>AI Agent 请求上下文</summary>
public sealed class AgentRequest
{
    /// <summary>用户自然语言描述</summary>
    public string UserMessage { get; set; } = "";

    /// <summary>当前画面宽度（像素）</summary>
    public double ScreenWidth { get; set; } = 1024;

    /// <summary>当前画面高度（像素）</summary>
    public double ScreenHeight { get; set; } = 768;

    /// <summary>工程中已定义的 Tag 名称列表</summary>
    public List<string> AvailableTags { get; set; } = new();

    /// <summary>工程中已定义的设备 ID 列表</summary>
    public List<string> AvailableDevices { get; set; } = new();

    /// <summary>AI Agent 连接配置（在调用时从工程解析，不依赖 DI 单例）</summary>
    public AgentSettings? Settings { get; set; }

    /// <summary>
    /// 多轮对话历史（按时间顺序，不含当前 UserMessage）。
    /// 发送给 LLM 时根据 MaxHistoryRounds 截取最近 N 轮。
    /// </summary>
    public List<ChatHistoryEntry>? History { get; set; }
}
