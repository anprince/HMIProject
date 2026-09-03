using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Studio.Views.DesignCanvas;

/// <summary>
/// 越界提示装饰器 —— 在 AdornerCanvas 上为超出画面边界的控件叠加红色半透明蒙层
/// （仅覆盖控件越出画面边界的那部分区域）。
/// 所有元素 IsHitTestVisible=false，不拦截鼠标，不影响选中/拖动/框选。
/// 判定标准与 ProjectChecker.IsOutOfBounds 保持一致（严格：任一矩形边越界即提示）。
/// </summary>
public sealed class OutOfBoundsAdorner
{
    private readonly Canvas _adornerCanvas;
    private readonly Brush _overlayFill = new SolidColorBrush(Color.FromArgb(0x40, 0xE5, 0x39, 0x35)); // 红色半透明蒙层
    private readonly Brush _overlayStroke = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));
    private readonly double _overlayStrokeThickness = 1.5;

    private readonly List<FrameworkElement> _elements = new();
    private double _screenWidth;
    private double _screenHeight;

    public OutOfBoundsAdorner(Canvas adornerCanvas)
    {
        _adornerCanvas = adornerCanvas;
    }

    /// <summary>刷新越界提示。无越界控件时自动隐藏所有已叠加元素。</summary>
    public void Refresh(double screenWidth, double screenHeight, IEnumerable<Widget> widgets)
    {
        HideAll();
        _screenWidth = screenWidth;
        _screenHeight = screenHeight;

        foreach (var w in widgets)
        {
            if (!ProjectChecker.IsOutOfBounds(w, screenWidth, screenHeight))
                continue;

            var bounds = new Rect(w.X, w.Y, w.Width, w.Height);
            var screenRect = new Rect(0, 0, screenWidth, screenHeight);

            // ① 越界部分蒙层：控件矩形 ∩ (画面外的区域)，分四边绘制
            AddOverlayForOutOfBoundsRegion(bounds, screenRect);
        }
    }

    /// <summary>隐藏并清理所有越界提示元素（从 AdornerCanvas 移除）。</summary>
    public void HideAll()
    {
        foreach (var el in _elements)
        {
            _adornerCanvas.Children.Remove(el);
        }
        _elements.Clear();
    }

    /// <summary>对控件越出画面边界的方向绘制红色半透明蒙层条带。</summary>
    private void AddOverlayForOutOfBoundsRegion(Rect bounds, Rect screen)
    {
        // 左侧越界条带
        if (bounds.Left < 0)
        {
            var h = Math.Min(bounds.Height, screen.Height);
            AddOverlay(bounds.Left, bounds.Top, -bounds.Left, h);
        }
        // 右侧越界条带
        if (bounds.Right > screen.Right)
        {
            var h = Math.Min(bounds.Height, screen.Height);
            AddOverlay(screen.Right, bounds.Top, bounds.Right - screen.Right, h);
        }
        // 上方越界条带（扣除左右越界区域，避免重叠）
        if (bounds.Top < 0)
        {
            var x = Math.Max(bounds.Left, 0);
            var right = Math.Min(bounds.Right, screen.Right);
            AddOverlay(x, bounds.Top, right - x, -bounds.Top);
        }
        // 下方越界条带
        if (bounds.Bottom > screen.Bottom)
        {
            var x = Math.Max(bounds.Left, 0);
            var right = Math.Min(bounds.Right, screen.Right);
            AddOverlay(x, screen.Bottom, right - x, bounds.Bottom - screen.Bottom);
        }
    }

    private void AddOverlay(double x, double y, double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = _overlayFill,
            Stroke = _overlayStroke,
            StrokeThickness = _overlayStrokeThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        Panel.SetZIndex(rect, 900);
        _adornerCanvas.Children.Add(rect);
        _elements.Add(rect);
    }
}
