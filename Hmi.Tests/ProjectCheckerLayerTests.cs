using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 工程静态检查中的**分层画面引用**校验：自引用 / 悬空 / 循环。
/// <para>
/// 这几类问题此前完全不被检查，而它们的表现是"设计预览看不出异常、运行端只是少了一层"——
/// 排查成本极高（要么靠肉眼比对截图，要么靠翻 Debug 输出，而现场只装运行端根本看不到）。
/// </para>
/// </summary>
public class ProjectCheckerLayerTests
{
    private static (Project Project, Screen Main, Screen Nav) Build()
    {
        var project = new Project { Name = "T" };
        var main = new Screen { Id = "main", Name = "主画面" };
        var nav = new Screen { Id = "nav", Name = "底部导航" };
        project.Screens.Add(main);
        project.Screens.Add(nav);
        project.StartScreenId = "main";
        return (project, main, nav);
    }

    [Fact]
    public void Check_SelfReference_IsError()
    {
        var (project, main, _) = Build();
        main.BottomScreenId = "main";

        var report = ProjectChecker.Check(project);

        var item = report.Items.SingleOrDefault(i => i.Source == "ScreenLayer:Bottom");
        Assert.NotNull(item);
        Assert.Equal(CheckItem.Severity.Error, item!.Level);
        Assert.Contains("指向自己", item.Message);
    }

    [Fact]
    public void Check_DanglingReference_IsError()
    {
        var (project, main, _) = Build();
        main.TopScreenId = "ghost";

        var report = ProjectChecker.Check(project);

        var item = report.Items.SingleOrDefault(i => i.Source == "ScreenLayer:Top");
        Assert.NotNull(item);
        Assert.Equal(CheckItem.Severity.Error, item!.Level);
        Assert.Contains("ghost", item.Message);
    }

    /// <summary>循环引用按 Warning 报：当前"单层合成"下不会崩，但配置意图无法解释。</summary>
    [Fact]
    public void Check_CyclicReference_IsWarning()
    {
        var (project, main, nav) = Build();
        main.BottomScreenId = "nav";
        nav.BottomScreenId = "main";

        var report = ProjectChecker.Check(project);

        var item = report.Items.FirstOrDefault(i => i.Level == CheckItem.Severity.Warning
                                                   && i.Source == "ScreenLayer:Bottom");
        Assert.NotNull(item);
        Assert.Contains("循环", item!.Message);
    }

    [Fact]
    public void Check_MiddleSelfReference_IsErrorWithMiddleSource()
    {
        var (project, main, _) = Build();
        main.MiddleScreenId = "main";

        var report = ProjectChecker.Check(project);

        var item = report.Items.SingleOrDefault(i => i.Source == "ScreenLayer:Middle");
        Assert.NotNull(item);
        Assert.Equal(CheckItem.Severity.Error, item!.Level);
        Assert.Contains("中层", item.Message);
    }

    [Fact]
    public void Check_MiddleCycle_IsWarning()
    {
        var (project, main, nav) = Build();
        main.MiddleScreenId = "nav";
        nav.MiddleScreenId = "main";

        var report = ProjectChecker.Check(project);

        var item = report.Items.FirstOrDefault(i => i.Level == CheckItem.Severity.Warning
                                                   && i.Source == "ScreenLayer:Middle");
        Assert.NotNull(item);
        Assert.Contains("循环", item!.Message);
    }

    [Fact]
    public void Check_HealthyLayering_ReportsNoLayerItems()
    {
        var (project, main, nav) = Build();
        main.BottomScreenId = "nav";

        var report = ProjectChecker.Check(project);

        Assert.DoesNotContain(report.Items, i => i.Source?.StartsWith("ScreenLayer:", StringComparison.Ordinal) == true);
    }
}
