using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// MCP「点击」工具的判定层：哪个控件能点、该派发哪种事件、目标怎么按 Id/Name 匹配。
/// <para>
/// 真实派发需要 MainWindow 实例（16 个依赖 + WPF 窗口），所以这一层必须是无副作用的纯逻辑，
/// 否则"点击工具"的正确性只能靠真机肉眼看。
/// </para>
/// </summary>
public class WidgetClickPlannerTests
{
    // ─── 手势选择 ───

    [Theory]
    [InlineData(typeof(Button))]
    [InlineData(typeof(ToggleButton))]
    [InlineData(typeof(RepeatButton))]
    public void ChooseGesture_ButtonFamily_InvokesClick(Type elementType)
        => Assert.Equal(ClickGesture.InvokeClick, WidgetClickPlanner.ChooseGesture(elementType));

    [Theory]
    [InlineData(typeof(Border))]
    [InlineData(typeof(TextBlock))]
    [InlineData(typeof(StackPanel))]
    public void ChooseGesture_NonButton_DispatchesMousePress(Type elementType)
        => Assert.Equal(ClickGesture.MousePress, WidgetClickPlanner.ChooseGesture(elementType));

    [Fact]
    public void ChooseGesture_NonVisual_ReturnsNone()
        => Assert.Equal(ClickGesture.None, WidgetClickPlanner.ChooseGesture(typeof(object)));

    // ─── 可点击判定 ───

    [Fact]
    public void IsClickable_InteractiveWidgets_AreClickable()
    {
        Assert.True(WidgetClickPlanner.IsClickable(new ButtonWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new ScreenJumpWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new PopupWindowWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new KnifeSwitchWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new ToggleSwitchWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new BitStateSetWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new RecipeCallWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new SoundPlayerWidget()));
    }

    [Fact]
    public void IsClickable_DisplayOnlyWidgets_AreNotClickable()
    {
        Assert.False(WidgetClickPlanner.IsClickable(new TextLabelWidget()));
        Assert.False(WidgetClickPlanner.IsClickable(new LampWidget()));
        Assert.False(WidgetClickPlanner.IsClickable(new RectangleWidget()));
        Assert.False(WidgetClickPlanner.IsClickable(new RealtimeTrendWidget()));
        Assert.False(WidgetClickPlanner.IsClickable(null));
    }

    [Fact]
    public void IsClickable_Numeric_RequiresAllowInput()
    {
        Assert.False(WidgetClickPlanner.IsClickable(new NumericWidget { AllowInput = false }));
        Assert.True(WidgetClickPlanner.IsClickable(new NumericWidget { AllowInput = true }));
    }

    [Fact]
    public void IsClickable_UserLogin_CurrentUserModeIsReadOnly()
    {
        Assert.False(WidgetClickPlanner.IsClickable(
            new UserLoginWidget { DisplayMode = UserLoginDisplayMode.CurrentUser }));
        Assert.True(WidgetClickPlanner.IsClickable(
            new UserLoginWidget { DisplayMode = UserLoginDisplayMode.Login }));
    }

    [Fact]
    public void IsClickable_AlarmBar_NeedsTargetScreen()
    {
        Assert.False(WidgetClickPlanner.IsClickable(new AlarmBarWidget()));
        Assert.True(WidgetClickPlanner.IsClickable(new AlarmBarWidget { TargetScreenId = "scr-alarm" }));
    }

    // ─── 目标匹配 ───

    [Fact]
    public void Match_PrefersIdOverName()
    {
        var byName = new ButtonWidget { Id = "w1", Name = "启动" };
        var byId = new ButtonWidget { Id = "启动", Name = "另一个" };

        var matched = WidgetClickPlanner.Match(new Widget[] { byName, byId }, "启动");

        Assert.Single(matched);
        Assert.Same(byId, matched[0]);
    }

    [Fact]
    public void Match_NameIsCaseInsensitive()
    {
        var button = new ButtonWidget { Id = "w2", Name = "StartBtn" };

        var matched = WidgetClickPlanner.Match(new Widget[] { button }, "startbtn");

        Assert.Single(matched);
        Assert.Same(button, matched[0]);
    }

    [Fact]
    public void Match_DuplicateNames_ReturnAllCandidates()
    {
        var a = new ButtonWidget { Id = "a", Name = "确认" };
        var b = new ButtonWidget { Id = "b", Name = "确认" };

        var matched = WidgetClickPlanner.Match(new Widget[] { a, b }, "确认");

        Assert.Equal(2, matched.Count);   // 调用方据此报错并列出候选，避免点错
    }

    [Fact]
    public void Match_UnknownOrBlankKey_ReturnsEmpty()
    {
        var widgets = new Widget[] { new ButtonWidget { Id = "a", Name = "确认" } };

        Assert.Empty(WidgetClickPlanner.Match(widgets, "不存在"));
        Assert.Empty(WidgetClickPlanner.Match(widgets, "  "));
        Assert.Empty(WidgetClickPlanner.Match(null, "确认"));
    }
}
