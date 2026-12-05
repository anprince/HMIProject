using Hmi.Automation.Dto;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// Project → 对外 DTO 的投影。所有对外暴露的数据必须经此过一遍：
/// 白名单字段 + 显式排除密钥类字段（AgentSettings.ApiKey / User.PasswordHash /
/// DeviceConfig.Options 的值）——工具返回值会被外部 agent 直接送进云端 LLM。
/// </summary>
public static class ProjectProjection
{
    public static ProjectSummary ToSummary(Project p) => new(
        p.Name,
        p.Author,
        p.SchemaVersion,
        $"{p.BaseResolution.Width}x{p.BaseResolution.Height}",
        p.Screens.Count,
        p.Screens.Sum(s => s.Widgets.Count),
        p.TagGroups.Count,
        p.AllTags.Count(),
        p.Devices.Count,
        p.AllAlarms.Count(),
        p.Scripts.Count,
        // 分层引用是每张画面自己的属性（见 ScreenSummary 的 BottomScreenId/TopScreenId）：
        // agent 核对"导航条为什么没出现"要看具体那张画面的引用
        p.StartScreenId);

    public static IReadOnlyList<ScreenSummary> ToScreenList(Project p) =>
        p.Screens.Select(s => new ScreenSummary(
            s.Id, s.Name, s.ScreenNumber, $"{s.Width}x{s.Height}", s.Widgets.Count,
            s.BottomScreenId, s.MiddleScreenId, s.TopScreenId)).ToList();

    public static ScreenDetail ToScreenDetail(Project p, string screenKey)
    {
        var screen = ResolveScreen(p, screenKey);
        return new ScreenDetail(
            screen.Id, screen.Name, screen.ScreenNumber, screen.Width, screen.Height,
            screen.Widgets.Select(ToWidgetSummary).ToList());
    }

    public static IReadOnlyList<TagGroupSummary> ToTagGroups(Project p, string? groupFilter = null)
    {
        // FullName（分组.变量名）是运行时全局唯一 Key，由 GroupName 派生，而 GroupName 只在
        // ProjectService.LoadAsync 里被反向填充。调用方若直接构造 Project（联机场景的内存工程、
        // 单测）就会缺分组前缀，导出的名字与控件绑定用的 key 不一致 → agent 拿着它去绑定必然失败。
        // 此处幂等补齐，保证对外契约稳定。
        p.FillTagGroupNames();

        return p.TagGroups
            .Where(g => string.IsNullOrEmpty(groupFilter)
                        || string.Equals(g.Name, groupFilter, StringComparison.OrdinalIgnoreCase))
            .Select(g => new TagGroupSummary(g.Name, g.Tags.Count,
                g.Tags.Select(t => new TagSummary(
                    t.FullName, t.DeviceId, t.Address, t.DataType.ToString(),
                    t.Access.ToString(), t.Scan.ToString(), t.Scale, t.Offset, t.Unit, t.Comment)).ToList()))
            .ToList();
    }

    public static IReadOnlyList<DeviceSummary> ToDevices(Project p) =>
        p.Devices.Select(d => new DeviceSummary(
            d.Id, d.Name, d.PlcType.ToString(), d.Host, d.Port, d.TimeoutMs,
            d.Options.Keys.ToList(),
            d.InovanceProtocol?.ToString(), d.InovanceSeries)).ToList();

    public static IReadOnlyList<AlarmSummary> ToAlarms(Project p) =>
        p.AllAlarms.Select(a => new AlarmSummary(
            a.Id, a.Message,
            a.DataSource.ToString(),
            a.DataSource == DataSourceType.DirectAddress ? (a.DirectAddress ?? "") : a.TagName,
            a.Condition.ToString(), a.Threshold, a.Priority, a.Enabled, a.Group)).ToList();

    /// <summary>解析画面：支持 Id / 名称 / 画面编号三种写法。失败抛出带可用画面清单的异常。</summary>
    public static Screen ResolveScreen(Project p, string key)
        => TryResolveScreen(p, key, out var screen, out var error)
            ? screen!
            : throw new InvalidOperationException(error);

    /// <summary>
    /// 解析画面的不抛异常版本：失败时给出带「可用画面清单」的原因。
    /// </summary>
    /// <remarks>
    /// 读工具（get_screen / analyze_layout / render_screen）用它把可预期的输入错误包成
    /// <c>{ ok:false, error }</c> 返回——MCP 宿主会把工具异常替换成
    /// <c>An error occurred invoking 'xxx'</c> 这类通用文案，agent 据此无法自我纠正
    /// （与写工具同一条教训，见 docs/AUTOMATION.md）。
    /// </remarks>
    public static bool TryResolveScreen(Project p, string key, out Screen? screen, out string? error)
    {
        screen =
            p.Screens.FirstOrDefault(s => string.Equals(s.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? p.Screens.FirstOrDefault(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? (int.TryParse(key, out var n) ? p.Screens.FirstOrDefault(s => s.ScreenNumber == n) : null);

        if (screen != null)
        {
            error = null;
            return true;
        }

        var available = string.Join(", ", p.Screens.Select(s => $"{s.ScreenNumber}:{s.Name}"));
        error = $"未找到画面 '{key}'；可用画面: [{available}]";
        return false;
    }

    private static WidgetSummary ToWidgetSummary(Widget w) => new(
        w.Id,
        WidgetJsonConverter.ComputeDiscriminator(w.GetType()),   // 与序列化判别名严格一致
        w.Name,
        w.X, w.Y, w.Width, w.Height, w.ZIndex, w.Rotation, w.Visible,
        WidgetProjection.ToPropertyMap(w));
}
