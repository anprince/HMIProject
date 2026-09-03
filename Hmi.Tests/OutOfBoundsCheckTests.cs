using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

public class OutOfBoundsCheckTests
{
    private const double W = 1024;
    private const double H = 768;

    private static RectangleWidget MakeWidget(double x, double y, double w = 100, double h = 40) => new()
    {
        X = x,
        Y = y,
        Width = w,
        Height = h
    };

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 100, false)]
    [InlineData(1024, 768, true)]      // 恰好占满，右/下边等于边界，不算越界? 实际 X+W=1024 不>1024，为 false
    [InlineData(-1, 0, true)]          // 左越界
    [InlineData(0, -1, true)]          // 上越界
    [InlineData(1000, 0, true)]        // 右越界 (1000+100>1024)
    [InlineData(0, 750, true)]         // 下越界 (750+40>768)
    [InlineData(-50, -50, true)]       // 左上越界
    public void IsOutOfBounds_Detects_StrictOverflow(double x, double y, bool expected)
    {
        var widget = MakeWidget(x, y);
        Assert.Equal(expected, ProjectChecker.IsOutOfBounds(widget, W, H));
    }

    [Fact]
    public void IsOutOfBounds_EdgeExactlyOnBoundary_NotOut()
    {
        // 右边缘恰好 = 画面宽，不算越界（严格判定用 >）
        Assert.False(ProjectChecker.IsOutOfBounds(MakeWidget(924, 0, 100, 40), W, H));
        // 下边缘恰好 = 画面高
        Assert.False(ProjectChecker.IsOutOfBounds(MakeWidget(0, 728, 100, 40), W, H));
    }

    [Fact]
    public void Check_Reports_Warning_ForOutOfBoundsWidget()
    {
        var project = new Project { Name = "T" };
        var screen = new Screen { Name = "S", Width = W, Height = H };
        screen.Widgets.Add(MakeWidget(-50, 0));
        project.Screens.Add(screen);

        var report = ProjectChecker.Check(project);

        var item = report.Items.FirstOrDefault(i =>
            i.Level == CheckItem.Severity.Warning &&
            i.Source == "Screen:S/RectangleWidget");
        Assert.NotNull(item);
        Assert.Contains("超出画面边界", item.Message);
        Assert.Equal(1, report.WarningCount);
    }

    [Fact]
    public void Check_NoWarning_WhenAllWithinBounds()
    {
        var project = new Project { Name = "T" };
        var screen = new Screen { Name = "S", Width = W, Height = H };
        screen.Widgets.Add(MakeWidget(100, 100));
        project.Screens.Add(screen);

        var report = ProjectChecker.Check(project);

        Assert.DoesNotContain(report.Items, i => i.Message.Contains("超出画面边界"));
    }
}
