// UseWPF 项目的隐式 using 不含 System.IO
using System.IO;
using Hmi.Automation.Dto;
using Hmi.Core;
using Hmi.Scripting;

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
    {
        var all = WidgetTypeCatalog.List(type);

        // 类型名拼错时返回空表会让 agent 无从纠正：带出可用类型名清单（与画面键错误同一约定）
        if (!string.IsNullOrWhiteSpace(type) && all.Count == 0)
            return AutomationJson.Serialize(new
            {
                ok = false,
                error = $"未知控件类型: {type}（可用：{string.Join(", ", WidgetTypeCatalog.List().Select(t => t.Type))}）",
            });

        return AutomationJson.Serialize(all);
    }

    public static string get_project_info(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToSummary(project));

    public static string list_screens(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToScreenList(project));

    public static string get_screen(Project project, string screen)
    {
        // 画面键写错是最常见的输入错误：包成 { ok:false, error } 让 agent 能看到可用画面清单，
        // 而不是 MCP 宿主替换掉的通用异常文案（与写工具同一条约定）
        if (!ProjectProjection.TryResolveScreen(project, screen, out var target, out var error))
            return ScreenKeyError(error!);
        return AutomationJson.Serialize(ProjectProjection.ToScreenDetail(project, screen));
    }

    public static string list_tags(Project project, string? group = null)
        => AutomationJson.Serialize(ProjectProjection.ToTagGroups(project, group));

    public static string list_devices(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToDevices(project));

    public static string list_alarms(Project project)
        => AutomationJson.Serialize(ProjectProjection.ToAlarms(project));

    public static string check_project(Project project)
        => AutomationJson.Serialize(ProjectCheck.Run(project));

    /// <summary>脚本静态编译检查：真实 Roslyn 编译全部启用的脚本（与 Runtime 预编译同口径）。</summary>
    /// <remarks>工程目录用于解析脚本引用的相对路径与约定目录（Scripts/References）——.hproj 传其所在目录。</remarks>
    public static string script_check(Project project, string? projectDirectory)
        => AutomationJson.Serialize(new
        {
            scripts = ScriptStaticCheck.Check(
                project.Scripts,
                projectDirectory,
                project.ScriptReferences,
                project.AllTags?.ToList())
                .Select(r => new
                {
                    id = r.ScriptId,
                    name = r.Name,
                    trigger = r.TriggerType.ToString(),
                    enabled = r.Enabled,
                    ok = r.Success,
                    errors = r.Errors.Select(e => new { e.Line, e.Column, e.Message }),
                }),
        });

    public static string analyze_layout(Project project, string screen)
    {
        if (!ProjectProjection.TryResolveScreen(project, screen, out var target, out var error))
            return ScreenKeyError(error!);
        return AutomationJson.Serialize(LayoutAnalyzer.Analyze(target!));
    }

    /// <summary>把画面渲染成 PNG（设计模式渲染，不含选中手柄）。</summary>
    /// <param name="language">出图语种；缺省用工程默认语种，不存在时回落到初始化语种。</param>
    public static string render_screen(Project project, string screen, string? outputPath = null,
        double scale = 1.0, string? language = null)
    {
        if (!ProjectProjection.TryResolveScreen(project, screen, out var target, out var error))
            return ScreenKeyError(error!);

        // 在这里拦而不是等渲染器抛 ArgumentOutOfRange：异常文案会被 MCP 宿主换成通用错误，agent 看不到原因
        if (double.IsNaN(scale) || scale <= 0)
            return ScreenKeyError($"缩放倍数 {scale} 无效，必须为正数（1.0 = 原尺寸）");

        var outPath = string.IsNullOrWhiteSpace(outputPath)
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hmi-render",
                $"{Sanitize(target!.Name)}_{DateTime.Now:yyyyMMdd_HHmmss}.png")
            : outputPath;

        // 传解析器：否则预览图上会把 @lang:key 原样画出来（见 BuildTextResolver 注释）
        // 传分层画面：与运行端/设计画布同口径（引用谁就垫谁），出图上能看到底部导航条
        return AutomationJson.Serialize(ScreenImageRenderer.RenderToPng(
            target!, outPath, scale, ScreenImageRenderer.BuildTextResolver(project, language),
            ScreenLayerResolver.Resolve(project, target!, ScreenLayerKind.Bottom, out _),
            ScreenLayerResolver.Resolve(project, target!, ScreenLayerKind.Top, out _),
            ScreenLayerResolver.Resolve(project, target!, ScreenLayerKind.Middle, out _),
            resolveScreenName: id => project.FindScreen(id)?.Name));
    }

    /// <summary>画面键解析失败时统一返回的形状（与写工具的 Failure 同构）。</summary>
    private static string ScreenKeyError(string error)
        => AutomationJson.Serialize(new { ok = false, error });

    /// <summary>把画面名清洗成安全文件名（画面名可能含 / : * 等非法字符）。</summary>
    internal static string Sanitize(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "screen" : cleaned;
    }
}
