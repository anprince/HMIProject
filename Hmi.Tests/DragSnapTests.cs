using System.Windows;
using Hmi.Studio.Services;

namespace Hmi.Tests;

/// <summary>
/// 设计画布拖动阈值与吸附数学测试。
/// <para>
/// 回归背景：Agent 生成的工程用任意像素坐标（如 x=93、y=116、x=24、y=216），而吸附网格是 10px。
/// 旧实现只要左键按下后收到任何 <c>MouseMove</c>（包括捕获引起的零位移事件、1~2px 抖动）就
/// 把控件坐标吸附到网格点，导致"点一下控件再取消选择，控件位置就变了"。
/// 这里锁定不变式：位移不足 <see cref="CanvasDragMath.DragThreshold"/> 一律返回 null（几何不动）。
/// </para>
/// </summary>
public class DragSnapTests
{
    // 越南螺丝机工程里的真实坐标（非整十）
    private static readonly Point LampStart = new(93, 116);
    private static readonly Point LoginStart = new(104, 216);

    [Fact]
    public void ResolveDragPosition_NoMovement_ReturnsNull_GeometryUntouched()
    {
        Assert.Null(CanvasDragMath.ResolveDragPosition(
            LampStart, new Vector(0, 0), bypassSnap: false, snapEnabled: true, gridSize: 10));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 2)]
    [InlineData(-2, 1)]
    [InlineData(1, -2)]
    public void ResolveDragPosition_JitterBelowThreshold_ReturnsNull(double dx, double dy)
    {
        Assert.Null(CanvasDragMath.ResolveDragPosition(
            LampStart, new Vector(dx, dy), bypassSnap: false, snapEnabled: true, gridSize: 10));
    }

    [Fact]
    public void ResolveDragPosition_RealDrag_SnapsAbsolutePositionToGrid()
    {
        var p = CanvasDragMath.ResolveDragPosition(
            LampStart, new Vector(4, 0), bypassSnap: false, snapEnabled: true, gridSize: 10);

        Assert.NotNull(p);
        Assert.Equal(100, p!.Value.X);   // 93 + 4 = 97 → 吸附到 100
        Assert.Equal(120, p.Value.Y);    // 116 → 吸附到 120
    }

    [Fact]
    public void ResolveDragPosition_AltBypass_KeepsRawCoordinates()
    {
        var p = CanvasDragMath.ResolveDragPosition(
            LoginStart, new Vector(4, 0), bypassSnap: true, snapEnabled: true, gridSize: 10);

        Assert.NotNull(p);
        Assert.Equal(108, p!.Value.X);
        Assert.Equal(216, p.Value.Y);
    }

    [Theory]
    [InlineData(false, 10)]   // 吸附开关关闭
    [InlineData(true, 0)]     // 网格大小非法（视为关闭）
    public void ResolveDragPosition_SnapUnavailable_KeepsRawCoordinates(bool snapEnabled, double gridSize)
    {
        var p = CanvasDragMath.ResolveDragPosition(
            LoginStart, new Vector(4, 3), bypassSnap: false, snapEnabled: snapEnabled, gridSize: gridSize);

        Assert.NotNull(p);
        Assert.Equal(108, p!.Value.X);
        Assert.Equal(219, p.Value.Y);
    }

    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(0, -3, true)]
    [InlineData(2.9, 0, false)]
    [InlineData(0, 2.9, false)]
    public void ExceedsThreshold_UsesDragThreshold(double dx, double dy, bool expected)
    {
        Assert.Equal(expected, CanvasDragMath.ExceedsThreshold(new Vector(dx, dy)));
        Assert.Equal(expected, CanvasDragMath.ExceedsThreshold(new Point(0, 0), new Point(dx, dy)));
    }
}
