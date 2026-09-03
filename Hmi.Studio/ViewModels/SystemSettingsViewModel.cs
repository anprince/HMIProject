using CommunityToolkit.Mvvm.ComponentModel;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>系统设置 ViewModel —— 将手动 TextBox/CheckBox 回读替换为 DataBinding</summary>
public partial class SystemSettingsViewModel : ObservableObject
{
    // ─── 工程信息 ───
    [ObservableProperty] private string _projectName = "";

    // ─── 运行时设置 ───
    [ObservableProperty] private string _sessionTimeoutMinutes = "30";
    [ObservableProperty] private string _screenSaverMinutes = "10";

    // ─── 日志设置 ───
    [ObservableProperty] private int _logLevelIndex; // 0=Trace...5=Fatal
    [ObservableProperty] private string _logRetentionDays = "30";

    // ─── Kiosk 部署 ───
    [ObservableProperty] private bool _kioskMode;
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private bool _passwordExit = true;

    // ─── 数据目录 ───
    [ObservableProperty] private string _dataDirectory = "";

    // ─── AI Agent 设置 ───
    [ObservableProperty] private string _agentEndpoint = "https://token.sensenova.cn/v1";
    [ObservableProperty] private string _agentModel = "sensenova-6.7-flash-lite";
    [ObservableProperty] private string _agentAvailableModels = "sensenova-6.7-flash-lite,deepseek-v4-flash";
    [ObservableProperty] private string _agentApiKey = "";
    [ObservableProperty] private string _agentApiPath = "/chat/completions";
    [ObservableProperty] private bool _agentEnabled = true;
    [ObservableProperty] private bool _agentUseStrictJsonMode;

    /// <summary>从 RuntimeSettings 加载值</summary>
    public void LoadFrom(RuntimeSettings? settings, string? projectName, AgentSettings? agentSettings)
    {
        ProjectName = projectName ?? "";

        if (settings != null)
        {
            SessionTimeoutMinutes = settings.SessionTimeoutMinutes.ToString();
            ScreenSaverMinutes = settings.ScreenSaverMinutes.ToString();
            KioskMode = settings.KioskMode;
            AutoStart = settings.AutoStart;
            PasswordExit = settings.PasswordExit;
            DataDirectory = settings.DataDirectory ?? "";
        }

        if (agentSettings != null)
        {
            AgentEndpoint = agentSettings.Endpoint;
            AgentModel = agentSettings.Model;
            AgentAvailableModels = string.IsNullOrWhiteSpace(agentSettings.AvailableModels)
                ? "sensenova-6.7-flash-lite,deepseek-v4-flash" : agentSettings.AvailableModels;
            AgentApiKey = agentSettings.ApiKey;
            AgentApiPath = string.IsNullOrWhiteSpace(agentSettings.ApiPath)
                ? "/chat/completions" : agentSettings.ApiPath;
            AgentEnabled = agentSettings.Enabled;
            AgentUseStrictJsonMode = agentSettings.UseStrictJsonMode;
        }
    }

    /// <summary>构建 RuntimeSettings</summary>
    public RuntimeSettings BuildRuntimeSettings()
    {
        return new RuntimeSettings
        {
            SessionTimeoutMinutes = int.TryParse(SessionTimeoutMinutes, out var s) ? s : 30,
            ScreenSaverMinutes = int.TryParse(ScreenSaverMinutes, out var ss) ? ss : 10,
            KioskMode = KioskMode,
            AutoStart = AutoStart,
            PasswordExit = PasswordExit,
            DataDirectory = DataDirectory
        };
    }

    /// <summary>将 Agent 设置写回给定对象</summary>
    public void ApplyTo(AgentSettings settings)
    {
        settings.Endpoint = AgentEndpoint.Trim();
        settings.Model = AgentModel.Trim();
        settings.AvailableModels = AgentAvailableModels.Trim();
        settings.ApiKey = AgentApiKey.Trim();
        settings.ApiPath = AgentApiPath.Trim();
        settings.Enabled = AgentEnabled;
        settings.UseStrictJsonMode = AgentUseStrictJsonMode;
    }

    /// <summary>构建 AgentSettings</summary>
    public AgentSettings BuildAgentSettings()
    {
        return new AgentSettings
        {
            Endpoint = AgentEndpoint.Trim(),
            Model = AgentModel.Trim(),
            AvailableModels = AgentAvailableModels.Trim(),
            ApiKey = AgentApiKey.Trim(),
            ApiPath = AgentApiPath.Trim(),
            Enabled = AgentEnabled,
            UseStrictJsonMode = AgentUseStrictJsonMode
        };
    }
}
