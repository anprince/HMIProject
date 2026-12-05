using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>检查结果条目</summary>
public sealed class CheckItem
{
    public enum Severity { Info, Warning, Error }

    public Severity Level { get; set; }
    public string Message { get; set; } = "";
    public string? Source { get; set; }
    public string? Detail { get; set; }
}

/// <summary>检查报告</summary>
public sealed class CheckReport
{
    public DateTime CheckTime { get; set; } = DateTime.Now;
    public string ProjectName { get; set; } = "";
    public List<CheckItem> Items { get; set; } = new();
    public int ErrorCount => Items.Count(i => i.Level == CheckItem.Severity.Error);
    public int WarningCount => Items.Count(i => i.Level == CheckItem.Severity.Warning);
    public bool HasErrors => ErrorCount > 0;
}

/// <summary>工程静态检查器——校验绑定变量存在性、资源引用完整性等（M4-3）</summary>
public static class ProjectChecker
{
    public static CheckReport Check(Project project)
    {
        var report = new CheckReport { ProjectName = project.Name, CheckTime = DateTime.Now };

        var tagNames = new HashSet<string>(project.AllTags.Select(t => t.FullName));
        var screenIds = new HashSet<string>(project.Screens.Select(s => s.Id));

        foreach (var screen in project.Screens)
            CheckScreenWidgets(project, screen, tagNames, screenIds, report);

        // 启动画面
        if (!string.IsNullOrEmpty(project.StartScreenId) && !screenIds.Contains(project.StartScreenId))
            report.Items.Add(new CheckItem { Level = CheckItem.Severity.Error,
                Source = "Project.StartScreenId", Message = $"启动画面ID '{project.StartScreenId}' 不存在" });

        // 报警标签（仅校验变量模式；直接地址模式无变量表依赖）
        foreach (var alarm in project.AllAlarms)
        {
            if (alarm.DataSource == DataSourceType.DirectAddress)
                continue;
            if (!string.IsNullOrEmpty(alarm.TagName) && !tagNames.Contains(alarm.TagName))
                report.Items.Add(new CheckItem { Level = CheckItem.Severity.Error,
                    Source = $"Alarm:{alarm.Id}", Message = $"报警 '{alarm.Message}' 引用的标签 '{alarm.TagName}' 不存在" });
        }

        // 配方标签
        foreach (var recipeGroup in project.Recipes)
        {
            foreach (var recipe in recipeGroup.Recipes)
            {
                foreach (var field in recipe.Fields)
                {
                    if (!tagNames.Contains(field.TagName))
                        report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                            Source = $"Recipe:{recipeGroup.Name}/{recipe.Name}",
                            Message = $"配方字段标签 '{field.TagName}' 不存在" });
                }
            }
        }

        // 分层画面引用（底层/中层/顶层）：自引用 / 悬空 / 循环。
        // 自引用与悬空会让该层被**静默禁用**（设计预览看不出问题、运行端只是少了一层），故按 Error 报；
        // 循环在当前"单层合成"渲染下不会崩，但配置意图无法解释，按 Warning 报（措辞已说明会禁用该层）。
        foreach (var issue in ScreenLayerResolver.Inspect(project))
        {
            report.Items.Add(new CheckItem
            {
                Level = issue.Issue == ScreenLayerIssue.Cyclic
                    ? CheckItem.Severity.Warning
                    : CheckItem.Severity.Error,
                Source = $"ScreenLayer:{issue.Kind}",
                Message = issue.Message
            });
        }

        report.Items.Add(new CheckItem { Level = CheckItem.Severity.Info,
            Message = $"工程 '{project.Name}' 包含 {project.Screens.Count} 画面、" +
                      $"{project.AllTags.Count()} 变量、{CountAllWidgets(project.Screens)} 控件、" +
                      $"{project.AllAlarms.Count()} 报警" });

        return report;
    }

    private static void CheckScreenWidgets(Project project, Screen screen,
        HashSet<string> tagNames, HashSet<string> screenIds, CheckReport report)
    {
        WalkWidgets(screen.Widgets, (widget, path) =>
        {
            var widgetType = widget.GetType();

            // 直接读取 TagName（通过 IHasDataBinding 接口）
            var tagName = (widget as IHasDataBinding)?.TagName;
            if (!string.IsNullOrEmpty(tagName) && !tagNames.Contains(tagName))
                report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                    Source = $"Screen:{screen.Name}/{widgetType.Name}",
                    Message = $"绑定的标签 '{tagName}' 不存在" });

            // 地址偏移校验：偏移只在直接地址模式生效，索引变量必须在变量表里，基地址必须可偏移
            if (widget is IHasDataBinding binding &&
                (binding.DirectAddressOffset != 0 || !string.IsNullOrEmpty(binding.DirectAddressOffsetTag)))
            {
                var source = $"Screen:{screen.Name}/{widgetType.Name}";
                void Warn(string message) => report.Items.Add(new CheckItem
                {
                    Level = CheckItem.Severity.Warning,
                    Source = source,
                    Message = message,
                });

                if (binding.DataSource != DataSourceType.DirectAddress)
                {
                    Warn($"配置了地址偏移（偏移 {binding.DirectAddressOffset}，索引 " +
                         $"'{binding.DirectAddressOffsetTag ?? "(空)"}'），但数据来源是「变量」，运行时偏移不会生效");
                }
                else
                {
                    if (!string.IsNullOrEmpty(binding.DirectAddressOffsetTag) &&
                        !tagNames.Contains(binding.DirectAddressOffsetTag))
                        Warn($"偏移索引变量 '{binding.DirectAddressOffsetTag}' 不存在（运行时索引按 0 处理）");

                    if (!string.IsNullOrEmpty(binding.DirectAddress))
                    {
                        var type = binding.DirectDataType ?? AddressParser.DefaultDataType(binding.DirectAddress);
                        var plcType = project.Devices.FirstOrDefault(x => x.Id == binding.DirectDeviceId)?.PlcType
                                      ?? project.Devices.FirstOrDefault()?.PlcType;
                        // 只配索引变量时静态偏移为 0，用 1 探测校验地址本身（0 会短路成功）
                        var probeShift = binding.DirectAddressOffset != 0 ? binding.DirectAddressOffset : 1;
                        if (!PlcAddressOffset.TryApply(binding.DirectAddress, probeShift, type, plcType,
                                out _, out var addressError))
                            Warn($"直接地址 '{binding.DirectAddress}' 无法应用地址偏移：{addressError}（运行时退回基地址）");
                    }
                }
            }

            // 反射获取 TagNames (List<string>) 属性
            foreach (var tagListProp in GetTagListProperties(widgetType))
            {
                var list = tagListProp.GetValue(widget) as List<string>;
                if (list != null)
                    foreach (var t in list.Where(t => !string.IsNullOrEmpty(t) && !tagNames.Contains(t)))
                        report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                            Source = $"Screen:{screen.Name}/{widgetType.Name}",
                            Message = $"图表标签 '{t}' 不存在" });
            }

            // 反射检查 TargetScreenId
            var targetProp = widgetType.GetProperty("TargetScreenId");
            if (targetProp != null)
            {
                var targetId = targetProp.GetValue(widget) as string;
                if (!string.IsNullOrEmpty(targetId) && !screenIds.Contains(targetId))
                    report.Items.Add(new CheckItem { Level = CheckItem.Severity.Error,
                        Source = $"Screen:{screen.Name}/{widgetType.Name}",
                        Message = $"跳转目标画面ID '{targetId}' 不存在" });
            }

            // 反射检查 Source (Image)
            var sourceProp = widgetType.GetProperty("Source");
            if (sourceProp != null && sourceProp.PropertyType == typeof(string))
            {
                var src = sourceProp.GetValue(widget) as string;
                if (!string.IsNullOrEmpty(src) && !IsResourceAccessible(src))
                    report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                        Source = $"Screen:{screen.Name}/{widgetType.Name}",
                        Message = $"资源 '{src}' 不可访问" });
            }

            // 越界检查（严格：任一矩形边超出画面边界即警告）
            if (IsOutOfBounds(widget, screen.Width, screen.Height))
                report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                    Source = $"Screen:{screen.Name}/{widgetType.Name}",
                    Message = $"控件超出画面边界：位置({widget.X:F0},{widget.Y:F0}) 尺寸({widget.Width:F0}x{widget.Height:F0})，画面 {screen.Width:F0}x{screen.Height:F0}" });

            // 反射检查 RecipeGroupId
            var recipeProp = widgetType.GetProperty("RecipeGroupId");
            if (recipeProp != null)
            {
                var rgId = recipeProp.GetValue(widget) as string;
                if (!string.IsNullOrEmpty(rgId))
                {
                    var found = project.Recipes.Any(r => r.Id == rgId);
                    if (!found)
                        report.Items.Add(new CheckItem { Level = CheckItem.Severity.Warning,
                            Source = $"Screen:{screen.Name}/{widgetType.Name}",
                            Message = $"引用的配方组ID '{rgId}' 不存在" });
                }
            }
        });
    }

    private static IEnumerable<PropertyInfo> GetTagListProperties(Type widgetType)
    {
        return widgetType.GetProperties()
            .Where(p => p.Name == "TagNames" && p.PropertyType == typeof(List<string>));
    }

    /// <summary>判断控件矩形是否超出画面边界（严格：任一矩形边越界即 true）。供校验与设计器视觉提示共用。</summary>
    public static bool IsOutOfBounds(Widget widget, double screenWidth, double screenHeight)
    {
        return widget.X < 0 || widget.Y < 0
            || widget.X + widget.Width > screenWidth
            || widget.Y + widget.Height > screenHeight;
    }

    private static void WalkWidgets(List<Widget> widgets, Action<Widget, string> action, string path = "")
    {
        foreach (var w in widgets)
        {
            action(w, path);
            var childrenProp = w.GetType().GetProperty("Children");
            if (childrenProp?.GetValue(w) is List<Widget> children)
                WalkWidgets(children, action, path + "/" + (w.Name ?? "?"));
        }
    }

    private static int CountAllWidgets(List<Screen> screens)
    {
        int count = 0;
        foreach (var s in screens)
            WalkWidgets(s.Widgets, (_, _) => count++);
        return count;
    }

    private static bool IsResourceAccessible(string path)
    {
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
         || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return true;
        try
        {
            if (File.Exists(path)) return true;
            var fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
            return File.Exists(fullPath);
        }
        catch { return false; }
    }
}
