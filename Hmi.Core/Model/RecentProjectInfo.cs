namespace Hmi.Core;

/// <summary>最近工程信息</summary>
public sealed class RecentProjectInfo
{
    /// <summary>工程文件完整路径</summary>
    public string FilePath { get; set; } = "";

    /// <summary>工程名称</summary>
    public string Name { get; set; } = "";

    /// <summary>最后打开时间（本地时间）</summary>
    public DateTime LastOpened { get; set; } = DateTime.Now;
}
