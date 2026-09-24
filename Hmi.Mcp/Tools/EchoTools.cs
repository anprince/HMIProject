using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Hmi.Mcp.Tools;

/// <summary>探针工具：验证 MCP 通道连通与工具发现。</summary>
[McpServerToolType]
public static class EchoTools
{
    [McpServerTool, Description("探针工具：回显传入文本")]
    public static string echo([Description("要回显的文本")] string message) => $"echo: {message}";
}
