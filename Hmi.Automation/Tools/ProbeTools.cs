using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Hmi.Automation.Tools;

/// <summary>联机探针工具（验证 HTTP 通道连通与工具发现）。</summary>
[McpServerToolType]
public static class ProbeTools
{
    [McpServerTool, Description("联机探针：回显文本并返回宿主进程信息")]
    public static string automation_probe([Description("要回显的文本")] string message)
        => $"echo: {message}; pid={Environment.ProcessId}; t={DateTime.Now:HH:mm:ss}";
}
