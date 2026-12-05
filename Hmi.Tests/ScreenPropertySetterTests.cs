using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// <c>update_screen</c> 的底层能力：画面属性校验与写入。
/// </summary>
/// <remarks>
/// 守住三条容易错的契约：① 校验失败时**一个字段都不写**（否则 agent 会留下半改状态，用户看不出哪半是新的）；
/// ② 分层引用复用 <c>ScreenLayerResolver</c> 口径——自引用/悬空拒绝、成环只警告（与 check_project 分级一致）；
/// ③ 引用可用 Id / 名称 / 编号指定，且能用哨兵值清除。
/// Studio 侧的撤销接线在 WinExe 里，由联机实测覆盖（与 <c>AutomationWidgetEditTests</c> 同一约定）。
/// </summary>
public class ScreenPropertySetterTests
{
    private static (Project Project, Screen Main, Screen Nav) Build()
    {
        var project = new Project { Name = "T" };
        var main = new Screen { Id = "main", Name = "主画面", ScreenNumber = 1 };
        var nav = new Screen { Id = "nav", Name = "底部导航", ScreenNumber = 2, Width = 1024, Height = 200 };
        project.Screens.Add(main);
        project.Screens.Add(nav);
        project.StartScreenId = "main";
        return (project, main, nav);
    }

    private static bool Apply(Project project, Screen screen, ScreenUpdate update,
        out string? error, out IReadOnlyList<string> warnings)
        => ScreenPropertySetter.TryApply(project, screen, update, out error, out warnings);

    // ─── 分层引用 ───

