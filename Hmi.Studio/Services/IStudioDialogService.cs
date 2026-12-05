using System.Collections.Generic;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Storage;

namespace Hmi.Studio.Services;

/// <summary>画面管理对话框的结果：画面列表 + 起始画面。</summary>
/// <remarks>
/// 用记录而不是继续加长元组：画面列表（含每张画面自己的分层引用）是直接改 <see cref="Screen"/> 对象的，
/// 只有"起始画面"这个不属于任何单张画面的设置需要显式带回调用方。
/// </remarks>
public sealed record ScreensDialogResult(
    List<Screen> Screens,
    string? StartScreenId);

/// <summary>用户管理对话框的结果：用户列表 + 会话策略（闲置自动登出分钟数，0=禁用）。</summary>
public sealed record UserDialogResult(List<User> Users, int SessionTimeoutMinutes);

/// <summary>Studio 业务对话框服务抽象 —— 封装所有领域对话框的创建与调用，
/// 使 ViewModel 不再直接 new Views.Dialogs.xxx</summary>
public interface IStudioDialogService
{
    /// <summary>新建工程对话框</summary>
    /// <returns>success=false 表示用户取消；success=true 时返回工程名和分辨率</returns>
    (bool success, string projectName, int width, int height) ShowNewProjectDialog();

    /// <summary>变量表编辑对话框（分组容器式）</summary>
    /// <param name="currentGroups">当前变量分组列表（传入作为初始数据）</param>
    /// <param name="devices">当前设备列表</param>
    /// <returns>用户确认后返回的变量分组列表；null=取消</returns>
    List<TagGroup>? ShowVariablesDialog(List<TagGroup> currentGroups, List<DeviceConfig> devices, int addressMergeGap);

    /// <summary>设备配置对话框</summary>
    /// <returns>用户确认后返回的设备列表；null=取消</returns>
    List<DeviceConfig>? ShowDeviceDialog(List<DeviceConfig> currentDevices);

    /// <summary>画面管理对话框</summary>
    /// <param name="currentScreens">当前画面列表</param>
    /// <param name="startScreenId">当前起始画面 ID</param>
    /// <param name="defaultResolution">工程默认分辨率</param>
    /// <returns>用户确认后的画面列表与起始画面；null 表示取消</returns>
    ScreensDialogResult? ShowScreensDialog(
        List<Screen> currentScreens, string? startScreenId, SizeD defaultResolution);

    /// <summary>脚本编辑对话框</summary>
    /// <param name="currentScripts">当前脚本列表</param>
    /// <param name="tagNames">变量名称列表</param>
    /// <param name="selectedScriptId">初始选中的脚本 ID</param>
    /// <returns>用户确认后返回的脚本列表；null=取消</returns>
    List<ScriptDef>? ShowScriptDialog(List<ScriptDef> currentScripts,
        List<string> tagNames, string? selectedScriptId);

    /// <summary>配方管理对话框</summary>
    /// <param name="currentRecipes">当前配方列表</param>
    /// <param name="tagNames">变量名称列表</param>
    /// <returns>用户确认后返回的配方列表；null=取消</returns>
    List<RecipeGroup>? ShowRecipeDialog(List<RecipeGroup> currentRecipes,
        IEnumerable<string> tagNames);

    /// <summary>用户管理对话框（用户账号 + 会话策略一并编辑）</summary>
    /// <param name="currentUsers">当前用户列表（传入作为初始数据）</param>
    /// <param name="sessionTimeoutMinutes">当前闲置自动登出分钟数（0=禁用）</param>
    /// <returns>用户确认后的用户列表与会话超时；null=取消</returns>
    UserDialogResult? ShowUserDialog(List<User> currentUsers, int sessionTimeoutMinutes);

    /// <summary>系统设置对话框</summary>
    /// <param name="currentRuntime">当前运行时设置</param>
    /// <param name="projectName">当前工程名称</param>
    /// <param name="agentSettings">AI Agent 设置</param>
    /// <param name="screens">可选画面列表（默认数字键盘下拉）</param>
    /// <returns>(runtime, projectName)；runtime=null 表示取消</returns>
    (RuntimeSettings? runtime, string? projectName) ShowSystemSettingsDialog(
        RuntimeSettings? currentRuntime, string? projectName, AgentSettings? agentSettings,
        IEnumerable<Screen>? screens = null);

    /// <summary>SHModbusPro 设置对话框</summary>
    /// <param name="current">当前 SHModbusPro 设置</param>
    /// <returns>用户确认后返回的设置；null=取消</returns>
    ModbusProSettings? ShowModbusProSettingsDialog(ModbusProSettings? current);

    /// <summary>方案列表窗口（最近工程选择）</summary>
    void ShowSolutionList(IRecentProjectRepository repo, ViewModels.MainWindowViewModel vm);

    /// <summary>关闭当前打开的方案列表窗口（若有）。新建工程后由 ViewModel 调用——MCP 路径不经过列表窗口自身的 RequestClose</summary>
    void CloseSolutionList();

    /// <summary>模拟场景编辑对话框</summary>
    /// <param name="tagNames">变量名称列表</param>
    /// <returns>用户确认后返回的场景数据；null=取消</returns>
    SimSceneData? ShowSimSceneDialog(IEnumerable<string> tagNames);

    /// <summary>翻译管理对话框</summary>
    /// <param name="currentLanguages">当前语言数据（语言代码 → JSON）</param>
    /// <param name="defaultLanguage">当前工程默认语言</param>
    /// <returns>用户确认后返回的语言表与默认语言；null=取消</returns>
    TranslationDialogResult? ShowTranslationDialog(Dictionary<string, string> currentLanguages, string? defaultLanguage);

    /// <summary>工程检查报告对话框</summary>
    void ShowCheckReportDialog(CheckReport report);

    /// <summary>帮助窗口</summary>
    void ShowHelpWindow();

    /// <summary>画面属性对话框（直接修改传入的 screen）</summary>
    /// <returns>true=用户确认，false=取消</returns>
    bool ShowScreenPropertyDialog(Screen screen, List<Screen> allScreens);

    /// <summary>报警定义编辑对话框（分组容器式）</summary>
    /// <param name="currentGroups">当前报警分组列表</param>
    /// <param name="devices">当前设备列表</param>
    /// <returns>用户确认后返回的报警分组列表；null=取消</returns>
    List<AlarmGroup>? ShowAlarmDialog(List<AlarmGroup> currentGroups, List<DeviceConfig> devices);

    /// <summary>自动化（MCP）服务设置对话框：开关 / 端口 / 权限分级 / 令牌。保存即写入本机设置（重启生效）。</summary>
    void ShowAutomationSettingsDialog();
}

/// <summary>翻译管理对话框的返回值：语言表 + 工程默认语言。</summary>
public sealed class TranslationDialogResult
{
    /// <summary>语言代码 → JSON（key → 译文）。</summary>
    public Dictionary<string, string> Languages { get; set; } = new();

    /// <summary>工程默认语言（运行端首次启动的语种）。</summary>
    public string DefaultLanguage { get; set; } = "zh";
}
