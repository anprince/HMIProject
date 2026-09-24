using Hmi.Automation.Dto;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Automation;

/// <summary>
/// 工程静态检查封装：把 <see cref="ProjectChecker"/> 的报告转成可序列化 DTO。
/// </summary>
public static class ProjectCheck
{
    public static CheckReportDto Run(Project project)
    {
        // ProjectChecker 用 Tag.FullName（分组.变量名）比对变量引用，而 GroupName 只在
        // ProjectService.LoadAsync 里被反向填充。若不补齐，直接构造的工程（联机内存工程、
        // 单测）会把所有「分组.变量名」形式绑定误判为悬空引用 —— 满屏假错误。
        project.FillTagGroupNames();

        var report = ProjectChecker.Check(project);

        return new CheckReportDto(
            report.ErrorCount,
            report.WarningCount,
            report.Items.Select(i => new CheckItemDto(
                i.Level.ToString(),
                i.Message,
                i.Source,
                i.Detail)).ToList());
    }
}
