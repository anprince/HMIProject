using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 分层画面引用解析的契约：**只认画面自身的显式引用**（<see cref="Screen.BottomScreenId"/> /
/// <see cref="Screen.MiddleScreenId"/> / <see cref="Screen.TopScreenId"/>），未配置即"没有这一层"——没有工程级兜底；
/// 以及自引用 / 悬空 / 循环三类配置错误的判定。
/// <para>
/// 这条逻辑原先散在四处（运行端 <c>ResolveLayers</c>、Studio 设计画布、离线出图、工程检查）且口径不一：
/// Studio 画布与离线出图只认 <c>Screen.BottomScreenId</c>、不认（已移除的）工程级默认底层画面，
/// 于是"设计预览 / 出图 / 运行端"三者看到的画面分层可能不一样。收敛到这里后由单测钉死。
/// </para>
/// </summary>
public class ScreenLayerResolverTests
{
    private static Screen NewScreen(string id, string name) => new() { Id = id, Name = name };

    /// <summary>工程 + 三张画面：main（主画面）、nav（底层）、other（中层/顶层候选）。</summary>
    private static (Project Project, Screen Main, Screen Nav, Screen Other) Build()
    {
        var project = new Project { Name = "T" };
        var main = NewScreen("main", "主画面");
        var nav = NewScreen("nav", "底部导航");
        var other = NewScreen("other", "IO 监控");
        project.Screens.Add(main);
        project.Screens.Add(nav);
        project.Screens.Add(other);
        return (project, main, nav, other);
    }

    [Fact]
    public void Resolve_ReturnsScreenOwnReference()
    {
        var (project, main, nav, _) = Build();
        main.BottomScreenId = "nav";

        var resolved = ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out var diag);

