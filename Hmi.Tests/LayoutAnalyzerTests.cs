using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class LayoutAnalyzerTests
{
    [Fact]
    public void Analyze_OutOfBoundsWidget_ReportsWarning()
    {
        var screen = new Screen { Name = "S", Width = 100, Height = 100 };
        screen.Widgets.Add(new RectangleWidget { Name = "大框", X = 80, Y = 80, Width = 50, Height = 50 });

        var issues = LayoutAnalyzer.Analyze(screen);

        Assert.Contains(issues, i => i.Kind == "out-of-bounds" && i.WidgetName == "大框");
    }

    [Fact]
    public void Analyze_ZeroSizeWidget_ReportsError()
    {
        var screen = new Screen { Name = "S", Width = 100, Height = 100 };
        screen.Widgets.Add(new RectangleWidget { Name = "零尺寸", X = 10, Y = 10, Width = 0, Height = 20 });

        var issues = LayoutAnalyzer.Analyze(screen);

        Assert.Contains(issues, i => i.Kind == "zero-size" && i.Severity == "error");
    }

    [Fact]
    public void Analyze_NegativePosition_ReportsError()
    {
        var screen = new Screen { Name = "S", Width = 100, Height = 100 };
        screen.Widgets.Add(new RectangleWidget { Name = "越界左上", X = -5, Y = 10, Width = 20, Height = 20 });

        var issues = LayoutAnalyzer.Analyze(screen);

        Assert.Contains(issues, i => i.Kind == "negative-position" && i.WidgetName == "越界左上");
    }

    [Fact]
    public void Analyze_SameZIndexOverlap_ReportsInfoWithCounterpart()
    {
        var screen = new Screen { Name = "S", Width = 200, Height = 200 };
        var a = new RectangleWidget { Name = "A", X = 0, Y = 0, Width = 100, Height = 100, ZIndex = 0 };
        var b = new RectangleWidget { Name = "B", X = 50, Y = 50, Width = 100, Height = 100, ZIndex = 0 };
        screen.Widgets.Add(a);
        screen.Widgets.Add(b);

        var issue = Assert.Single(LayoutAnalyzer.Analyze(screen), i => i.Kind == "overlap");

        Assert.Equal("A", issue.WidgetName);
        Assert.Equal(b.Id, issue.OtherWidgetId);
    }

    [Fact]
    public void Analyze_DifferentZIndexOverlap_NotReported()
    {
        var screen = new Screen { Name = "S", Width = 200, Height = 200 };
        screen.Widgets.Add(new RectangleWidget { Name = "背景", X = 0, Y = 0, Width = 200, Height = 200, ZIndex = 0 });
        screen.Widgets.Add(new RectangleWidget { Name = "前景", X = 50, Y = 50, Width = 100, Height = 100, ZIndex = 1 });

        var issues = LayoutAnalyzer.Analyze(screen);

        Assert.DoesNotContain(issues, i => i.Kind == "overlap");
    }

    [Fact]
    public void Analyze_AdjacentWidgets_NotReportedAsOverlap()
    {
        var screen = new Screen { Name = "S", Width = 200, Height = 200 };
        screen.Widgets.Add(new RectangleWidget { Name = "左", X = 0, Y = 0, Width = 50, Height = 50, ZIndex = 0 });
        screen.Widgets.Add(new RectangleWidget { Name = "右", X = 50, Y = 0, Width = 50, Height = 50, ZIndex = 0 });

        var issues = LayoutAnalyzer.Analyze(screen);

        Assert.DoesNotContain(issues, i => i.Kind == "overlap");   // 边缘相触不算重叠
    }

    [Fact]
    public void Analyze_CleanScreen_ReportsNothing()
    {
        var screen = new Screen { Name = "S", Width = 200, Height = 200 };
        screen.Widgets.Add(new RectangleWidget { Name = "OK", X = 10, Y = 10, Width = 50, Height = 50 });

        Assert.Empty(LayoutAnalyzer.Analyze(screen));
    }
}
