namespace Hmi.Core;

/// <summary>
/// 新建工程的纯数据构造——Studio 菜单与 MCP new_project 工具共用，
/// 保证两条路径初始化的工程内容完全一致（默认画面 / 报警组 / 三级账号）。
/// 只构造数据，不涉及 UI 状态、对话框或磁盘 I/O。
/// </summary>
public static class ProjectFactory
{
    /// <summary>新建工程的默认分辨率。</summary>
    public const int DefaultWidth = 1024;
    public const int DefaultHeight = 768;

    /// <summary>
    /// 构造一个空白工程：Screen1 + 默认报警组 + admin/eng/operator 三个默认账号。
    /// 调用方负责校验 name/width/height（见 <see cref="ValidateName"/> / <see cref="ValidateResolution"/>）。
    /// </summary>
    public static Project CreateNew(string name, int width, int height)
    {
        var project = new Project
        {
            Name = name.Trim(),
            BaseResolution = new SizeD(width, height),
            Users = UserManager.CreateDefaultUsers(),
            AlarmGroups = { new AlarmGroup { Name = "默认报警组" } }
        };
        project.Screens.Add(new Screen
        {
            Name = "Screen1",
            Width = width,
            Height = height
        });
        return project;
    }

    /// <summary>校验工程名。返回 null 表示合法；否则返回可直接展示给调用方的错误。</summary>
    public static string? ValidateName(string? name)
        => string.IsNullOrWhiteSpace(name) ? "工程名称不能为空" : null;

    /// <summary>校验分辨率，返回 null 表示合法。</summary>
    public static string? ValidateResolution(int width, int height)
    {
        if (width is < 320 or > 4096) return "分辨率宽度须在 320~4096 之间";
        if (height is < 240 or > 2160) return "分辨率高度须在 240~2160 之间";
        return null;
    }
}
