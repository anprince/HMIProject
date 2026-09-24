using System.ComponentModel;
using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Core;
using ModelContextProtocol.Server;

namespace Hmi.Studio.Services;

/// <summary>
/// 面向 MCP 的 Studio 只读工具：负责「在 UI 线程取工程快照 + 审计」，业务逻辑复用
/// <see cref="StudioReadTools"/> 的纯函数（那部分已被单元测试覆盖）。
/// </summary>
[McpServerToolType]
public sealed class StudioMcpTools
{
    private readonly StudioAutomationHost _host;

    public StudioMcpTools(StudioAutomationHost host) => _host = host;

    [McpServerTool, Description("Studio 状态：当前工程路径与名称、当前画面、选中控件、脏状态、撤销/重做栈深度、已授予权限")]
    public string studio_status() => Guard("studio_status", () => AutomationJson.Serialize(_host.OnUi(() => new
    {
        pid = Environment.ProcessId,
        role = AutomationRoles.Studio,
        projectPath = _host.ViewModel.CurrentProjectPath,
        projectName = _host.ViewModel.Project?.Name,
        currentScreenId = _host.ViewModel.CurrentScreen?.Id,
        currentScreenName = _host.ViewModel.CurrentScreen?.Name,
        selectedWidgetIds = _host.ViewModel.SelectedWidgets.Select(w => w.Id).ToList(),
        isDirty = _host.ViewModel.IsDirty,
        undoCount = _host.ViewModel.UndoRedo.UndoCount,
        redoCount = _host.ViewModel.UndoRedo.RedoCount,
        permissions = AutomationContext.Options.Permissions.ToString(),
    })));

    [McpServerTool, Description("列出可用控件类型及其可写属性（add_widget / update_widget 之前必须先查，拿到准确类型名与属性名）")]
    public string list_widget_types(
        [Description("可选：只看某个控件类型（如 TextLabel）")] string? type = null)
        => Guard("list_widget_types", () => StudioReadTools.list_widget_types(type));

    [McpServerTool, Description("读取当前打开工程的概览")]
    public string get_project_info() => Guard("get_project_info", () =>
        StudioReadTools.get_project_info(RequireProject()));

    [McpServerTool, Description("列出当前工程的全部画面")]
    public string list_screens() => Guard("list_screens", () =>
        StudioReadTools.list_screens(RequireProject()));

    [McpServerTool, Description("按画面 Id/名称/编号获取画面详情（含全部控件与属性）")]
    public string get_screen([Description("画面 Id / 名称 / 编号")] string screen)
        => Guard("get_screen", () => StudioReadTools.get_screen(RequireProject(), screen));

    [McpServerTool, Description("列出变量表（可选按分组过滤）")]
    public string list_tags([Description("可选：分组名")] string? group = null)
        => Guard("list_tags", () => StudioReadTools.list_tags(RequireProject(), group));

    [McpServerTool, Description("列出设备（Options 只给键名，不含密钥值）")]
    public string list_devices() => Guard("list_devices", () =>
        StudioReadTools.list_devices(RequireProject()));

    [McpServerTool, Description("列出全部报警定义")]
    public string list_alarms() => Guard("list_alarms", () =>
        StudioReadTools.list_alarms(RequireProject()));

    [McpServerTool, Description("工程静态检查（变量引用/启动画面/跳转目标/资源/越界）")]
    public string check_project() => Guard("check_project", () =>
        StudioReadTools.check_project(RequireProject()));

    [McpServerTool, Description("画面布局分析（越界/零尺寸/负坐标/同层重叠）")]
    public string analyze_layout([Description("画面 Id / 名称 / 编号")] string screen)
        => Guard("analyze_layout", () => StudioReadTools.analyze_layout(RequireProject(), screen));

    [McpServerTool, Description("把画面渲染成 PNG（设计模式，不含选中手柄），返回落盘路径与像素尺寸")]
    public string render_screen(
        [Description("画面 Id / 名称 / 编号")] string screen,
        [Description("可选：输出 PNG 路径，缺省写入临时目录")] string? outputPath = null,
        [Description("可选：缩放倍数，默认 1.0")] double scale = 1.0)
        => Guard("render_screen", () =>
            StudioReadTools.render_screen(RequireProject(), screen, outputPath, scale));

    private Project RequireProject() => _host.OnUi(() =>
        _host.CurrentProject ?? throw new InvalidOperationException("Studio 当前没有打开工程"));

    private string Guard(string tool, Func<string> body)
    {
        AutomationContext.Ensure(AutomationPermissions.Read);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = body();
            AutomationAudit.Record(tool, "(studio-read)", true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, "(studio-read)", false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }
}
