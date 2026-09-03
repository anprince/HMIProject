using Hmi.Agent;
using Hmi.Agent.Models;
using Hmi.Agent.Services;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.ViewModels.Commands;

namespace Hmi.Studio.Services;

/// <summary>Studio 层桥接：将 AgentResponse 转换为可撤销的 UI 操作</summary>
public sealed class StudioAgentService
{
    private readonly IAgentService _agentService;
    private readonly CommandGenerator _commandGenerator;

    public StudioAgentService(IAgentService agentService)
    {
        _agentService = agentService;
        // 控件具体类型定义在 Hmi.Controls（WPF 层），由 Studio 注入，保持 Hmi.Agent 零 WPF 依赖
        var widgetTypes = typeof(WidgetRegistry).Assembly.GetTypes();
        _commandGenerator = new CommandGenerator(widgetTypes);
    }

    /// <summary>执行 AI 生成并返回 GroupUndoCommand</summary>
    public async Task<(GroupUndoCommand Command, string Explanation)> GenerateAndBuildCommandAsync(
        Screen screen, AgentRequest request, CancellationToken ct = default)
    {
        var response = await _agentService.GenerateWidgetsAsync(request, ct);
        var (widgets, errors) = _commandGenerator.GenerateWidgets(response);

        var commands = widgets.Select(w => new AddWidgetCommand(screen, w)).ToArray();
        var desc = $"AI 生成 {commands.Length} 个控件";
        if (errors.Any())
            desc += $"（{errors.Count} 个失败）";

        var explanation = response.Explanation;
        if (commands.Length == 0)
        {
            // 明确提示失败而非回退到误导性"已生成控件"
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(explanation))
                parts.Add(explanation);
            parts.Add("未生成任何控件，请检查 Visual Studio 输出窗口中的 LLM 原始响应");
            explanation = string.Join("\n", parts);
        }
        else if (string.IsNullOrWhiteSpace(explanation))
        {
            explanation = "已生成控件";
        }

        return (new GroupUndoCommand(desc, commands), explanation);
    }

    /// <summary>测试 API 连接</summary>
    public Task<bool> TestConnectionAsync(AgentSettings settings, CancellationToken ct = default)
        => _agentService.TestConnectionAsync(settings, ct);

    /// <summary>当前模型名称</summary>
    public string CurrentModel => _agentService.CurrentModel;
}
