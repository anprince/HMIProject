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

        var items = report.Items.Select(i => new CheckItemDto(
            i.Level.ToString(),
            i.Message,
            i.Source,
            i.Detail)).ToList();

        // 加载时被静默跳过的未知控件类型不会出现在内存工程里，继续保存就永久丢失——
        // 必须在这里显式报出来（WidgetJsonConverter 本身零依赖，只能记录不能上报）
        var skipped = WidgetJsonConverter.SkippedWidgetTypes;
        var warnings = report.WarningCount;
        foreach (var (discriminator, count) in skipped)
        {
            items.Add(new CheckItemDto(
                "Warning",
                $"工程包含 {count} 个未知类型「{discriminator}」的控件，加载时已被跳过" +
                "（可能来自更高版本或未加载的插件）。继续保存工程将永久丢失这些控件",
                "Widget",
                null));
            warnings++;
        }

        return new CheckReportDto(report.ErrorCount, warnings, items);
    }
}
