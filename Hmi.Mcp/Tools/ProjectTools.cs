using System.ComponentModel;
using System.IO;
using Hmi.Automation;
using Hmi.Automation.Tools;
using Hmi.Core;
using ModelContextProtocol.Server;

namespace Hmi.Mcp.Tools;

/// <summary>
/// 离线工程工具：读取工程结构、静态检查、布局分析、画面渲染。
/// 全部只读——不修改工程文件、不连接 PLC、不需要 Studio/Runtime 进程。
/// </summary>
/// <remarks>
/// 业务逻辑全部复用 <see cref="StudioReadTools"/> 的纯函数（Studio 联机通道同源），
/// 这里只负责取工程快照（<see cref="ProjectSession"/>）——两通道对同一工程产出完全一致的结果。
/// </remarks>
[McpServerToolType]
public static class ProjectTools
{
    [McpServerTool, Description("读取工程概览：画面数/控件数/变量数/设备数/报警数、基础分辨率、启动画面")]
    public static Task<string> project_info(
        [Description("工程路径：.hproj 文件，或含 project.json 的开发模式工程目录")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.get_project_info(project));

    [McpServerTool, Description("列出工程全部画面（Id/名称/编号/尺寸/控件数/底层上层引用）")]
    public static Task<string> list_screens(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.list_screens(project));

    [McpServerTool, Description("按画面 Id、名称或编号获取画面详情（含全部控件及其属性）")]
    public static Task<string> get_screen(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号（任一）")] string screen,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.get_screen(project, screen));

    [McpServerTool, Description("列出变量表（分组 + 变量：全名/设备/地址/类型/读写/扫描类/缩放偏移/单位/注释）")]
    public static Task<string> list_tags(
        [Description("工程路径")] string path,
        [Description("可选：只导出指定分组名")] string? group = null,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.list_tags(project, group));

    [McpServerTool, Description("列出设备（Id/名称/PLC类型/地址/端口/超时/Options 键名；不含任何密钥值）")]
    public static Task<string> list_devices(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.list_devices(project));

    [McpServerTool, Description("列出全部报警定义（条件/阈值/优先级/是否启用/数据来源）")]
    public static Task<string> list_alarms(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.list_alarms(project));

    [McpServerTool, Description("工程静态检查：变量引用/启动画面/跳转目标/资源引用/越界。返回错误与警告清单（含分级）")]
    public static Task<string> check_project(
        [Description("工程路径")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.check_project(project));

    [McpServerTool, Description("脚本编译检查：用真实 Roslyn 编译工程全部启用的脚本，返回逐脚本错误清单（含用户视角行号）。不需要 Runtime/Studio 在运行")]
    public static Task<string> script_check(
        [Description("工程路径：.hproj 文件，或含 project.json 的开发模式工程目录")] string path,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.script_check(project, ResolveProjectDirectory(path)));

    /// <summary>工程路径 → 工程目录（.hproj 文件取所在文件夹；目录原样返回），供脚本引用相对路径解析</summary>
    private static string? ResolveProjectDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var full = Path.GetFullPath(path);
        return Directory.Exists(full) ? full : Path.GetDirectoryName(full);
    }

    [McpServerTool, Description("画面布局分析：越界 / 零尺寸 / 负坐标 / 同层重叠（纯计算，不渲染，比截图更快）")]
    public static Task<string> analyze_layout(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号")] string screen,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.analyze_layout(project, screen));

    [McpServerTool, Description("把画面渲染成 PNG 图片并返回落盘路径与像素尺寸（agent 可用文件查看能力直接看图）")]
    public static Task<string> render_screen(
        [Description("工程路径")] string path,
        [Description("画面 Id / 名称 / 编号")] string screen,
        [Description("可选：输出 PNG 路径，缺省写入临时目录")] string? outputPath = null,
        [Description("可选：缩放倍数，默认 1.0")] double scale = 1.0,
        CancellationToken ct = default)
        => WithProjectAsync(path, ct, project => StudioReadTools.render_screen(project, screen, outputPath, scale));

    /// <summary>
    /// 取工程快照并执行，路径类错误（不存在/为空）返回结构化结果。
    /// </summary>
    /// <remarks>
    /// 必须在工具层接住：抛出去会被 MCP 宿主换成 "An error occurred invoking ..." 通用文案，
    /// agent 看不到「工程路径不存在: xxx」这种它必须据以自我纠正的原因（实测得出）。
    /// </remarks>
    private static async Task<string> WithProjectAsync(string path, CancellationToken ct, Func<Project, string> body)
    {
        Project project;
        try
        {
            project = await ProjectSession.GetAsync(path, ct);
        }
        catch (FileNotFoundException ex)
        {
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }

        return body(project);
    }
}
