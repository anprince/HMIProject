using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>系统设置 ViewModel —— 将手动 TextBox/CheckBox 回读替换为 DataBinding</summary>
public partial class SystemSettingsViewModel : ObservableObject
{
    private RuntimeSettings? _source; // 会话超时已迁到「用户管理」对话框编辑；构建时原值透传

    // ─── 工程信息 ───
    [ObservableProperty] private string _projectName = "";

    // ─── 运行时设置 ───
    [ObservableProperty] private string _screenSaverMinutes = "10";
    [ObservableProperty] private string _defaultKeypadScreenId = "";

    /// <summary>默认键盘画面下拉项：第一项为空 Id（系统小键盘），其余为工程画面。</summary>
    public ObservableCollection<ScreenDisplayItem> Screens { get; } = new();

    // ─── 日志设置 ───
    [ObservableProperty] private int _logLevelIndex; // 0=Trace...5=Fatal
    [ObservableProperty] private string _logRetentionDays = "30";

    // ─── Kiosk 部署 ───
    [ObservableProperty] private bool _kioskMode;
    [ObservableProperty] private bool _showTitleBar = true;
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
    public void LoadFrom(RuntimeSettings? settings, string? projectName, AgentSettings? agentSettings,
        IEnumerable<Screen>? screens = null)
    {
        _source = settings;
        ProjectName = projectName ?? "";

        Screens.Clear();
        Screens.Add(new ScreenDisplayItem("", "系统小键盘"));
        if (screens != null)
        {
            foreach (var screen in screens.OrderBy(s => s.ScreenNumber))
                Screens.Add(new ScreenDisplayItem(screen.Id, $"{screen.ScreenNumber}. {screen.Name}"));
        }

        if (settings != null)
        {
            ScreenSaverMinutes = settings.ScreenSaverMinutes.ToString();
            KioskMode = settings.KioskMode;
            ShowTitleBar = settings.ShowTitleBar;
            AutoStart = settings.AutoStart;
            PasswordExit = settings.PasswordExit;
            DataDirectory = settings.DataDirectory ?? "";
            DefaultKeypadScreenId = settings.DefaultKeypadScreenId ?? "";
        }
        else
        {
            DefaultKeypadScreenId = "";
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
        // 以原设置为底整份复制：本对话框只编辑其中少数几项，未编辑的字段
        // （ModbusPro / AddressMergeGap / SampleRetentionDays / LastLanguage 等）不能丢。
        var source = _source ?? new RuntimeSettings();

        return new RuntimeSettings
        {
            DefaultScreenId = source.DefaultScreenId,
            DefaultKeypadScreenId = DefaultKeypadScreenId?.Trim() ?? "",
            LastLanguage = source.LastLanguage,
            ScreenSaverMinutes = int.TryParse(ScreenSaverMinutes, out var ss) ? ss : source.ScreenSaverMinutes,
            KioskMode = KioskMode,
            ShowTitleBar = ShowTitleBar,
            AutoStart = AutoStart,
            PasswordExit = PasswordExit,
            HideCursor = source.HideCursor,
            SessionTimeoutMinutes = source.SessionTimeoutMinutes,
            LogLevel = source.LogLevel,
            DataDirectory = DataDirectory,
            LogDirectory = source.LogDirectory,
            AddressMergeGap = source.AddressMergeGap,
            WriteSuppressWindowMs = source.WriteSuppressWindowMs,
            SampleRetentionDays = source.SampleRetentionDays,
            AgentSettings = source.AgentSettings,
            ModbusPro = source.ModbusPro,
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
