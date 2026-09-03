using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.DesignCanvas;

/// <summary>顶点可拖拽手柄 —— 为 Polyline/Polygon/Line/Arc 绘制圆形拖拽点</summary>
public sealed class VertexHandleAdorner
{
    private readonly Canvas _adornerCanvas;
    private readonly double _handleRadius = 5;
    private readonly Brush _handleFill = new SolidColorBrush(Color.FromRgb(0xFF, 0x6D, 0x00)); // 橙色
    private readonly Brush _radiusHandleFill = new SolidColorBrush(Color.FromRgb(0x00, 0x96, 0x88)); // 青色（半径手柄）
    private readonly Brush _handleStroke = Brushes.White;
    private readonly double _handleStrokeThickness = 1.5;

    private readonly List<Ellipse> _handles = new();
    private Widget? _currentWidget;
    private bool _isVisible;

    public VertexHandleAdorner(Canvas adornerCanvas)
    {
        _adornerCanvas = adornerCanvas;
    }

    /// <summary>当前显示手柄的控件</summary>
    public Widget? CurrentWidget => _currentWidget;

    /// <summary>获取当前控件的顶点数量（Line=2, Arc=3, Polyline/Polygon=Points.Count）</summary>
    public static int GetVertexCount(Widget? w) => w switch
    {
        PolylineWidget pl => pl.Points.Count,
        PolygonWidget pg => pg.Points.Count,
        LineWidget => 2,
        ArcWidget => 3,
        _ => 0
    };

    /// <summary>是否需要显示顶点手柄</summary>
    public static bool NeedsVertexHandles(Widget? w) =>
        w is PolylineWidget or PolygonWidget or LineWidget or ArcWidget;

    /// <summary>刷新手柄（只对单个选中控件显示顶点）</summary>
    public void RefreshVertexHandles(IReadOnlyCollection<Widget> selected)
    {
        HideAll();

        if (selected.Count != 1) return;
        var widget = selected.First();
        if (!NeedsVertexHandles(widget)) return;

        var vertexCount = GetVertexCount(widget);
        if (vertexCount == 0) return;

        _currentWidget = widget;
        _isVisible = true;

        // 确保有足够数量的手柄元素
        while (_handles.Count < vertexCount)
        {
            var el = new Ellipse
            {
                Width = _handleRadius * 2,
                Height = _handleRadius * 2,
                Fill = _handleFill,
                Stroke = _handleStroke,
                StrokeThickness = _handleStrokeThickness,
                Cursor = System.Windows.Input.Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            Canvas.SetZIndex(el, 1001);
            _handles.Add(el);
            _adornerCanvas.Children.Add(el);
        }

        // 定位手柄：使用 GetVertexPoint 获取虚拟顶点局部坐标 → 旋转 → 转 canvas 世界坐标
        double widgetCx = widget.Width / 2;
        double widgetCy = widget.Height / 2;
        double rad = widget.Rotation * Math.PI / 180;
        double cosA = Math.Cos(rad);
        double sinA = Math.Sin(rad);

        for (int i = 0; i < vertexCount; i++)
        {
            var pt = DesignCanvasService.GetVertexPointStatic(widget, i);
            var handle = _handles[i];

            // 顶点局部坐标绕控件中心旋转 → 世界坐标
            double localDx = pt.X - widgetCx;
            double localDy = pt.Y - widgetCy;
            double worldX = widget.X + widgetCx + (localDx * cosA - localDy * sinA);
            double worldY = widget.Y + widgetCy + (localDx * sinA + localDy * cosA);

            double x = worldX - _handleRadius;
            double y = worldY - _handleRadius;
            Canvas.SetLeft(handle, x);
            Canvas.SetTop(handle, y);

            // Arc 的半径手柄用不同颜色区分
            handle.Fill = (widget is ArcWidget && i == 2) ? _radiusHandleFill : _handleFill;
            handle.Visibility = Visibility.Visible;
        }

        // 隐藏多余的
        for (int i = vertexCount; i < _handles.Count; i++)
            _handles[i].Visibility = Visibility.Collapsed;
    }

    /// <summary>隐藏所有顶点手柄</summary>
    public void HideAll()
    {
        _isVisible = false;
        _currentWidget = null;
        foreach (var h in _handles)
            h.Visibility = Visibility.Collapsed;
    }

    /// <summary>检测点击位置是否在某个顶点手柄上，返回顶点索引（-1 表示未命中）</summary>
    public int HitTestVertex(Point canvasPoint)
    {
        if (!_isVisible || _currentWidget == null) return -1;

        var vertexCount = GetVertexCount(_currentWidget);

        for (int i = 0; i < Math.Min(vertexCount, _handles.Count); i++)
        {
            var handle = _handles[i];
            if (handle.Visibility != Visibility.Visible) continue;
            double left = Canvas.GetLeft(handle);
            double top = Canvas.GetTop(handle);
            double size = _handleRadius * 2 + 2; // 稍微扩大检测区域
            if (canvasPoint.X >= left - 2 && canvasPoint.X <= left + size + 2 &&
                canvasPoint.Y >= top - 2 && canvasPoint.Y <= top + size + 2)
                return i;
        }
        return -1;
    }
}
