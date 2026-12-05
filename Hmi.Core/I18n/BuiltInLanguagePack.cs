using System.Collections.Generic;
using System.Text.Json;

namespace Hmi.Core;

/// <summary>
/// 内建中英语言包——工程没有提供 <see cref="Project.Languages"/> 时的兜底词条。
/// </summary>
/// <remarks>
/// 这两份 JSON 原先只写在运行端的启动代码里（Runtime 的 MainWindow），于是**设计器没有词条可查**：
/// Studio 构造渲染器时既没传解析器、也没有本地化服务，<c>@lang:no_alarm</c> 这类带前缀的文本
/// 会被原样画在设计画布上（实测：报警条在设计预览里显示的就是 <c>@lang:no_alarm</c>）。
/// 抽到 Hmi.Core 让两端共用同一份，设计预览与运行表现才对得上。
/// </remarks>
public static class BuiltInLanguagePack
{
    public const string Chinese =
        "{\"title\":\"HMI 运行系统\",\"alarm_title\":\"报警\",\"no_alarm\":\"无报警\",\"alarm_time\":\"时间\"," +
        "\"alarm_message\":\"报警消息\",\"alarm_priority\":\"优先级\",\"alarm_demo_1\":\"温度过高警告\"," +
        "\"alarm_demo_2\":\"压力偏低\",\"alarm_demo_3\":\"通讯正常\",\"login\":\"登录\",\"recipe\":\"配方\"," +
        "\"sound_player\":\"声音\",\"video_player\":\"视频\",\"web_browser\":\"网页\",\"pie_chart\":\"饼图\"," +
        "\"history_col_time\":\"时间\",\"history_col_message\":\"报警消息\",\"history_col_priority\":\"优先级\"," +
        "\"history_col_state\":\"状态\",\"history_col_operator\":\"操作员\"," +
        "\"history_state_active\":\"活动\",\"history_state_cleared\":\"已清除\",\"history_state_acked\":\"已确认\"," +
        "\"history_range_today\":\"今天\",\"history_range_24h\":\"24小时\",\"history_range_7d\":\"7天\"," +
        "\"history_range_30d\":\"30天\",\"history_range_all\":\"全部\",\"history_range_custom\":\"自定义\"," +
        "\"history_start\":\"起\",\"history_end\":\"止\",\"history_prev\":\"上一页\",\"history_next\":\"下一页\"," +
        "\"history_page\":\"页\",\"history_records\":\"条记录\",\"history_export\":\"导出\"," +
        "\"history_export_ok\":\"导出成功\",\"history_export_fail\":\"导出失败\",\"history_empty\":\"无历史记录\"," +
        "\"history_error\":\"查询失败\",\"history_exporting\":\"正在导出…\"," +
        "\"history_ack_time\":\"确认时间\",\"history_category\":\"类别\"," +
        "\"alarm_category\":\"类别\",\"alarm_state\":\"状态\",\"alarm_operator\":\"操作员\"," +
        "\"alarm_ack\":\"确认\",\"alarm_jump\":\"跳转\",\"alarm_ack_all\":\"全部确认\"," +
        "\"alarm_ack_selected\":\"确认选中\",\"alarm_empty\":\"无报警\",\"alarm_unacked\":\"未确认\"," +
        "\"alarm_total\":\"共\",\"not_logged_in\":\"未登录\",\"logout\":\"登出\"," +
        "\"current_user\":\"当前用户\",\"numeric_input_title\":\"数值输入\"," +
        "\"numeric_input_cancel\":\"取消\",\"numeric_input_commit\":\"确认\"," +
        "\"numeric_input_close\":\"关闭（放弃修改）\"}";

