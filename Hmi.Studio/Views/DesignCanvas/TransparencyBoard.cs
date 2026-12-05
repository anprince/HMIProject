using System.Windows;
using System.Windows.Media;

namespace Hmi.Studio.Views.DesignCanvas;

/// <summary>
/// 透明底色的棋盘格笔刷：设计画布垫底与「窗口设置」的颜色预览共用，
/// 用来表达"这一层没有底色"，避免和浅色背景混淆。
/// </summary>
/// <remarks>笔刷在静态构造时 Freeze：设计画布的刷新可能发生在非 UI 线程的布局过程里，冻结后才能安全共享。</remarks>
internal static class TransparencyBoard
{
    public static readonly Brush Brush = Create();

    private static Brush Create()
    {
        var light = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        var dark = new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xE2));

        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        drawing.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        drawing.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));

        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }
}
