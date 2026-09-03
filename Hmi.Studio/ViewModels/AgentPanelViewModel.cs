using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Agent.Models;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.ViewModels;

public partial class AgentPanelViewModel : ObservableObject
{
    private readonly StudioAgentService _agentService;
    private readonly MainWindowViewModel _mainVm;

    [ObservableProperty] private string _userInput = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "AI Agent 就绪";
    [ObservableProperty] private ObservableCollection<ChatMessage> _messages = new();
    [ObservableProperty] private string _selectedModel = "";
    [ObservableProperty] private ObservableCollection<string> _availableModels = new();

    public AgentPanelViewModel(StudioAgentService agentService,
        MainWindowViewModel mainVm)
    {
        _agentService = agentService;
        _mainVm = mainVm;
        RefreshModelList();
    }

    /// <summary>从工程配置刷新可用模型列表</summary>
    /// <remarks>
    /// 仅同步 AvailableModels，绝不强行覆盖 SelectedModel（避免工程里保存的
    /// 陈旧/无效模型 ID 覆盖用户在 UI 上的选择）。仅在 SelectedModel 为空或
    /// 不在新列表中时，才把它对齐到工程配置。
    /// </remarks>
    public void RefreshModelList()
    {
        var settings = _mainVm.Project?.Runtime?.AgentSettings;
        var models = settings?.GetAvailableModelList()
                     ?? new AgentSettings().GetAvailableModelList();
        var currentModel = settings?.Model ?? new AgentSettings().Model;

        // 合并：若工程里保存的 Model 不在 AvailableModels 中（典型场景：旧的
        // sensenova-6.8-flash-lite 已被 6.7 替代），仍把它加入列表保留可选项，
        // 但默认选中第一个可用模型。
        var modelList = models.ToList();
        if (!string.IsNullOrWhiteSpace(currentModel) && !modelList.Contains(currentModel))
            modelList.Insert(0, currentModel);

        AvailableModels = new ObservableCollection<string>(modelList);

        // 仅在 SelectedModel 空或不在新列表中时才调整，避免覆盖用户切换
        if (string.IsNullOrWhiteSpace(SelectedModel)
            || !AvailableModels.Contains(SelectedModel))
        {
            SelectedModel = AvailableModels.Count > 0 ? AvailableModels[0] : "";
        }
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (string.IsNullOrWhiteSpace(UserInput) || IsBusy) return;
        if (_mainVm.Project == null)
        {
            StatusText = "请先新建或打开工程";
            return;
        }
        if (_mainVm.CurrentScreen == null)
        {
            StatusText = "请先选择或创建画面";
            return;
        }

        var userMessage = UserInput.Trim();
        UserInput = "";
        Messages.Add(new ChatMessage { Role = "user", Content = userMessage });

        // 解析工程级 AI Agent 配置（用户在系统设置中配置）
        var agentSettings = _mainVm.Project?.Runtime?.AgentSettings;
        if (agentSettings == null || !agentSettings.Enabled
            || string.IsNullOrWhiteSpace(agentSettings.Endpoint)
            || string.IsNullOrWhiteSpace(agentSettings.ApiKey))
        {
            StatusText = "请先在系统设置中配置 AI Agent 端点与 API Key";
            Messages.Add(new ChatMessage
            {
                Role = "system",
                Content = "请先在系统设置（参数配置菜单）中配置 AI Agent 的端点、模型与 API Key。",
                IsError = true
            });
            return;
        }

        IsBusy = true;
        StatusText = "AI 思考中...";

        try
        {
            // 决定实际使用的模型：
            // 1. 优先用下拉框选中的（SelectedModel）
            // 2. 下拉框为空时用工程配置的 Model（agentSettings.Model）
            // 注意：AvailableModels 校验被刻意移除——某些情况下（如工程文件里
            // 保存了已下线的 6.8 ID）SelectedModel 与 AvailableModels 不同，
            // 仍然应当尊重用户当下拉框选择，而不是默默回退到错误的 agentSettings.Model。
            var modelToUse = !string.IsNullOrWhiteSpace(SelectedModel)
                ? SelectedModel
                : agentSettings.Model;

            // 诊断：让用户能直接看到「下拉框 / 工程配置 / 实际发送」三者是否一致
            System.Diagnostics.Debug.WriteLine(
                $"[Hmi.Agent] 模型决策: 下拉框='{SelectedModel}', 工程配置='{agentSettings.Model}', " +
                $"实际发送='{modelToUse}', 可用列表=[{string.Join(",", AvailableModels)}]");

            // 克隆配置，使用下拉框选中的模型（不修改工程原始配置）
            var effectiveSettings = new AgentSettings
            {
                Endpoint = agentSettings.Endpoint,
                ApiKey = agentSettings.ApiKey,
                Model = modelToUse,
                AvailableModels = agentSettings.AvailableModels,
                ApiPath = agentSettings.ApiPath,
                Enabled = agentSettings.Enabled
            };

            var request = new AgentRequest
            {
                UserMessage = userMessage,
                ScreenWidth = _mainVm.CurrentScreen.Width,
                ScreenHeight = _mainVm.CurrentScreen.Height,
                AvailableTags = _mainVm.Project?.AllTags.Select(t => t.Name).ToList() ?? new List<string>(),
                AvailableDevices = _mainVm.Project?.Devices.Select(d => d.Id).ToList() ?? new List<string>(),
                Settings = effectiveSettings
            };

            var (command, explanation) = await _agentService.GenerateAndBuildCommandAsync(
                _mainVm.CurrentScreen, request);

            // 执行生成（通过 UndoRedo 确保可撤销）
            _mainVm.UndoRedo.Execute(command);
            _mainVm.RefreshCanvas();
            _mainVm.ProjectTree?.SyncScreenWidgets(_mainVm.CurrentScreen);

            Messages.Add(new ChatMessage { Role = "assistant", Content = explanation });
            StatusText = $"AI 生成完成 ({command.Description})";
            _mainVm.Log($"AI Agent: {command.Description}");
        }
        catch (Exception ex)
        {
            Messages.Add(new ChatMessage
            {
                Role = "system",
                Content = $"错误: {ex.Message}",
                IsError = true
            });
            StatusText = $"错误: {ex.Message}";
            _mainVm.Log($"AI Agent 错误: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ClearChat()
    {
        Messages.Clear();
        StatusText = "AI Agent 就绪";
    }
}

/// <summary>聊天消息</summary>
public partial class ChatMessage : ObservableObject
{
    public string Role { get; set; } = "user"; // user / assistant / system
    public string Content { get; set; } = "";
    public bool IsError { get; set; }

    /// <summary>消息时间戳（发出内容或收到返回内容的时间），格式 HH:mm:ss</summary>
    public string Timestamp { get; set; } = DateTime.Now.ToString("HH:mm:ss");
}
