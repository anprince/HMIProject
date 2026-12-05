using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 工程检查里的多语言规则：引用了不存在的词条 / 工程自定义词条无人引用 / Key 不符合命名约定。
/// 内建词条（no_alarm 等）既不该报缺失，也不该报孤立。
/// </summary>
public class LocalizationProjectCheckTests
{
    private static Project CreateProject()
    {
        var project = new Project { Name = "I18nCheck" };
        project.Screens.Add(new Screen { Name = "Main", ScreenNumber = 1 });
        return project;
    }

    private static bool HasMessage(CheckReport report, string fragment)
        => report.Items.Any(i => i.Message.Contains(fragment, StringComparison.Ordinal));

    [Fact]
    public void ReferencedMissingKey_IsWarning()
    {
        var project = CreateProject();
        project.Screens[0].Widgets.Add(new TextLabelWidget { Text = "x", TextKey = "Main.Label.Text" });

        var report = ProjectChecker.Check(project);

        Assert.Contains(report.Items, i =>
            i.Level == CheckItem.Severity.Warning
            && i.Message.Contains("Main.Label.Text", StringComparison.Ordinal)
            && i.Message.Contains("不存在", StringComparison.Ordinal));
    }

    [Fact]
    public void CustomKeyWithoutReference_IsOrphanWarning()
    {
        var project = CreateProject();
        project.Languages["zh"] = "{\"Main.Label.Text\":\"标题\"}";
        project.Screens[0].Widgets.Add(new TextLabelWidget { Text = "标题" });

        var report = ProjectChecker.Check(project);

        Assert.True(HasMessage(report, "孤立词条"), "工程自定义词条未被引用应报孤立");
    }

    [Fact]
    public void ReferencedBadNaming_IsWarning()
    {
        var project = CreateProject();
        project.Languages["zh"] = "{\"BadKey\":\"x\"}";
        project.Screens[0].Widgets.Add(new TextLabelWidget { TextKey = "BadKey" });

        var report = ProjectChecker.Check(project);

        Assert.True(HasMessage(report, "不符合命名约定"), "被引用的单段 Key 应报命名不规范");
    }

    [Fact]
    public void BuiltInKey_IsNotReported()
    {
        var project = CreateProject();
        project.Screens[0].Widgets.Add(new TextLabelWidget { TextKey = "no_alarm" });

        var report = ProjectChecker.Check(project);

        Assert.False(HasMessage(report, "no_alarm"), "内建词条不应出现在多语言告警里");
    }

    [Fact]
    public void WellFormedCustomKey_Referenced_IsClean()
    {
        var project = CreateProject();
        project.Languages["zh"] = "{\"Main.Label.Text\":\"标题\"}";
        project.Screens[0].Widgets.Add(new TextLabelWidget { TextKey = "Main.Label.Text" });

        var report = ProjectChecker.Check(project);

        Assert.DoesNotContain(report.Items, i => i.Source == "Translations");
        Assert.DoesNotContain(report.Items, i => i.Message.Contains("Main.Label.Text", StringComparison.Ordinal));
    }
}
