using Hmi.Controls;
using Hmi.Core;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hmi.Tests;

/// <summary>
/// 语言表合并契约：内建词条打底 + 工程语言表按 key 覆盖。
/// <para>
/// 起因（真机实测，2026-09-24）：工程会把保存当时的语言表写进 .hproj，而三处词条装配点原先都是
/// "工程有语言表就用它、否则才用内建"的二选一——于是老工程里新增控件文案查不到，
/// 画面上直接画出键名（历史报警控件的表头显示 <c>history_col_time</c>、导出按钮显示 <c>historyexport</c>）。
/// </para>
/// </summary>
public class LanguagePackMergeTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    [Fact]
    public void Merge_KeepsBuiltInKeys_WhenProjectTableIsOutdated()
    {
        // 老工程的 zh 表里只有 no_alarm（保存于新增 history_* 之前）
        var project = new Dictionary<string, string> { ["zh"] = "{\"no_alarm\":\"无报警\"}" };

        var merged = BuiltInLanguagePack.Merge(project);
        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(merged["zh"])!;

        Assert.True(zh.ContainsKey("history_col_time"), "内建词条必须补齐工程缺失的键");
        Assert.True(zh.ContainsKey("history_export"));
        Assert.Equal("无报警", zh["no_alarm"]);
    }

    [Fact]
    public void Merge_LetsProjectOverrideBuiltInValues()
    {
        var project = new Dictionary<string, string> { ["zh"] = "{\"no_alarm\":\"设备正常\"}" };

        var merged = BuiltInLanguagePack.Merge(project);
        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(merged["zh"])!;

        Assert.Equal("设备正常", zh["no_alarm"]);          // 用户在工程里改过的翻译仍然优先
        Assert.Equal("报警消息", zh["alarm_message"]);     // 未改的键继续用内建
    }

    [Fact]
    public void Merge_KeepsProjectOnlyLanguages_AndToleratesBrokenJson()
    {
        var project = new Dictionary<string, string>
        {
            ["ja"] = "{\"no_alarm\":\"アラームなし\"}",   // 内建没有的语言：整份照收
            ["en"] = "{ 这不是 JSON }",                  // 损坏：退回内建，不抛异常
        };

        var merged = BuiltInLanguagePack.Merge(project);

        var ja = JsonSerializer.Deserialize<Dictionary<string, string>>(merged["ja"])!;
        Assert.Equal("アラームなし", ja["no_alarm"]);

        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(merged["en"])!;
        Assert.Equal("No Alarm", en["no_alarm"]);
    }

    [Fact]
    public void Merge_NullOrEmpty_EqualsBuiltInDefaults()
    {
        Assert.Equal(BuiltInLanguagePack.Default().Count, BuiltInLanguagePack.Merge(null).Count);
        Assert.Equal(BuiltInLanguagePack.Default()["zh"], BuiltInLanguagePack.Merge(new Dictionary<string, string>())["zh"]);
    }

    [Fact]
    public void Merge_EmptyProjectValue_DoesNotMaskBuiltInText()
    {
        // 空译文 = 待翻译（批量生成会给其它语言建空条目），不能把内建词条抹成空串
        var project = new Dictionary<string, string> { ["zh"] = "{\"no_alarm\":\"\"}" };

        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(BuiltInLanguagePack.Merge(project)["zh"])!;
        Assert.Equal("无报警", zh["no_alarm"]);

        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(BuiltInLanguagePack.Merge(project)["en"])!;
        Assert.Equal("No Alarm", en["no_alarm"]);
    }

    [Fact]
    public void AllKeys_KeepsKeysThatOnlyExistAsEmptyEntry()
    {
        var project = new Dictionary<string, string>
        {
            ["zh"] = "{\"主画面.Title.Text\":\"标题\"}",
            ["en"] = "{\"主画面.Title.Text\":\"\"}",
        };

        var keys = BuiltInLanguagePack.AllKeys(project);

        Assert.Contains("主画面.Title.Text", keys);
        Assert.Contains("no_alarm", keys);   // 内建词条仍在
    }

    /// <summary>
    /// 真机缺陷的回归：内建词条里必须存在历史报警控件用到的每一个 @lang 键。
    /// 解析器把缺失键标成 MISSING:xxx，任何一处漏词条都会在这里变红，而不是等到出图上看见键名。
    /// </summary>
    [Fact]
    public void AlarmHistoryWidget_EveryLangKeyExistsInBuiltInPack() => RunInSta(() =>
    {
        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(BuiltInLanguagePack.Chinese)!;
        Func<string, string> resolve = text =>
        {
            if (!text.StartsWith("@lang:", StringComparison.Ordinal)) return text;
            var key = text[6..];
            return zh.TryGetValue(key, out var value) ? value : $"MISSING:{key}";
        };

        var fe = new ScreenRenderer(WidgetRegistry.CreateDefault(), resolve)
            .Render(new AlarmHistoryWidget { Width = 900, Height = 320 }, designMode: true);

        var missing = new List<string>();
        Collect(fe, missing);

        Assert.True(missing.Count == 0, "内建词条缺少这些键：" + string.Join("、", missing));

        static void Collect(DependencyObject node, List<string> missing)
        {
            switch (node)
            {
                case TextBlock tb when tb.Text?.StartsWith("MISSING:", StringComparison.Ordinal) == true:
                    missing.Add(tb.Text);
                    break;
                case ContentControl { Content: string cs } when cs.StartsWith("MISSING:", StringComparison.Ordinal):
                    missing.Add(cs);
                    break;
                case ItemsControl ic:
                    foreach (var item in ic.Items)
                        if (item is string s && s.StartsWith("MISSING:", StringComparison.Ordinal)) missing.Add(s);
                    break;
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) Collect(VisualTreeHelper.GetChild(node, i), missing);
        }
    });
}
