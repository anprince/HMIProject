using CommunityToolkit.Mvvm.ComponentModel;
using Hmi.Automation;

namespace Hmi.Studio.ViewModels;

/// <summary>自动化（MCP）服务设置：总开关 / 端口 / 权限分级 / 令牌展示。</summary>
public partial class AutomationSettingsViewModel : ObservableObject
{
    [ObservableProperty] private bool _enable;
    [ObservableProperty] private int _port;
    [ObservableProperty] private bool _allowRead = true;
    [ObservableProperty] private bool _allowWriteProject;
    [ObservableProperty] private bool _allowWriteRuntime;
    [ObservableProperty] private string _token = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _tokenFilePath = "";
    [ObservableProperty] private string _runtimeSettingsPath = "";

    private string? _projectPath;

    public void LoadFrom(AutomationOptions options, string? runningUrl)
    {
        Enable = options.Enable;
        Port = options.Port;
        AllowRead = options.Permissions.HasFlag(AutomationPermissions.Read);
        AllowWriteProject = options.Permissions.HasFlag(AutomationPermissions.WriteProject);
        AllowWriteRuntime = options.Permissions.HasFlag(AutomationPermissions.WriteRuntime);
        Token = options.Token;              // 每次进程启动重新生成，这里显示的是「下次启动将使用」的令牌
        _projectPath = options.ProjectPath;

        StatusText = runningUrl != null
            ? $"当前运行中：{runningUrl}（令牌每次启动重新生成）"
            : "当前未运行。修改开关 / 端口 / 权限后需重启 Studio 生效。";

        // 本页只描述 Studio 自己的端点：连接信息与设置都按角色分文件，与运行端互不覆盖
        TokenFilePath = AutomationTokenFile.PathFor(AutomationRoles.Studio);
        RuntimeSettingsPath = AutomationSettingsStore.PathFor(AutomationRoles.Runtime);
    }

    public AutomationOptions BuildOptions()
    {
        return new AutomationOptions
        {
            Enable = Enable,
            Port = Port < 0 ? 0 : Port,
            // 组合规则（含「全不勾时至少保留只读」）在 Hmi.Automation 里，有单测覆盖
            Permissions = AutomationPermissionPolicy.Compose(AllowRead, AllowWriteProject, AllowWriteRuntime),
            Token = string.IsNullOrWhiteSpace(Token) ? AutomationSettingsStore.GenerateToken() : Token,
            Role = AutomationRoles.Studio,
            ProjectPath = _projectPath,
        };
    }
}
