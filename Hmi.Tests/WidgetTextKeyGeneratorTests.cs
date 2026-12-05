using System.Text.Json;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class WidgetTextKeyGeneratorTests
{
    private static Project CreateProject(params Widget[] widgets)
    {
        var project = new Project { Name = "P", DefaultLanguage = "zh" };
        var screen = new Screen { Name = "主画面" };
        foreach (var widget in widgets) screen.Widgets.Add(widget);
        project.Screens.Add(screen);
        return project;
    }

    [Fact]
    public void Scan_FindsTextWithEmptyKey()
    {
        var title = new TextLabelWidget { Name = "Title", Text = "点击验证工程" };
        var jump = new ScreenJumpWidget { Name = "GoPage2", Label = "去第二页" };
        var numeric = new NumericWidget { Name = "Speed", Unit = "mm" };
        var project = CreateProject(title, jump, numeric);

        var plan = WidgetTextKeyGenerator.Scan(project);

        Assert.Equal(3, plan.Total);
        Assert.Contains(plan.Entries, e => e.Key == "主画面.Title.Text");
        Assert.Contains(plan.Entries, e => e.Key == "主画面.GoPage2.Label");
        Assert.Contains(plan.Entries, e => e.Key == "主画面.Speed.Unit");
        Assert.Equal("点击验证工程", plan.Entries.Single(e => e.Widget == title).Text);
    }

    [Fact]
    public void Scan_SkipsEmptyExistingAtLangAndNoKeyField()
    {
        var project = CreateProject(
            new TextLabelWidget { Name = "Empty", Text = "" },
            new TextLabelWidget { Name = "Configured", Text = "旧", TextKey = "Existing.Key" },
            new TextLabelWidget { Name = "Legacy", Text = "@lang:no_alarm" },
            new LampWidget { Name = "Lamp", TagName = "Group.Tag" });

        var plan = WidgetTextKeyGenerator.Scan(project);

        Assert.Equal(0, plan.Total);
    }

    [Fact]
    public void Scan_DeduplicatesSameWidgetName()
    {
        var project = CreateProject(
            new TextLabelWidget { Name = "Same", Text = "A" },
            new TextLabelWidget { Name = "Same", Text = "B" });

        var keys = WidgetTextKeyGenerator.Scan(project).Entries.Select(e => e.Key).ToList();

        Assert.Equal(new[] { "主画面.Same.Text", "主画面.Same.Text_2" }, keys);
    }

    [Fact]
    public void Scan_WalksGroupContainerChildren()
    {
        var inner = new TextLabelWidget { Name = "Inner", Text = "内层" };
        var project = CreateProject(new GroupContainerWidget { Name = "Group", Children = { inner } });

        var plan = WidgetTextKeyGenerator.Scan(project);

        Assert.Equal("主画面.Inner.Text", Assert.Single(plan.Entries).Key);
    }

    [Fact]
    public void Apply_WritesKeyAndDefaultLanguageEntry()
    {
        var title = new TextLabelWidget { Name = "Title", Text = "点击验证工程" };
        var project = CreateProject(title);
        var plan = WidgetTextKeyGenerator.Scan(project);

        var written = WidgetTextKeyGenerator.Apply(project, plan);

        Assert.Equal(1, written);
        Assert.Equal("主画面.Title.Text", title.TextKey);
        Assert.Equal("点击验证工程", title.Text);

        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(project.Languages["zh"]);
        Assert.NotNull(zh);
        Assert.Equal("点击验证工程", zh!["主画面.Title.Text"]);
    }

    [Fact]
    public void Apply_IsIdempotent()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "点击验证工程" });
        WidgetTextKeyGenerator.Apply(project, WidgetTextKeyGenerator.Scan(project));

        Assert.Equal(0, WidgetTextKeyGenerator.Scan(project).Total);
    }

    [Fact]
    public void BuildSummary_ListsCountsAndPreview()
    {
        var project = CreateProject(
            new TextLabelWidget { Name = "Title", Text = "点击验证工程" },
            new TextLabelWidget { Name = "Sub", Text = "副标题" });

        var summary = WidgetTextKeyGenerator.BuildSummary(WidgetTextKeyGenerator.Scan(project), "zh");

        Assert.Contains("2 个词条", summary);
        Assert.Contains("主画面.Title.Text", summary);
    }

    [Fact]
    public void Scan_SkipsDefaultPlaceholderText()
    {
        var project = CreateProject(
            new TextLabelWidget { Name = "Label" },
            new ButtonWidget { Name = "Button" },
            new ScreenJumpWidget { Name = "Jump" });

        Assert.Equal(0, WidgetTextKeyGenerator.Scan(project).Total);
    }

    [Fact]
    public void Apply_CorruptDefaultLanguageTable_ThrowsWithoutOverwriting()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "标题" });
        project.Languages["zh"] = "{ not json";
        var plan = WidgetTextKeyGenerator.Scan(project);

        Assert.Throws<InvalidOperationException>(() => WidgetTextKeyGenerator.Apply(project, plan));
        Assert.Equal("{ not json", project.Languages["zh"]);
        Assert.Null(((TextLabelWidget)project.Screens[0].Widgets[0]).TextKey);
    }

    [Fact]
    public void Apply_PreservesExistingDefaultLanguageEntries()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "标题" });
        project.Languages["zh"] = "{\"Existing.Key\":\"保留\"}";
        var plan = WidgetTextKeyGenerator.Scan(project);

        WidgetTextKeyGenerator.Apply(project, plan);

        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(project.Languages["zh"]);
        Assert.Equal("保留", zh!["Existing.Key"]);
        Assert.Equal("标题", zh["主画面.Title.Text"]);
    }

    [Fact]
    public void Apply_CreatesEmptyEntriesInOtherLanguages()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "标题" });
        project.Languages["zh"] = "{}";
        project.Languages["en"] = "{\"Existing.Key\":\"Keep\"}";
        var plan = WidgetTextKeyGenerator.Scan(project);

        WidgetTextKeyGenerator.Apply(project, plan);

        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(project.Languages["zh"])!;
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(project.Languages["en"])!;

        Assert.Equal("标题", zh["主画面.Title.Text"]);        // 原文只进默认语言
        Assert.Equal("", en["主画面.Title.Text"]);            // 其它语言建空条目（待翻译）
        Assert.Equal("Keep", en["Existing.Key"]);             // 已有译文不覆盖
    }

    [Fact]
    public void Apply_CorruptOtherLanguage_IsSkippedAndPreserved()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "标题" });
        project.Languages["zh"] = "{}";
        project.Languages["en"] = "{ not json";
        var plan = WidgetTextKeyGenerator.Scan(project);

        WidgetTextKeyGenerator.Apply(project, plan);

        Assert.Equal("{ not json", project.Languages["en"]);   // 损坏的表原样保留，等待人工修复
        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(project.Languages["zh"])!;
        Assert.Equal("标题", zh["主画面.Title.Text"]);
    }

    [Fact]
    public void Apply_ZeroWrites_DoesNotTouchLanguageTable()
    {
        var project = CreateProject(new TextLabelWidget { Name = "Title", Text = "标题" });
        var widget = (TextLabelWidget)project.Screens[0].Widgets[0];

        var plan = new WidgetTextKeyPlan();
        plan.Entries.Add(new WidgetTextKeyEntry(
            widget, "主画面", "Title", "Text", "NoSuchKey", "K", "标题"));

        var written = WidgetTextKeyGenerator.Apply(project, plan);

        Assert.Equal(0, written);
        Assert.Empty(project.Languages);
    }
}