    [Fact]
    public void TryApply_ReferenceByName_StoresScreenId()
    {
        var (project, main, nav) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate { BottomScreenId = "底部导航" }, out var error, out var warnings));

        Assert.Null(error);
        Assert.Equal(nav.Id, main.BottomScreenId);   // 落库的是 Id，不是调用方传的名字
        Assert.Empty(warnings);
    }

    [Fact]
    public void TryApply_MiddleReference_ResolvesAndClearsIndependently()
    {
        var (project, main, nav) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate { MiddleScreenId = "底部导航" },
            out var error, out _));
        Assert.Null(error);
        Assert.Equal(nav.Id, main.MiddleScreenId);
        Assert.Null(main.BottomScreenId);
        Assert.Null(main.TopScreenId);

        Assert.True(Apply(project, main, new ScreenUpdate { MiddleScreenId = "none" },
            out error, out _));
        Assert.Null(error);
        Assert.Null(main.MiddleScreenId);
    }

    [Fact]
    public void TryApply_MiddleSelfReference_Rejected()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { MiddleScreenId = "主画面" },
            out var error, out _));
        Assert.Contains("中层", error);
        Assert.Null(main.MiddleScreenId);
    }

    [Theory]
    [InlineData("nav")]   // Id
    [InlineData("2")]     // 编号
    [InlineData("底部导航")] // 名称
    public void TryApply_ReferenceResolvesByIdNameOrNumber(string key)
    {
        var (project, main, nav) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate { TopScreenId = key }, out _, out _));

        Assert.Equal(nav.Id, main.TopScreenId);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("NONE")]
    [InlineData("无")]
    [InlineData("")]
    public void TryApply_ClearSentinel_RemovesReference(string sentinel)
    {
        var (project, main, _) = Build();
        main.BottomScreenId = "nav";

        Assert.True(Apply(project, main, new ScreenUpdate { BottomScreenId = sentinel }, out var error, out _));

        Assert.Null(error);
        Assert.Null(main.BottomScreenId);
    }

    [Fact]
    public void TryApply_SelfReference_Rejected()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { BottomScreenId = "主画面" }, out var error, out _));

        Assert.Contains("自己", error);
        Assert.Null(main.BottomScreenId);           // 拒绝时不落值
    }

    [Fact]
    public void TryApply_UnknownReference_RejectedWithAvailableScreens()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { TopScreenId = "不存在的画面" }, out var error, out _));

        // 错误信息必须带上可用画面清单，agent 才能自我纠正
        Assert.Contains("可用画面", error);
        Assert.Contains("主画面", error);
    }

    [Fact]
    public void TryApply_Cycle_AcceptedWithWarning()
    {
        var (project, main, nav) = Build();
        nav.BottomScreenId = "main";   // nav 已经垫在 main 之下

        // 再把 main 的底层设为 nav → 成环
        Assert.True(Apply(project, main, new ScreenUpdate { BottomScreenId = "底部导航" }, out var error, out var warnings));

        Assert.Null(error);
        Assert.Equal(nav.Id, main.BottomScreenId);   // 与 check_project 一致：循环是警告而非错误
        Assert.Contains(warnings, w => w.Contains("循环"));
    }

    // ─── 名称与尺寸 ───

    [Fact]
    public void TryApply_DuplicateName_Rejected()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { Name = "底部导航" }, out var error, out _));

        Assert.Contains("已被其他画面占用", error);
        Assert.Equal("主画面", main.Name);
    }

    [Fact]
    public void TryApply_NameIsTrimmed()
    {
        var (project, main, _) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate { Name = "  主监控  " }, out _, out _));

        Assert.Equal("主监控", main.Name);
    }

    [Fact]
    public void TryApply_EmptyName_Rejected()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { Name = "   " }, out var error, out _));

        Assert.Contains("不能为空", error);
        Assert.Equal("主画面", main.Name);
    }

    /// <summary>原子性：一个字段非法时，同一次调用里合法的字段也不能落值。</summary>
    [Fact]
    public void TryApply_InvalidSize_RejectsWholeUpdate()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main,
            new ScreenUpdate { Name = "新名字", Height = 0 }, out var error, out _));

        Assert.Contains("高度", error);
        Assert.Equal("主画面", main.Name);     // 名称也没被改
        Assert.Equal(768, main.Height);
    }

    [Fact]
    public void TryApply_ShrinkScreen_WarnsOutOfBoundsWidgets()
    {
        var (project, main, _) = Build();
        main.Widgets.Add(new TextLabelWidget { Name = "右侧标签", X = 900, Y = 10, Width = 100, Height = 20 });

        Assert.True(Apply(project, main, new ScreenUpdate { Width = 500 }, out var error, out var warnings));

        Assert.Null(error);
        Assert.Equal(500, main.Width);         // 警告不阻断：尺寸照改
        Assert.Contains(warnings, w => w.Contains("超出画面边界"));
    }

    // ─── 遮罩 ───

    [Fact]
    public void TryApply_OverlaySettings_Applied()
    {
        var (project, main, _) = Build();

        Assert.True(Apply(project, main,
            new ScreenUpdate { ShowOverlay = true, OverlayColor = "#8033CCFF" }, out _, out _));

        Assert.True(main.ShowOverlay);
        Assert.Equal((byte)0x80, main.OverlayColor!.Value.A);
        Assert.Equal((byte)0x33, main.OverlayColor.Value.R);
    }

    [Fact]
    public void TryApply_EmptyOverlayColor_Clears()
    {
        var (project, main, _) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate { OverlayColor = "  " }, out _, out _));

        Assert.Null(main.OverlayColor);
    }

    [Fact]
    public void TryApply_InvalidOverlayColor_Rejected()
    {
        var (project, main, _) = Build();

        Assert.False(Apply(project, main, new ScreenUpdate { OverlayColor = "蓝色" }, out var error, out _));

        Assert.Contains("遮罩颜色", error);
    }

    // ─── 契约 ───

    [Fact]
    public void TryApply_NoFields_IsNoOp()
    {
        var (project, main, _) = Build();

        Assert.True(Apply(project, main, new ScreenUpdate(), out var error, out var warnings));

        Assert.Null(error);
        Assert.Empty(warnings);
        Assert.Equal("主画面", main.Name);
        Assert.Equal(1024, main.Width);
    }

    /// <summary>
    /// <see cref="ScreenPropertySetter.EditableProperties"/> 是 Studio 侧撤销快照的依据：
    /// 它必须与 <see cref="ScreenUpdate"/> 的字段一一对应，否则新字段会"改了但撤不回去"。
    /// </summary>
    [Fact]
    public void EditableProperties_MatchScreenUpdateFields()
    {
        var screenProps = typeof(Screen).GetProperties().Select(p => p.Name).ToHashSet();
        var updateProps = typeof(ScreenUpdate).GetProperties().Select(p => p.Name).ToHashSet();

        Assert.NotEmpty(ScreenPropertySetter.EditableProperties);
        Assert.Equal(ScreenPropertySetter.EditableProperties.Count, updateProps.Count);

        foreach (var name in ScreenPropertySetter.EditableProperties)
        {
            Assert.Contains(name, screenProps);   // Screen 上确实有这个可写属性
            Assert.Contains(name, updateProps);   // ScreenUpdate 上有对应字段
        }
    }
}
