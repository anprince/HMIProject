using Hmi.Agent.Models;
using Hmi.Core;

namespace Hmi.Agent.Services;

/// <summary>AI Agent 服务接口</summary>
public interface IAgentService
{
    /// <summary>发送请求并获取控件生成结果</summary>
    Task<AgentResponse> GenerateWidgetsAsync(AgentRequest request, CancellationToken ct = default);

    /// <summary>测试连接是否可用</summary>
    Task<bool> TestConnectionAsync(AgentSettings settings, CancellationToken ct = default);

    /// <summary>当前配置的模型名称</summary>
    string CurrentModel { get; }
}
