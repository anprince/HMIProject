namespace Hmi.Automation;

/// <summary>
/// 权限位的组合规则。放在内核（而不是设置对话框的 ViewModel）里，是为了让这条业务规则
/// 能被单元测试覆盖——设置页所在的 Hmi.Studio 是 WinExe，不进测试项目。
/// </summary>
public static class AutomationPermissionPolicy
{
    /// <summary>
    /// 把三个权限开关组合成权限位。**全不勾时至少保留只读**：
    /// 否则端点能连上但每个工具都报无权限，比直接不启用更让人困惑。
    /// </summary>
    public static AutomationPermissions Compose(bool read, bool writeProject, bool writeRuntime)
    {
        var permissions = AutomationPermissions.None;
        if (read) permissions |= AutomationPermissions.Read;
        if (writeProject) permissions |= AutomationPermissions.WriteProject;
        if (writeRuntime) permissions |= AutomationPermissions.WriteRuntime;

        return permissions == AutomationPermissions.None ? AutomationPermissions.Read : permissions;
    }
}
