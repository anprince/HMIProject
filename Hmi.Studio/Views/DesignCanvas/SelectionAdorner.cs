using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.Views.DesignCanvas;

/// <summary>选择手柄类型</summary>
public enum HandleType
{
    TopLeft, TopCenter, TopRight,
    MiddleLeft, MiddleRight,
    BottomLeft, BottomCenter, BottomRight,
    Rotate
}

/// <summary>选择手柄渲染器——在画布上叠加显示 8 个缩放手柄 + 1 个旋转手柄</summary>
public sealed class SelectionAdorner
{
    private readonly Canvas _adornerCanvas;
    private readonly double _handleSize = 8;
    private readonly Brush _handleFill = Brushes.White;
    private readonly Brush _handleStroke = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3));
    private readonly double _handleStrokeThickness = 1.5;

    private readonly Dictionary<HandleType, Rectangle> _resizeHandles = new();
    private Ellipse? _rotateHandle;
    private Line? _rotateLine;
    private TextBlock? _angleLabel;
    private Path? _rotationArc;  // 旋转拖拽时的弧线指示（从起始角到当前角）

    private Rect _bounds;
    private bool _isVisible;
    private bool _showRotateHandle;

    public SelectionAdorner(Canvas adornerCanvas)
    {
        _adornerCanvas = adornerCanvas;
        CreateHandles();
    }

    /// <summary>获取当前包围盒</summary>
    public Rect Bounds => _bounds;

    private void CreateHandles()
    {
        // 8 个缩放手柄
        foreach (var type in new[]
                 {
                     HandleType.TopLeft, HandleType.TopCenter, HandleType.TopRight,
                     HandleType.MiddleLeft, HandleType.MiddleRight,
                     HandleType.BottomLeft, HandleType.BottomCenter, HandleType.BottomRight
                 })
        {
            var rect = new Rectangle
            {
                Width = _handleSize,
                Height = _handleSize,
                Fill = _handleFill,
                Stroke = _handleStroke,
                StrokeThickness = _handleStrokeThickness,
                Cursor = GetCursor(type),
                Visibility = Visibility.Collapsed,
                Tag = type
            };
            Canvas.SetZIndex(rect, 1000);
            _resizeHandles[type] = rect;
            _adornerCanvas.Children.Add(rect);
        }

        // 旋转手柄（圆形 + 连线）
        _rotateLine = new Line
        {
            Stroke = _handleStroke,
            StrokeThickness = 1,
            Visibility = Visibility.Collapsed
        };
        Canvas.SetZIndex(_rotateLine, 1000);
        _adornerCanvas.Children.Add(_rotateLine);

        _rotateHandle = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3)),
            Stroke = Brushes.White,
            StrokeThickness = 1,
            Cursor = Cursors.Cross,
            Visibility = Visibility.Collapsed,
            Tag = HandleType.Rotate
        };
        Canvas.SetZIndex(_rotateHandle, 1000);
        _adornerCanvas.Children.Add(_rotateHandle);

        // 旋转角度提示标签（拖拽旋转时显示，如 "45°"）
        _angleLabel = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x21, 0x21, 0x21)),
            Padding = new Thickness(5, 2, 5, 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Canvas.SetZIndex(_angleLabel, 1001);
        _adornerCanvas.Children.Add(_angleLabel);

        // 旋转弧线指示（拖拽旋转时显示：从起始角度到当前角度的一段弧，直观显示旋转量/方向）
        _rotationArc = new Path
        {
            Stroke = _handleStroke,
            StrokeThickness = 1.5,
            StrokeDashArray = new System.Windows.Media.DoubleCollection { 4, 2 },
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        Canvas.SetZIndex(_rotationArc, 1000);
        _adornerCanvas.Children.Add(_rotationArc);
    }

    /// <summary>根据选中控件集合刷新手柄位置</summary>
    public void RefreshHandles(IReadOnlyCollection<Widget> selected)
    {
        if (selected.Count == 0)
        {
            HideAll();
            return;
        }

        _bounds = CalculateBounds(selected);
        _isVisible = true;

        // 仅当所有选中控件都可旋转时才显示旋转手柄（混合选择时不显示，避免旋转语义不明）
        _showRotateHandle = selected.All(WidgetRotation.SupportsRotation);

        double cx = _bounds.Left + _bounds.Width / 2;
        double cy = _bounds.Top + _bounds.Height / 2;
        double half = _handleSize / 2;

        // 定位 8 个缩放手柄
        PositionHandle(HandleType.TopLeft, _bounds.Left - half, _bounds.Top - half);
        PositionHandle(HandleType.TopCenter, cx - half, _bounds.Top - half);
        PositionHandle(HandleType.TopRight, _bounds.Right - half, _bounds.Top - half);
        PositionHandle(HandleType.MiddleLeft, _bounds.Left - half, cy - half);
        PositionHandle(HandleType.MiddleRight, _bounds.Right - half, cy - half);
        PositionHandle(HandleType.BottomLeft, _bounds.Left - half, _bounds.Bottom - half);
        PositionHandle(HandleType.BottomCenter, cx - half, _bounds.Bottom - half);
        PositionHandle(HandleType.BottomRight, _bounds.Right - half, _bounds.Bottom - half);

        // 旋转手柄（上方 25px）—— 仅可旋转控件显示
        if (_showRotateHandle)
        {
            double rotY = _bounds.Top - 25;
            Canvas.SetLeft(_rotateHandle!, cx - 5);
            Canvas.SetTop(_rotateHandle!, rotY);
            _rotateHandle!.Visibility = Visibility.Visible;

            _rotateLine!.X1 = cx;
            _rotateLine!.Y1 = rotY + 5;
            _rotateLine!.X2 = cx;
            _rotateLine!.Y2 = _bounds.Top;
            _rotateLine!.Visibility = Visibility.Visible;
        }
        else
        {
            _rotateHandle!.Visibility = Visibility.Collapsed;
            _rotateLine!.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>隐藏所有手柄</summary>
    public void HideAll()
    {
        _isVisible = false;
        foreach (var handle in _resizeHandles.Values)
            handle.Visibility = Visibility.Collapsed;
        if (_rotateHandle != null) _rotateHandle.Visibility = Visibility.Collapsed;
        if (_rotateLine != null) _rotateLine.Visibility = Visibility.Collapsed;
        if (_angleLabel != null) _angleLabel.Visibility = Visibility.Collapsed;
        if (_rotationArc != null) _rotationArc.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// 更新旋转角度提示标签（位置跟随旋转手柄，显示当前角度）。
    /// 同时在包围盒内绘制一段从起始角到当前角的弧线，直观显示旋转量/方向。
    /// </summary>
    /// <param name="angleDegrees">当前角度（°），约定 0°=正上方，顺时针为正</param>
    /// <param name="startAngleDegrees">拖拽起始角度（°），同一约定</param>
    /// <param name="canvasCenter">旋转中心（控件包围盒中心，画布坐标）</param>
    public void UpdateAngleLabel(double angleDegrees, double startAngleDegrees, Point canvasCenter)
    {
        if (_angleLabel == null || !_showRotateHandle) return;

        double normalized = ((angleDegrees % 360) + 360) % 360;
        _angleLabel.Text = $"{normalized:0}°";
        _angleLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double labelW = _angleLabel.DesiredSize.Width;
        double labelH = _angleLabel.DesiredSize.Height;

        // 显示在旋转手柄上方，水平居中于控件中心，避免遮挡选中包围盒
        Canvas.SetLeft(_angleLabel, canvasCenter.X - labelW / 2);
        Canvas.SetTop(_angleLabel, _bounds.Top - 42);
        _angleLabel.Visibility = Visibility.Visible;

        // 绘制旋转弧线（起始角 → 当前角）
        UpdateRotationArc(angleDegrees, startAngleDegrees, canvasCenter);
    }

    /// <summary>绘制旋转弧线指示（角度约定：0°=正上方，顺时针为正，与 HandleRotate 一致）</summary>
    private void UpdateRotationArc(double angleDegrees, double startAngleDegrees, Point center)
    {
        if (_rotationArc == null) return;

        double sweep = angleDegrees - startAngleDegrees;
        // 无旋转量时隐藏弧线
        if (Math.Abs(sweep) < 0.5)
        {
            _rotationArc.Visibility = Visibility.Collapsed;
            return;
        }

        // 半径取包围盒对角线一半的 0.45，略小于包围盒内接区域，保证可见
        double diag = Math.Sqrt(_bounds.Width * _bounds.Width + _bounds.Height * _bounds.Height);
        double r = Math.Max(diag * 0.45, 18);

        var start = PointOnCircle(center, r, startAngleDegrees);
        var end = PointOnCircle(center, r, angleDegrees);

        // 角度增大（顺时针旋转）用 Clockwise 扫向；减小（逆时针）用 Counterclockwise
        var direction = sweep > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
        bool isLarge = Math.Abs(sweep) > 180;

        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, isLarge, direction, true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(fig);
        _rotationArc.Data = geometry;
        _rotationArc.Visibility = Visibility.Visible;
    }

    /// <summary>计算以 center 为圆心、半径 r、角度为 angleDeg（0°=正上方，顺时针为正）的圆周点</summary>
    private static Point PointOnCircle(Point center, double r, double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180;
        return new Point(center.X + r * Math.Sin(rad), center.Y - r * Math.Cos(rad));
    }

    /// <summary>隐藏角度提示标签</summary>
    public void HideAngleLabel()
    {
        if (_angleLabel != null) _angleLabel.Visibility = Visibility.Collapsed;
        if (_rotationArc != null) _rotationArc.Visibility = Visibility.Collapsed;
    }

    /// <summary>检测点击位置是否在手柄上，返回手柄类型</summary>
    public HandleType? HitTestHandle(Point canvasPoint)
    {
        if (!_isVisible) return null;

        foreach (var (type, rect) in _resizeHandles)
        {
            double left = Canvas.GetLeft(rect);
            double top = Canvas.GetTop(rect);
            if (canvasPoint.X >= left && canvasPoint.X <= left + _handleSize &&
                canvasPoint.Y >= top && canvasPoint.Y <= top + _handleSize)
                return type;
        }

        if (_rotateHandle?.Visibility == Visibility.Visible)
        {
            double rl = Canvas.GetLeft(_rotateHandle);
            double rt = Canvas.GetTop(_rotateHandle);
            if (canvasPoint.X >= rl && canvasPoint.X <= rl + 10 &&
                canvasPoint.Y >= rt && canvasPoint.Y <= rt + 10)
                return HandleType.Rotate;
        }

        return null;
    }

    /// <summary>计算选中控件的包围盒（含旋转后的视觉边界）</summary>
    private static Rect CalculateBounds(IReadOnlyCollection<Widget> widgets)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        foreach (var w in widgets)
        {
            var (rx, ry, rw, rh) = GetRotatedBounds(w.X, w.Y, w.Width, w.Height, w.Rotation);
            if (rx < minX) minX = rx;
            if (ry < minY) minY = ry;
            if (rx + rw > maxX) maxX = rx + rw;
            if (ry + rh > maxY) maxY = ry + rh;
        }

        double width = Math.Max(0, maxX - minX);
        double height = Math.Max(0, maxY - minY);
        return new Rect(minX, minY, width, height);
    }

    /// <summary>计算旋转控件的轴对齐包围盒（AABB）</summary>
    public static (double x, double y, double w, double h) GetRotatedBounds(
        double x, double y, double width, double height, double rotation)
    {
        double cx = x + width / 2;
        double cy = y + height / 2;
        double halfW = width / 2;
        double halfH = height / 2;

        if (Math.Abs(rotation) < 0.001)
            return (x, y, width, height);

        double rad = rotation * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(rad));
        double sin = Math.Abs(Math.Sin(rad));
        double halfAabbW = halfW * cos + halfH * sin;
        double halfAabbH = halfW * sin + halfH * cos;

        return (cx - halfAabbW, cy - halfAabbH, halfAabbW * 2, halfAabbH * 2);
    }

    private void PositionHandle(HandleType type, double x, double y)
    {
        if (_resizeHandles.TryGetValue(type, out var rect))
        {
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            rect.Visibility = Visibility.Visible;
        }
    }

    private static Cursor GetCursor(HandleType type) => type switch
    {
        HandleType.TopLeft => Cursors.SizeNWSE,
        HandleType.BottomRight => Cursors.SizeNWSE,
        HandleType.TopRight => Cursors.SizeNESW,
        HandleType.BottomLeft => Cursors.SizeNESW,
        HandleType.TopCenter => Cursors.SizeNS,
        HandleType.BottomCenter => Cursors.SizeNS,
        HandleType.MiddleLeft => Cursors.SizeWE,
        HandleType.MiddleRight => Cursors.SizeWE,
        _ => Cursors.Arrow
    };
}
