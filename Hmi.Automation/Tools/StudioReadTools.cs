// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using Hmi.Automation.Dto;
using Hmi.Core;

namespace Hmi.Automation.Tools;

/// <summary>
/// 工程只读工具（作用于内存中的 Project 快照）。
/// </summary>
/// <remarks>
/// <para>
/// **刻意不加 <c>[McpServerToolType]</c>**：这些方法的入参是 <see cref="Project"/>，而 MCP 客户端
/// 无法构造该类型，直接暴露会让 tools/list 出现无法调用的工具。真正暴露给客户端的是宿主侧的
/// 薄包装类（`Hmi.Studio/Services/StudioMcpTools.cs`、`Hmi.Runtime/Services/RuntimeMcpTools.cs`），
/// 它们负责在 UI 线程取好快照后再调用这里的纯函数。
/// </para>
/// <para>
/// 因为不依赖 UI 线程与网络，这些函数可以被 <c>Hmi.Tests</c> 直接覆盖。
/// </para>
/// </remarks>
public static class StudioReadTools
{
    public static string list_widget_types(string? type = null)
        => AutomationJson.Serialize(WidgetTypeCatalog.List(type));

    public static string get_project_info(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToSummary(project));

    public static string list_screens(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToScreenList(project));

    public static string get_screen(Project project, string screen)
        => AutomationJson.Serialize(ProjectProjection.ToScreenDetail(project, screen));

    public static string list_tags(Project project, string? group = null)
        => AutomationJson.Serialize(ProjectProjection.ToTagGroups(project, group));

    public static string list_devices(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToDevices(project));

    public static string list_alarms(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToAlarms(project));

    public static string check_project(Project project)
        => AutomationJson.Serialize(ProjectCheck.Run(project));

    public static string analyze_layout(Project project, string screen)
        => AutomationJson.Serialize(LayoutAnalyzer.Analyze(ProjectProjection.ResolveScreen(project, screen)));

    /// <summary>把画面渲染成 PNG（设计模式渲染，不含选中手柄）。</summary>
    public static string render_screen(Project project, string screen, string? outputPath = null, double scale = 1.0)
    {
        var target = ProjectProjection.ResolveScreen(project, screen);
        var outPath = string.IsNullOrWhiteSpace(outputPath)
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hmi-render",
                $"{Sanitize(target.Name)}_{DateTime.Now:yyyyMMdd_HHmmss}.png")
            : outputPath;

        // 传解析器：否则预览图上会把 @lang:key 原样画出来（见 BuildTextResolver 注释）
        // 传分层画面：与运行端/设计画布同口径（引用谁就垫谁），出图上能看到底部导航条
        return AutomationJson.Serialize(ScreenImageRenderer.RenderToPng(
            target, outPath, scale, ScreenImageRenderer.BuildTextResolver(project),
            ScreenLayerResolver.Resolve(project, target, ScreenLayerKind.Bottom, out _),
            ScreenLayerResolver.Resolve(project, target, ScreenLayerKind.Top, out _)));
    }

    /// <summary>把画面名清洗成安全文件名（画面名可能含 / : * 等非法字符）。</summary>
    internal static string Sanitize(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "screen" : cleaned;
    }
}
