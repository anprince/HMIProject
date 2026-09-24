// UseWPF 项目的隐式 using 不含 System.IO
using System.ComponentModel;
using System.IO;
using Hmi.Automation;
using Hmi.Core;
using ModelContextProtocol.Server;

namespace Hmi.Mcp.Tools;

/// <summary>
/// 离线工程工具：读取工程结构、静态检查、布局分析、画面渲染。
/// 全部只读——不修改工程文件、不连接 PLC、不需要 Studio/Runtime 进程。
/// </summary>
[McpServerToolType]
public static class ProjectTools
{
    [McpServerTool, Description("读取工程概览：画面数/控件数/变量数/设备数/报警数、基础分辨率、启动画面")]
    public static async Task<string> project_info(
        [Description("工程路径：.hproj 文件，或含 project.json 的开发模式工程目录")] string path,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToSummary(await ProjectSession.GetAsync(path, ct)));

    [McpServerTool, Description("列出工程全部画面（Id/名称/编号/尺寸/控件数/底层上层引用）")]
    public static async Task<string> list_screens(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToScreenList(await ProjectSession.GetAsync(path, ct)));

    [McpServerTool, Description("按画面 Id、名称或编号获取画面详情（含全部控件及其属性）")]
    public static async Task<string> get_screen(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号（任一）")] string screen,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToScreenDetail(await ProjectSession.GetAsync(path, ct), screen));

    [McpServerTool, Description("列出变量表（分组 + 变量：全名/设备/地址/类型/读写/扫描类/缩放偏移/单位/注释）")]
    public static async Task<string> list_tags(
        [Description("工程路径")] string path,
        [Description("可选：只导出指定分组名")] string? group = null,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToTagGroups(await ProjectSession.GetAsync(path, ct), group));

    [McpServerTool, Description("列出设备（Id/名称/PLC类型/地址/端口/超时/Options 键名；不含任何密钥值）")]
    public static async Task<string> list_devices(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToDevices(await ProjectSession.GetAsync(path, ct)));

    [McpServerTool, Description("列出全部报警定义（条件/阈值/优先级/是否启用/数据来源）")]
    public static async Task<string> list_alarms(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectProjection.ToAlarms(await ProjectSession.GetAsync(path, ct)));

    [McpServerTool, Description("工程静态检查：变量引用/启动画面/跳转目标/资源引用/越界。返回错误与警告清单（含分级）")]
    public static async Task<string> check_project(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => AutomationJson.Serialize(ProjectCheck.Run(await ProjectSession.GetAsync(path, ct)));

    [McpServerTool, Description("画面布局分析：越界 / 零尺寸 / 负坐标 / 同层重叠（纯计算，不渲染，比截图更快）")]
    public static async Task<string> analyze_layout(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号")] string screen,
        CancellationToken ct = default)
    {
        var project = await ProjectSession.GetAsync(path, ct);
        var target = ProjectProjection.ResolveScreen(project, screen);
        return AutomationJson.Serialize(LayoutAnalyzer.Analyze(target));
    }

    [McpServerTool, Description("把画面渲染成 PNG 图片并返回落盘路径与像素尺寸（agent 可用文件查看能力直接看图）")]
    public static async Task<string> render_screen(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号")] string screen,
        [Description("可选：输出 PNG 路径，缺省写入临时目录")] string? outputPath = null,
        [Description("可选：缩放倍数，默认 1.0")] double scale = 1.0,
        CancellationToken ct = default)
    {
        var project = await ProjectSession.GetAsync(path, ct);
        var target = ProjectProjection.ResolveScreen(project, screen);
        var outPath = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(Path.GetTempPath(), "hmi-render",
                $"{Sanitize(target.Name)}_{DateTime.Now:yyyyMMdd_HHmmss}.png")
            : outputPath;

        // 传解析器：离线预览同样要把 @lang:key 解析成文字，与 Studio / 运行端表现一致
        // 传分层画面：底层导航条/上层弹窗也要画出来，否则出图与运行端不一致
        return AutomationJson.Serialize(ScreenImageRenderer.RenderToPng(
            target, outPath, scale, ScreenImageRenderer.BuildTextResolver(project),
            ScreenLayerResolver.Resolve(project, target, ScreenLayerKind.Bottom, out _),
            ScreenLayerResolver.Resolve(project, target, ScreenLayerKind.Top, out _)));
    }

    /// <summary>把画面名清洗成安全文件名（画面名可能含 / : * 等非法字符）。</summary>
    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "screen" : cleaned;
    }
}