    public const string English =
        "{\"title\":\"HMI Runtime\",\"alarm_title\":\"Alarm\",\"no_alarm\":\"No Alarm\",\"alarm_time\":\"Time\"," +
        "\"alarm_message\":\"Message\",\"alarm_priority\":\"Priority\",\"alarm_demo_1\":\"High Temperature\"," +
        "\"alarm_demo_2\":\"Low Pressure\",\"alarm_demo_3\":\"Comm OK\",\"login\":\"Login\",\"recipe\":\"Recipe\"," +
        "\"sound_player\":\"Sound\",\"video_player\":\"Video\",\"web_browser\":\"Web\",\"pie_chart\":\"Pie\"," +
        "\"history_col_time\":\"Time\",\"history_col_message\":\"Message\",\"history_col_priority\":\"Priority\"," +
        "\"history_col_state\":\"State\",\"history_col_operator\":\"Operator\"," +
        "\"history_state_active\":\"Active\",\"history_state_cleared\":\"Cleared\",\"history_state_acked\":\"Acked\"," +
        "\"history_range_today\":\"Today\",\"history_range_24h\":\"24h\",\"history_range_7d\":\"7 days\"," +
        "\"history_range_30d\":\"30 days\",\"history_range_all\":\"All\",\"history_range_custom\":\"Custom\"," +
        "\"history_start\":\"From\",\"history_end\":\"To\",\"history_prev\":\"Prev\",\"history_next\":\"Next\"," +
        "\"history_page\":\"page\",\"history_records\":\"records\",\"history_export\":\"Export\"," +
        "\"history_export_ok\":\"Exported\",\"history_export_fail\":\"Export failed\",\"history_empty\":\"No history\"," +
        "\"history_error\":\"Query failed\",\"history_exporting\":\"Exporting…\"," +
        "\"history_ack_time\":\"Ack time\",\"history_category\":\"Category\"," +
        "\"alarm_category\":\"Category\",\"alarm_state\":\"State\",\"alarm_operator\":\"Operator\"," +
        "\"alarm_ack\":\"Ack\",\"alarm_jump\":\"Go\",\"alarm_ack_all\":\"Ack all\"," +
        "\"alarm_ack_selected\":\"Ack selected\",\"alarm_empty\":\"No alarms\",\"alarm_unacked\":\"Unacked\"," +
        "\"alarm_total\":\"Total\",\"not_logged_in\":\"Not logged in\",\"logout\":\"Logout\"," +
        "\"current_user\":\"Current user\",\"numeric_input_title\":\"Numeric Input\"," +
        "\"numeric_input_cancel\":\"Cancel\",\"numeric_input_commit\":\"OK\"," +
        "\"numeric_input_close\":\"Close (discard)\"}";

    /// <summary>默认语言表（zh / en），可直接交给 <c>ILocalizationService.Initialize</c>。</summary>
    public static Dictionary<string, string> Default() => new()
    {
        ["zh"] = Chinese,
        ["en"] = English,
    };

    /// <summary>
    /// 合并工程语言表与内建词条：**内建打底、工程覆盖**（同 key 以工程为准）。
    /// </summary>
    /// <param name="projectLanguages">工程语言表（lang → JSON 串）；null/空 时等价于 <see cref="Default"/>。</param>
    /// <remarks>
    /// 为什么必须合并，而不是"工程语言表优先、没有才用内建"：
    /// 保存工程时会把它当时的语言表一起写进 .hproj，之后再新增的控件文案（<c>@lang:key</c>）在旧工程里查不到，
    /// 画面上就会直接显示出键名（实测：历史报警控件的表头显示 <c>history_col_time</c>、导出按钮显示 <c>historyexport</c>，
    /// 而同一个画面上的 <c>no_alarm</c> 正常）。合并后老工程自动获得新增词条，同时保留用户在工程里做过的翻译改写。
    /// </remarks>
    public static Dictionary<string, string> Merge(Dictionary<string, string>? projectLanguages)
    {
        var merged = Default();
        if (projectLanguages == null || projectLanguages.Count == 0) return merged;

        foreach (var (lang, json) in projectLanguages)
        {
            if (string.IsNullOrWhiteSpace(json)) continue;
            merged[lang] = MergeJson(merged.TryGetValue(lang, out var builtIn) ? builtIn : "{}", json);
        }
        return merged;
    }

    /// <summary>
    /// 工程 JSON 覆盖内建 JSON（同 key 取工程值），损坏的工程语言表退回内建、不抛异常。
    /// 空译文视为"未翻译"（批量生成会给其它语言建空词条），不覆盖内建值——否则内建词条会被空串抹掉。
    /// </summary>
    private static string MergeJson(string builtInJson, string projectJson)
    {
        var map = Parse(builtInJson);
        foreach (var (key, value) in Parse(projectJson))
        {
            if (string.IsNullOrEmpty(value)) continue;
            map[key] = value;
        }
        return JsonSerializer.Serialize(map);
    }

    /// <summary>
    /// 所有语言出现过的 key 并集（内建词条 + 工程词条，含只有空条目的 Key），去重、按序数排序。
    /// 词条下拉、工程检查共用这一份口径，避免各自解析 JSON。
    /// </summary>
    /// <remarks>
    /// 这里直接取工程原始表而不是 <see cref="Merge"/> 的结果：空条目被 Merge 忽略，
    /// 但它仍然是"已定义、待翻译"的 Key，属性面板下拉与引用检查都要能看到。
    /// </remarks>
    public static IReadOnlyList<string> AllKeys(Dictionary<string, string>? projectLanguages)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var json in Default().Values)
        {
            foreach (var key in Parse(json).Keys)
                set.Add(key);
        }

        if (projectLanguages != null)
        {
            foreach (var json in projectLanguages.Values)
            {
                foreach (var key in Parse(json).Keys)
                    set.Add(key);
            }
        }

        return set.ToList();
    }

    private static Dictionary<string, string> Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }
}