        Assert.Same(nav, resolved);
        Assert.Null(diag);
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenNoReferenceConfigured()
    {
        var (project, main, _, _) = Build();

        Assert.Null(ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out var diag));
        Assert.Null(diag);   // 没配引用是正常状态，不是配置错误
    }

    [Fact]
    public void Resolve_TopAndBottomAreIndependent()
    {
        var (project, main, nav, other) = Build();
        main.BottomScreenId = "nav";
        main.TopScreenId = "other";

        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out _));
        Assert.Same(other, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Top, out _));

        // 清掉顶层引用后，只有顶层消失，底层不受影响
        main.TopScreenId = null;
        Assert.Null(ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Top, out _));
        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out _));
    }

    [Fact]
    public void Resolve_MiddleIsIndependentFromBottomAndTop()
    {
        var (project, main, nav, other) = Build();
        main.BottomScreenId = "nav";
        main.MiddleScreenId = "other";
        main.TopScreenId = "nav";

        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out _));
        Assert.Same(other, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Middle, out _));
        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Top, out _));

        main.MiddleScreenId = null;
        Assert.Null(ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Middle, out _));
        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out _));
        Assert.Same(nav, ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Top, out _));
    }

    [Fact]
    public void Resolve_MiddleSelfReference_IsReportedWithMiddleLabel()
    {
        var (project, main, _, _) = Build();
        main.MiddleScreenId = "main";

        var resolved = ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Middle, out var diag);

        Assert.Null(resolved);
        Assert.NotNull(diag);
        Assert.Equal(ScreenLayerKind.Middle, diag!.Kind);
        Assert.Equal(ScreenLayerIssue.SelfReference, diag.Issue);
        Assert.Contains("中层", diag.Message);
    }

    /// <summary>自引用是配置错误：必须报诊断（否则用户以为导航条在，实际是画面自己）。</summary>
    [Fact]
    public void Resolve_SelfReference_IsReported()
    {
        var (project, main, _, _) = Build();
        main.BottomScreenId = "main";

        var resolved = ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out var diag);

        Assert.Null(resolved);
        Assert.NotNull(diag);
        Assert.Equal(ScreenLayerIssue.SelfReference, diag!.Issue);
        Assert.Equal("main", diag.ScreenId);
    }

    /// <summary>悬空引用：配了但画面不存在，报错而不是悄悄忽略（与运行端既有行为一致）。</summary>
    [Fact]
    public void Resolve_DanglingReference_IsReported()
    {
        var (project, main, _, _) = Build();
        main.BottomScreenId = "ghost";

        var resolved = ScreenLayerResolver.Resolve(project, main, ScreenLayerKind.Bottom, out var diag);

        Assert.Null(resolved);
        Assert.NotNull(diag);
        Assert.Equal(ScreenLayerIssue.Dangling, diag!.Issue);
        Assert.Equal("ghost", diag.ReferencedId);
    }

    [Fact]
    public void Resolve_NullMainScreen_ReturnsNullWithoutDiagnostic()
    {
        var (project, _, _, _) = Build();

        Assert.Null(ScreenLayerResolver.Resolve(project, null!, ScreenLayerKind.Bottom, out var diag));
        Assert.Null(diag);
    }

    // ─── 全工程体检（供 check_project 复用）───

    [Fact]
    public void Inspect_DetectsSelfReferenceAndDangling_OnAnyScreen()
    {
        var (project, main, nav, other) = Build();
        other.TopScreenId = "other";        // 自引用
        nav.BottomScreenId = "ghost";       // 悬空

        var issues = ScreenLayerResolver.Inspect(project);

        Assert.Contains(issues, i => i.Issue == ScreenLayerIssue.SelfReference && i.ScreenId == "other");
        Assert.Contains(issues, i => i.Issue == ScreenLayerIssue.Dangling && i.ScreenId == "nav");
        Assert.DoesNotContain(issues, i => i.ScreenId == "main");
    }

    [Fact]
    public void Inspect_DetectsMiddleProblems()
    {
        var (project, main, nav, _) = Build();
        main.MiddleScreenId = "ghost";
        nav.MiddleScreenId = "nav";

        var issues = ScreenLayerResolver.Inspect(project);

        Assert.Contains(issues, i => i.Kind == ScreenLayerKind.Middle
                                     && i.Issue == ScreenLayerIssue.Dangling
                                     && i.ScreenId == "main");
        Assert.Contains(issues, i => i.Kind == ScreenLayerKind.Middle
                                     && i.Issue == ScreenLayerIssue.SelfReference
                                     && i.ScreenId == "nav");
    }

    /// <summary>
    /// 循环引用（A 的底层是 B、B 的底层是 A）：渲染只合成**一层**，所以今天不会无限递归，
    /// 但这是明确的配置错误（一旦支持多层就会爆栈，且用户意图无法解释），必须被体检拦下。
    /// </summary>
    [Fact]
    public void Inspect_DetectsCycle()
    {
        var (project, main, nav, _) = Build();
        main.BottomScreenId = "nav";
        nav.BottomScreenId = "main";

        var issues = ScreenLayerResolver.Inspect(project);

        Assert.Contains(issues, i => i.Issue == ScreenLayerIssue.Cyclic);
    }

    [Fact]
    public void Inspect_DetectsMiddleCycle()
    {
        var (project, main, nav, _) = Build();
        main.MiddleScreenId = "nav";
        nav.MiddleScreenId = "main";

        var issues = ScreenLayerResolver.Inspect(project);

        Assert.Contains(issues, i => i.Kind == ScreenLayerKind.Middle
                                     && i.Issue == ScreenLayerIssue.Cyclic);
    }

    /// <summary>
    /// 只有部分画面引用公共底层（其余画面完全没有分层引用）——这是最常见的正常配置，
    /// 体检不能因为"没配引用"报任何东西，也不能把公共底层当成循环。
    /// </summary>
    [Fact]
    public void Inspect_ScreensMixedWithAndWithoutReferences_ReportsNothing()
    {
        var (project, main, nav, other) = Build();
        main.BottomScreenId = "nav";
        other.BottomScreenId = "nav";        // 多张画面共享同一个导航条画面

        Assert.Empty(ScreenLayerResolver.Inspect(project));
        Assert.Null(ScreenLayerResolver.Resolve(project, nav, ScreenLayerKind.Bottom, out var diag));
        Assert.Null(diag);                   // 导航条画面自身没引用：不是错误
    }
}
