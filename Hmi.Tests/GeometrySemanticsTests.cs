using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 统一几何语义测试：顶点型图元（Line/Polyline/Polygon/Arc）的 Width/Height 严格等于顶点内容包围盒，
/// 旋转中心（= 包围盒中心）恒定，因此所有实现 IRotatable 的控件（含顶点型）均可旋转，无类型黑名单。
/// </summary>
public class GeometrySemanticsTests
{
    // ─── 旋转能力：黑名单已删除，顶点型图元一视同仁可旋转 ───

    [Fact]
    public void SupportsRotation_LineWidget_ReturnsTrue()
        => Assert.True(WidgetRotation.SupportsRotation(typeof(LineWidget)));

    [Fact]
    public void SupportsRotation_PolylineWidget_ReturnsTrue()
        => Assert.True(WidgetRotation.SupportsRotation(typeof(PolylineWidget)));

    [Fact]
    public void SupportsRotation_PolygonWidget_ReturnsTrue()
        => Assert.True(WidgetRotation.SupportsRotation(typeof(PolygonWidget)));

    [Fact]
    public void SupportsRotation_ArcWidget_ReturnsTrue()
        => Assert.True(WidgetRotation.SupportsRotation(typeof(ArcWidget)));

    [Fact]
    public void SupportsRotation_RectangleWidget_ReturnsTrue()
        => Assert.True(WidgetRotation.SupportsRotation(typeof(RectangleWidget)));

    // ─── LineWidget 默认端点非退化：起点终点不同，旋转可见 ───

    [Fact]
    public void LineWidget_DefaultEndpoints_AreDistinct()
    {
        var line = new LineWidget();
        Assert.Equal(PointD.Zero, line.StartPoint);
        Assert.NotEqual(line.StartPoint, line.EndPoint);
        // 默认对角线位于默认 100×100 包围盒内（旋转中心 = 盒中心 = 内容几何中心）
        Assert.InRange(line.EndPoint.X, 0, 100);
        Assert.InRange(line.EndPoint.Y, 0, 100);
    }

    // ─── 顶点型图元顶点默认均落在包围盒内 ───

    [Fact]
    public void PolylineWidget_DefaultVertices_AreInsideBounds()
    {
        var w = new PolylineWidget { Width = 100, Height = 100 };
        foreach (var p in w.Points)
        {
            Assert.InRange(p.X, 0, w.Width);
            Assert.InRange(p.Y, 0, w.Height);
        }
    }

    [Fact]
    public void PolygonWidget_DefaultVertices_AreInsideBounds()
    {
        var w = new PolygonWidget { Width = 100, Height = 100 };
        foreach (var p in w.Points)
        {
            Assert.InRange(p.X, 0, w.Width);
            Assert.InRange(p.Y, 0, w.Height);
        }
    }

    // ─── 旋转属性存在于基类且可写（顶点型旋转数据属性保留） ───

    [Fact]
    public void VertexWidgets_SupportWritingRotation()
    {
        foreach (Widget w in new Widget[]
        {
            new LineWidget(),
            new PolylineWidget(),
            new PolygonWidget(),
            new ArcWidget(),
        })
        {
            w.Rotation = 90;
            Assert.Equal(90, w.Rotation);
        }
    }
}
