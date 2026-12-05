using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.ViewModels;
using Hmi.Studio.ViewModels.Commands;
using Hmi.Studio.Views.DesignCanvas;

namespace Hmi.Studio.Services;

/// <summary>设计画布交互服务实现 —— 管理拖拽、框选、手柄缩放旋转、顶点编辑、几何变换</summary>
public class DesignCanvasService : IDesignCanvasService
{
    private Panel? _designCanvas;
    private Canvas? _adornerCanvas;
    private MainWindowViewModel? _vm;
    private SelectionAdorner? _adorner;
    private VertexHandleAdorner? _vertexAdorner;
    private TableGridLineAdorner? _tableGridLineAdorner;
    private OutOfBoundsAdorner? _outOfBoundsAdorner;

    // ─── 拖动状态 ───
    private Widget? _dragWidget;
    private bool _isDragging;
    private Point _dragStart;
    private Point _widgetStartPos;
    private bool _dragStarted;   // 位移已越过 CanvasDragMath.DragThreshold（纯点击不算拖动）

    // ─── 多选拖动状态 ───
    private bool _isMultiDragging;
    private Dictionary<Widget, Point>? _multiDragStartPositions;
    private bool _multiDragCommitted;
    private bool _multiDragStarted;

    // ─── 框选状态 ───
    private bool _isRubberBanding;
    private Point _rubberBandStart;
    private Rectangle? _rubberBandRect;

    // ─── 手柄调整状态 ───
    private bool _isHandleDragging;
    private HandleType? _handleDragType;
    private Dictionary<Widget, Rect>? _handleDragStartWidgets;
    private Dictionary<Widget, double>? _handleDragStartRotations; // 旋转手柄拖拽前的原始旋转角度
    private double _handleDragStartAngle; // 旋转手柄拖拽起始角度
    private Rect _handleDragStartBounds;
    private Point _handleDragStartPoint;  // 手柄按下点（拖动阈值判定基准）
    private bool _handleDragStarted;

    // ─── 顶点拖拽状态 ───
    private bool _isVertexDragging;
    private Widget? _vertexDragWidget;
    private int _vertexDragIndex = -1;
    private PointD _vertexDragStartPt;
    private Point _vertexDragStartScreen; // 顶点手柄按下点（画布坐标，拖动阈值判定基准）
    private bool _vertexDragStarted;

    // ─── 表格网格线拖拽状态 ───
    private bool _isGridLineDragging;
    private TableWidget? _gridLineDragWidget;
    private bool _gridLineIsColumn;
    private int _gridLineDragIndex;
    private List<double>? _gridLineDragOldColWidths;
    private List<double>? _gridLineDragOldRowHeights;
    private double _gridLineDragOldHeaderHeight;
    private Point _gridLineDragStartPoint; // 分隔线按下点（拖动阈值判定基准）
    private bool _gridLineDragStarted;

    public void Attach(Panel designCanvas, Canvas adornerCanvas, MainWindowViewModel viewModel)
    {
        _designCanvas = designCanvas;
        _adornerCanvas = adornerCanvas;
        _vm = viewModel;

        _adorner = new SelectionAdorner(adornerCanvas);
        _vertexAdorner = new VertexHandleAdorner(adornerCanvas);
        _tableGridLineAdorner = new TableGridLineAdorner(adornerCanvas);
        _outOfBoundsAdorner = new OutOfBoundsAdorner(adornerCanvas);

        // 监听选中变化以刷新手柄
        _vm.SelectedWidgets.CollectionChanged += (_, _) =>
        {
            if (_adorner == null) return;
            var list = _vm.SelectedWidgets.ToList();
            if (list.Count > 0)
            {
                _adorner.RefreshHandles(list);
                _vertexAdorner?.RefreshVertexHandles(list);
                _tableGridLineAdorner?.RefreshGridLineHandles(list);
            }
            else
            {
                _adorner.HideAll();
                _vertexAdorner?.HideAll();
                _tableGridLineAdorner?.HideAll();
            }
        };
    }

    public void Detach()
    {
        _adorner?.HideAll();
        _vertexAdorner?.HideAll();
        _tableGridLineAdorner?.HideAll();
        _outOfBoundsAdorner?.HideAll();
        _designCanvas = null;
        _adornerCanvas = null;
        _vm = null;
        _adorner = null;
        _vertexAdorner = null;
        _tableGridLineAdorner = null;
        _outOfBoundsAdorner = null;
    }

    // ═══════════════════════════════════════════
    //  键盘操作
    // ═══════════════════════════════════════════

    public void NudgeSelected(double dx, double dy)
    {
        if (_vm == null || _vm.SelectedWidgets.Count == 0) return;
        foreach (var w in _vm.SelectedWidgets.Where(w => !w.Locked))
        {
            w.X += dx;
            w.Y += dy;
        }
        _vm.MarkDirty();
        _vm.RefreshCanvas();
        _vm.Log($"微移 ({dx:+0;-0;0}, {dy:+0;-0;0})");
    }

    public void ResetZoom()
    {
        if (_vm == null) return;
        _vm.ZoomLevel = 1.0;
        _vm.Log("缩放重置为 100%");
    }

    // ═══════════════════════════════════════════
    //  拖放（工具箱 → 画布）
    // ═══════════════════════════════════════════

    public WidgetSchema? TryGetDropSchema(DragEventArgs e)
    {
        if (_vm == null) return null;
        if (e.Data.GetData("WidgetType") is string typeName
            && _vm.FindSchemaByFullName(typeName) is WidgetSchema schema)
            return schema;
        return null;
    }

    // ═══════════════════════════════════════════
    //  画布鼠标事件
    // ═══════════════════════════════════════════

    public void HandleMouseDown(Point pt, ModifierKeys modifiers)
    {
        if (_vm == null || _designCanvas == null || _adorner == null) return;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;

        // 1) 检查顶点手柄（优先级最高）
        if (_vertexAdorner is { } vertexAdorner)
        {
            var vi = vertexAdorner.HitTestVertex(pt);
            if (vi >= 0 && vertexAdorner.CurrentWidget is { Locked: false } vertexWidget)
            {
                _isVertexDragging = true;
                _vertexDragWidget = vertexWidget;
                _vertexDragIndex = vi;
                _vertexDragStartScreen = pt;
                _vertexDragStarted = false;
                // 保存当前顶点位置以便 Undo
                _vertexDragStartPt = GetVertexPoint(_vertexDragWidget, vi);
                _designCanvas.CaptureMouse();
                return;
            }
        }

        // 2) 检查表格网格线手柄（单选 TableWidget 时）
        if (_tableGridLineAdorner != null)
        {
            var gridHit = _tableGridLineAdorner.HitTestGridLine(pt);
            if (gridHit.HasValue && _tableGridLineAdorner.CurrentWidget is TableWidget tw
                && !tw.Locked)
            {
                _isGridLineDragging = true;
                _gridLineDragWidget = tw;
                _gridLineIsColumn = gridHit.Value.isColumn;
                _gridLineDragIndex = gridHit.Value.separatorIndex;
                _gridLineDragStartPoint = pt;
                _gridLineDragStarted = false;

                // 将所有行列转换为显式像素值，并保存旧值用于 Undo
                var (oldCol, oldRow) = _tableGridLineAdorner.ConvertAllToPixelValues();
                _gridLineDragOldColWidths = oldCol;
                _gridLineDragOldRowHeights = oldRow;
                _gridLineDragOldHeaderHeight = tw.HeaderHeight;

                _designCanvas.CaptureMouse();
                return;
            }
        }

        // 3) 检查缩放手柄
        var handleType = _adorner.HitTestHandle(pt);
        if (handleType != null)
        {
            _isHandleDragging = true;
            _handleDragType = handleType;
            _handleDragStartBounds = _adorner.Bounds;
            _handleDragStartPoint = pt;
            _handleDragStarted = false;
            _handleDragStartWidgets = _vm.SelectedWidgets
                .Where(w => !w.Locked)
                .ToDictionary(w => w, w => new Rect(w.X, w.Y, w.Width, w.Height));
            _handleDragStartRotations = _vm.SelectedWidgets
                .Where(w => !w.Locked)
                .ToDictionary(w => w, w => w.Rotation);
            _handleDragStartAngle = handleType == HandleType.Rotate
                ? Math.Atan2(pt.Y - (_handleDragStartBounds.Top + _handleDragStartBounds.Height / 2),
                             pt.X - (_handleDragStartBounds.Left + _handleDragStartBounds.Width / 2)) * 180 / Math.PI + 90
                : 0;
            _multiDragCommitted = false;
            _designCanvas.CaptureMouse();
            return;
        }

        // 3) 检查控件点击
        var hit = _vm.HitTest(pt.X, pt.Y);
        if (hit != null)
        {
            if (ctrl)
            {
                _vm.ToggleSelect(hit);
            }
            else if (_vm.SelectedWidgets.Contains(hit))
            {
                _isMultiDragging = true;
                _dragStart = pt;
                _multiDragStartPositions = _vm.SelectedWidgets
                    .Where(w => !w.Locked)
                    .ToDictionary(w => w, w => new Point(w.X, w.Y));
                _multiDragCommitted = false;
                _multiDragStarted = false;
                _designCanvas.CaptureMouse();
            }
            else
            {
                _vm.SelectWidget(hit);
                if (hit.Locked)
                {
                    // 锁定控件不允许拖动，但仍然可以被选中
                    return;
                }
                _dragWidget = hit;
                _isDragging = true;
                _dragStart = pt;
                _widgetStartPos = new Point(hit.X, hit.Y);
                _dragStarted = false;
                _designCanvas.CaptureMouse();
            }
            return;
        }

        // 4) 空白区：开始框选
        _vm.SelectWidget(null);
        _isRubberBanding = true;
        _rubberBandStart = pt;

        if (_adornerCanvas != null)
        {
            _rubberBandRect = new Rectangle
            {
                Stroke = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3)),
                StrokeThickness = 1,
                Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x21, 0x96, 0xF3)),
                StrokeDashArray = new DoubleCollection { 4, 2 },
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_rubberBandRect, 999);
            _adornerCanvas.Children.Add(_rubberBandRect);
        }

        _designCanvas.CaptureMouse();
    }

    public void HandleMouseMove(Point pt, ModifierKeys modifiers, bool leftPressed)
    {
        if (_vm == null) return;
        var altDown = (modifiers & ModifierKeys.Alt) != 0;

        // ─── 顶点拖拽 ───
        if (_isVertexDragging && _vertexDragWidget != null && _vertexDragIndex >= 0)
        {
            // 纯点击（含 1~2px 抖动、捕获后的零位移事件）不得改动顶点几何
            if (!_vertexDragStarted)
            {
                if (!CanvasDragMath.ExceedsThreshold(_vertexDragStartScreen, pt)) return;
                _vertexDragStarted = true;
            }

            // 世界坐标 → 控件局部坐标（先逆旋转变换，再在局部坐标系中 Snap）
            double wCx = _vertexDragWidget.Width / 2;
            double wCy = _vertexDragWidget.Height / 2;
            double worldCenterX = _vertexDragWidget.X + wCx;
            double worldCenterY = _vertexDragWidget.Y + wCy;
            double rawDx = pt.X - worldCenterX;
            double rawDy = pt.Y - worldCenterY;
            double rad = _vertexDragWidget.Rotation * Math.PI / 180;
            double cosA = Math.Cos(rad), sinA = Math.Sin(rad);
            // 先逆旋转到局部坐标，再 Snap（局部坐标系中的像素对齐才有意义）
            double unSnappedLocalDx = rawDx * cosA + rawDy * sinA;
            double unSnappedLocalDy = -rawDx * sinA + rawDy * cosA;
            double localDx = altDown ? unSnappedLocalDx : _vm.SnapValue(unSnappedLocalDx);
            double localDy = altDown ? unSnappedLocalDy : _vm.SnapValue(unSnappedLocalDy);
            var localPt = new PointD(wCx + localDx, wCy + localDy);
            // 统一几何语义：顶点恒约束在 [0,Width]×[0,Height] 内，
            // 使包围盒中心（= 旋转中心）恒定，杜绝"拖动跳跃"。
            SetVertexPoint(_vertexDragWidget, _vertexDragIndex, ClampToBounds(_vertexDragWidget, localPt));
            RefreshVertexHandles();
            return;
        }

        // ─── 表格网格线拖拽 ───
        if (_isGridLineDragging && _gridLineDragWidget != null)
        {
            // 纯点击不得改动行列尺寸
            if (!_gridLineDragStarted)
            {
                if (!CanvasDragMath.ExceedsThreshold(_gridLineDragStartPoint, pt)) return;
                _gridLineDragStarted = true;
            }
            if (_gridLineIsColumn && _gridLineDragIndex >= 0)
            {
                // 计算当前分隔线世界坐标（从 ColumnWidths 累积）
                double sepLocalX = 0;
                for (int c = 0; c <= _gridLineDragIndex; c++)
                    sepLocalX += _gridLineDragWidget.ColumnWidths[c];

                double delta = pt.X - (_gridLineDragWidget.X + sepLocalX);
                if (Math.Abs(delta) > 1)
                {
                    double leftW = _gridLineDragWidget.ColumnWidths[_gridLineDragIndex] + delta;
                    double rightW = _gridLineDragWidget.ColumnWidths[_gridLineDragIndex + 1] - delta;
                    if (leftW >= 10 && rightW >= 10)
                    {
                        _gridLineDragWidget.ColumnWidths[_gridLineDragIndex] = leftW;
                        _gridLineDragWidget.ColumnWidths[_gridLineDragIndex + 1] = rightW;
                    }
                }
            }
            else if (!_gridLineIsColumn && _gridLineDragIndex >= 0)
            {
                // 计算分隔线在本地坐标系的 Y 偏移
                double sepLocalY = 0;
                if (_gridLineDragWidget.ShowHeader)
                {
                    // 表头高度 + 数据行高度（分隔线索引 k：前面有 k 行数据行，因为第 0 个分隔线在表头下方）
                    sepLocalY = _gridLineDragWidget.HeaderHeight;
                    for (int r = 0; r < _gridLineDragIndex; r++)
                        sepLocalY += _gridLineDragWidget.RowHeights[r];
                }
                else
                {
                    for (int r = 0; r <= _gridLineDragIndex; r++)
                        sepLocalY += _gridLineDragWidget.RowHeights[r];
                }

                double delta = pt.Y - (_gridLineDragWidget.Y + sepLocalY);
                if (Math.Abs(delta) > 1)
                {
                    if (_gridLineDragWidget.ShowHeader && _gridLineDragIndex == 0)
                    {
                        // 第一个分隔线：表头 vs 数据行 1
                        double aboveH = _gridLineDragWidget.HeaderHeight + delta;
                        double belowH = _gridLineDragWidget.RowHeights[0] - delta;
                        if (aboveH >= 10 && belowH >= 10)
                        {
                            _gridLineDragWidget.HeaderHeight = aboveH;
                            _gridLineDragWidget.RowHeights[0] = belowH;
                        }
                    }
                    else if (_gridLineDragWidget.ShowHeader)
                    {
                        // 数据行之间的分隔线：RowHeights 索引需要 -1（RowHeights[0] = 第1个数据行）
                        int dataIdx = _gridLineDragIndex - 1;
                        double aboveH = _gridLineDragWidget.RowHeights[dataIdx] + delta;
                        double belowH = _gridLineDragWidget.RowHeights[dataIdx + 1] - delta;
                        if (aboveH >= 10 && belowH >= 10)
                        {
                            _gridLineDragWidget.RowHeights[dataIdx] = aboveH;
                            _gridLineDragWidget.RowHeights[dataIdx + 1] = belowH;
                        }
                    }
                    else
                    {
                        double aboveH = _gridLineDragWidget.RowHeights[_gridLineDragIndex] + delta;
                        double belowH = _gridLineDragWidget.RowHeights[_gridLineDragIndex + 1] - delta;
                        if (aboveH >= 10 && belowH >= 10)
                        {
                            _gridLineDragWidget.RowHeights[_gridLineDragIndex] = aboveH;
                            _gridLineDragWidget.RowHeights[_gridLineDragIndex + 1] = belowH;
                        }
                    }
                }
            }

            _vm.MarkDirty();
            RefreshCanvas();
            return;
        }

        // ─── 手柄拖拽 ───
        if (_isHandleDragging && _handleDragType != null && _handleDragStartWidgets != null)
        {
            // 纯点击手柄（含捕获后的零位移事件）不得改动尺寸/角度
            if (!_handleDragStarted)
            {
                if (!CanvasDragMath.ExceedsThreshold(_handleDragStartPoint, pt)) return;
                _handleDragStarted = true;
            }
            HandleDragMove(pt, altDown);
            return;
        }

        // ─── 多控件拖动 ───
        if (_isMultiDragging && _multiDragStartPositions != null && leftPressed)
        {
            if (!_multiDragStarted)
            {
                if (!CanvasDragMath.ExceedsThreshold(_dragStart, pt)) return;
                _multiDragStarted = true;
            }

            double rawDx = pt.X - _dragStart.X;
            double rawDy = pt.Y - _dragStart.Y;

            foreach (var (w, startPos) in _multiDragStartPositions)
            {
                var moved = CanvasDragMath.ResolveDragPosition(
                    startPos, new Vector(rawDx, rawDy), altDown, _vm.SnapToGrid, _vm.GridSize);
                if (moved == null) continue;
                w.X = moved.Value.X;
                w.Y = moved.Value.Y;
            }

            RefreshCanvasLazy();
            _multiDragCommitted = true;
            return;
        }

        // ─── 单控件拖动 ───
        if (_isDragging && _dragWidget != null && leftPressed)
        {
            if (!_dragStarted)
            {
                if (!CanvasDragMath.ExceedsThreshold(_dragStart, pt)) return;
                _dragStarted = true;
            }

            var moved = CanvasDragMath.ResolveDragPosition(
                _widgetStartPos, new Vector(pt.X - _dragStart.X, pt.Y - _dragStart.Y),
                altDown, _vm.SnapToGrid, _vm.GridSize);
            if (moved == null) return;

            _dragWidget.X = moved.Value.X;
            _dragWidget.Y = moved.Value.Y;
            RefreshCanvasLazy();
            return;
        }

        // ─── 框选 ───
        if (_isRubberBanding && _rubberBandRect != null && leftPressed)
        {
            double x = Math.Min(pt.X, _rubberBandStart.X);
            double y = Math.Min(pt.Y, _rubberBandStart.Y);
            double w = Math.Abs(pt.X - _rubberBandStart.X);
            double h = Math.Abs(pt.Y - _rubberBandStart.Y);

            Canvas.SetLeft(_rubberBandRect, x);
            Canvas.SetTop(_rubberBandRect, y);
            _rubberBandRect.Width = w;
            _rubberBandRect.Height = h;
        }
    }

    public void HandleMouseUp(Point pt)
    {
        if (_vm == null) return;

        // ─── 顶点拖拽结束 ───
        if (_isVertexDragging && _vertexDragWidget != null && _vertexDragIndex >= 0)
        {
            // 没越过拖动阈值 = 只是点了顶点手柄，几何一动不动（也不写撤销栈、不重绘）
            if (_vertexDragStarted)
            {
                var newPt = GetVertexPoint(_vertexDragWidget, _vertexDragIndex);
                if (Math.Abs(newPt.X - _vertexDragStartPt.X) > 0.5 || Math.Abs(newPt.Y - _vertexDragStartPt.Y) > 0.5)
                {
                    _vm.UndoRedo.Execute(new MoveVertexCommand(
                        _vertexDragWidget, _vertexDragIndex, _vertexDragStartPt, newPt));
                }
                // 顶点拖拽后自动扩展包围盒，确保超出边界的顶点仍然可见
                AutoExpandWidgetBounds(_vertexDragWidget);
                RefreshCanvas();
            }
            _isVertexDragging = false;
            _vertexDragWidget = null;
            _vertexDragIndex = -1;
            _vertexDragStarted = false;
            _designCanvas?.ReleaseMouseCapture();
            return;
        }

        // ─── 表格网格线拖拽结束 ───
        if (_isGridLineDragging && _gridLineDragWidget != null
            && _gridLineDragOldColWidths != null && _gridLineDragOldRowHeights != null)
        {
            var tw = _gridLineDragWidget;
            var newColWidths = new List<double>(tw.ColumnWidths);
            var newRowHeights = new List<double>(tw.RowHeights);
            double newHeaderHeight = tw.HeaderHeight;

            bool changed = _gridLineDragStarted
                        && (!newColWidths.SequenceEqual(_gridLineDragOldColWidths)
                            || !newRowHeights.SequenceEqual(_gridLineDragOldRowHeights)
                            || Math.Abs(newHeaderHeight - _gridLineDragOldHeaderHeight) > 0.5);

            if (changed)
            {
                var colProp = typeof(TableWidget).GetProperty(nameof(TableWidget.ColumnWidths))!;
                var rowProp = typeof(TableWidget).GetProperty(nameof(TableWidget.RowHeights))!;
                var headerHProp = typeof(TableWidget).GetProperty(nameof(TableWidget.HeaderHeight))!;
                var cmds = new List<IUndoableCommand>
                {
                    new PropertyChangeCommand<List<double>>(tw, colProp, _gridLineDragOldColWidths, newColWidths),
                    new PropertyChangeCommand<List<double>>(tw, rowProp, _gridLineDragOldRowHeights, newRowHeights),
                    new PropertyChangeCommand<double>(tw, headerHProp, _gridLineDragOldHeaderHeight, newHeaderHeight),
                };
                _vm.UndoRedo.Execute(new GroupUndoCommand("调整表格行列尺寸", cmds.ToArray()));
            }

            _isGridLineDragging = false;
            _gridLineDragWidget = null;
            _gridLineDragOldColWidths = null;
            _gridLineDragOldRowHeights = null;
            _gridLineDragOldHeaderHeight = 0;
            _gridLineDragStarted = false;
            _designCanvas?.ReleaseMouseCapture();
            if (changed) RefreshCanvas();
            return;
        }

        // ─── 手柄拖拽结束 ───
        if (_isHandleDragging && _handleDragStartWidgets != null)
        {
            // 只按下手柄没拖动 → 不提交、不重绘
            if (_handleDragStarted) CommitHandleDrag();
            _isHandleDragging = false;
            _handleDragStarted = false;
            _handleDragType = null;
            _handleDragStartWidgets = null;
            _handleDragStartRotations = null;
            _adorner?.HideAngleLabel();
            _designCanvas?.ReleaseMouseCapture();
            return;
        }

        // ─── 多控件拖动结束 ───
        if (_isMultiDragging && _multiDragStartPositions != null)
        {
            if (_multiDragStarted && _multiDragCommitted)
            {
                var cmds = new List<IUndoableCommand>();
                foreach (var (w, startPos) in _multiDragStartPositions)
                {
                    if (Math.Abs(w.X - startPos.X) > 0.5 || Math.Abs(w.Y - startPos.Y) > 0.5)
                        cmds.Add(new MoveWidgetCommand(w, startPos.X, startPos.Y, w.X, w.Y));
                }
                if (cmds.Count > 0)
                    _vm.UndoRedo.Execute(new GroupUndoCommand($"移动 {cmds.Count} 个控件", cmds.ToArray()));
            }
            _isMultiDragging = false;
            _multiDragStartPositions = null;
            _multiDragCommitted = false;
            _designCanvas?.ReleaseMouseCapture();
            if (_multiDragStarted) RefreshCanvas();
            _multiDragStarted = false;
            return;
        }

        // ─── 单控件拖动结束 ───
        if (_isDragging && _dragWidget != null)
        {
            if (_dragStarted
                && (Math.Abs(_dragWidget.X - _widgetStartPos.X) > 0.5
                    || Math.Abs(_dragWidget.Y - _widgetStartPos.Y) > 0.5))
                _vm.MoveWidget(_dragWidget, _widgetStartPos.X, _widgetStartPos.Y, _dragWidget.X, _dragWidget.Y);
            _isDragging = false;
            _dragWidget = null;
            _designCanvas?.ReleaseMouseCapture();
            if (_dragStarted) RefreshCanvas();
            _dragStarted = false;
            return;
        }

        // ─── 框选结束 ───
        if (_isRubberBanding)
        {
            if (_rubberBandRect != null && _adornerCanvas != null)
                _adornerCanvas.Children.Remove(_rubberBandRect);
            _rubberBandRect = null;

            double x = Math.Min(pt.X, _rubberBandStart.X);
            double y = Math.Min(pt.Y, _rubberBandStart.Y);
            double w = Math.Abs(pt.X - _rubberBandStart.X);
            double h = Math.Abs(pt.Y - _rubberBandStart.Y);

            if (w > 3 && h > 3)
                _vm.SelectWidgetsInRect(new Rect(x, y, w, h));

            _isRubberBanding = false;
            _designCanvas?.ReleaseMouseCapture();
        }
    }

    // ═══════════════════════════════════════════
    //  缩放
    // ═══════════════════════════════════════════

    public void HandleMouseWheel(double delta, Point mousePos, ScrollViewer scroller)
    {
        if (_vm == null) return;

        double zoomDelta = delta > 0 ? 0.05 : -0.05;
        double newZoom = Math.Clamp(_vm.ZoomLevel + zoomDelta,
            MainWindowViewModel.MinZoom, MainWindowViewModel.MaxZoom);

        double oldZoom = _vm.ZoomLevel;
        _vm.ZoomLevel = newZoom;

        if (Math.Abs(newZoom - oldZoom) > 0.001)
        {
            double ratio = newZoom / oldZoom;
            scroller.ScrollToHorizontalOffset(
                scroller.HorizontalOffset * ratio + mousePos.X * (ratio - 1));
            scroller.ScrollToVerticalOffset(
                scroller.VerticalOffset * ratio + mousePos.Y * (ratio - 1));
        }

        _vm.Log($"缩放: {newZoom:P0}");
    }

    // ═══════════════════════════════════════════
    //  画布刷新
    // ═══════════════════════════════════════════

    public void RefreshCanvas()
    {
        if (_vm == null || _designCanvas == null || _adornerCanvas == null) return;

        var screen = _vm.CurrentScreen;
        _designCanvas.Width = screen.Width;
        _designCanvas.Height = screen.Height;
        _adornerCanvas.Width = screen.Width;
        _adornerCanvas.Height = screen.Height;

        _designCanvas.Children.Clear();

        // ── 主画面底色：棋盘格（表示透明）+ 底色矩形，与运行端同序（底色永远最下） ──
        RenderScreenBackground(screen);

        // ── 底层/中层窗口：半透明锁样式显示，不可选中/拖动/编辑 ──
        RenderLockedLayerWidgets(ScreenLayerKind.Bottom, -2);
        RenderLockedLayerWidgets(ScreenLayerKind.Middle, -1);

        // ── 当前编辑画面 ──
        var fe = _vm.Renderer.Render(_vm.CurrentScreen, true);
        if (fe is Canvas c)
        {
            var children = c.Children.Cast<UIElement>().ToArray();
            c.Children.Clear();
            foreach (var child in children)
                _designCanvas.Children.Add(child);
        }

        // ── 顶层窗口：叠在当前画面之上，同样按锁定层处理 ──
        RenderTopScreenOverlay();
        RenderLockedLayerWidgets(ScreenLayerKind.Top, 2);

        // 导航条"当前页高亮"：设计器里按正在编辑的画面标注（与运行端 / 离线出图同语义）。
        // 必须放在顶层之后：导航条可能就在顶层/中层，提前刷新会漏掉它。
        ScreenRenderer.RefreshJumpHighlights(_designCanvas, screen.Id);

        var list = _vm.SelectedWidgets.ToList();
        if (list.Count > 0)
        {
            _adorner?.RefreshHandles(list);
            _vertexAdorner?.RefreshVertexHandles(list);
            _tableGridLineAdorner?.RefreshGridLineHandles(list);
        }
        else
        {
            _adorner?.HideAll();
            _vertexAdorner?.HideAll();
            _tableGridLineAdorner?.HideAll();
        }

        RefreshOutOfBounds(screen);
    }

    /// <summary>
    /// 设计画布垫底：棋盘格（表示"没有底色"）+ 当前画面底色矩形。
    /// Z 序与运行端一致——底色永远最下，底层/中层/顶层画面都压在它上面；
    /// 底色带 alpha 时会透出棋盘格，透明度一眼可见。
    /// </summary>
    private void RenderScreenBackground(Screen screen)
    {
        if (_designCanvas == null) return;

        var board = new Rectangle
        {
            Width = screen.Width,
            Height = screen.Height,
            Fill = TransparencyBoard.Brush,
            IsHitTestVisible = false
        };
        Panel.SetZIndex(board, -4);
        _designCanvas.Children.Add(board);

        if (screen.BackgroundColor is not { } bg) return;

        var background = new Rectangle
        {
            Width = screen.Width,
            Height = screen.Height,
            Fill = new SolidColorBrush(Color.FromArgb(bg.A, bg.R, bg.G, bg.B)),
            IsHitTestVisible = false
        };
        Panel.SetZIndex(background, -3);
        _designCanvas.Children.Add(background);
    }

    /// <summary>刷新越界提示（视觉蒙层 + 警告角标）</summary>
    private void RefreshOutOfBounds(Screen screen)
    {
        if (_outOfBoundsAdorner == null) return;
        _outOfBoundsAdorner.Refresh(screen.Width, screen.Height, screen.Widgets);
    }

    /// <summary>渲染顶层窗口的遮罩（若顶层配置了 ShowOverlay）</summary>
    private void RenderTopScreenOverlay()
    {
        if (_vm == null || _designCanvas == null || _vm.Project == null) return;

        var top = ScreenLayerResolver.Resolve(_vm.Project, _vm.CurrentScreen, ScreenLayerKind.Top, out var issue);
        if (issue != null) _vm.Log($"分层画面：{issue.Message}");
        if (top == null || !top.ShowOverlay) return;

        var overlay = new Rectangle
        {
            Width = _vm.CurrentScreen.Width,
            Height = _vm.CurrentScreen.Height,
            Fill = new SolidColorBrush(ToMediaColor(top.OverlayColor ?? new ColorArgb(128, 0, 0, 0))),
            IsHitTestVisible = false
        };
        Panel.SetZIndex(overlay, 1);
        _designCanvas.Children.Add(overlay);
    }

    /// <summary>
    /// 渲染一个锁定层（底层/中层/顶层）到设计画布：
    /// 半透明、不可命中、显式 Z 序；Bottom/Middle 在当前画面之下，Top 在其上。
    /// </summary>
    private void RenderLockedLayerWidgets(ScreenLayerKind kind, int zIndex)
    {
        if (_vm == null || _designCanvas == null || _vm.Project == null) return;

        var layerScreen = ScreenLayerResolver.Resolve(_vm.Project, _vm.CurrentScreen, kind, out var issue);
        if (issue != null) _vm.Log($"分层画面：{issue.Message}");
        if (layerScreen == null) return;

        // 1) 背景色：按锁定层半透明显示
        if (layerScreen.BackgroundColor.HasValue)
        {
            var bg = new Rectangle
            {
                Width = layerScreen.Width,
                Height = layerScreen.Height,
                Fill = new SolidColorBrush(new Color
                {
                    A = (byte)(layerScreen.BackgroundColor.Value.A * ScreenRenderer.DesignDimmedOpacity),
                    R = layerScreen.BackgroundColor.Value.R,
                    G = layerScreen.BackgroundColor.Value.G,
                    B = layerScreen.BackgroundColor.Value.B
                }),
                IsHitTestVisible = false
            };
            Panel.SetZIndex(bg, zIndex);
            _designCanvas.Children.Add(bg);
        }

        // 2) 控件：半透明 + 穿透鼠标事件 + 按层位设 Z 序
        var layerFe = _vm.Renderer.Render(layerScreen, true);
        if (layerFe is not Canvas layerCanvas) return;

        var children = layerCanvas.Children.Cast<UIElement>().ToArray();
        layerCanvas.Children.Clear();
        foreach (var child in children)
        {
            if (child is FrameworkElement childFe)
            {
                childFe.Opacity *= ScreenRenderer.DesignDimmedOpacity;
                childFe.IsHitTestVisible = false;
                Panel.SetZIndex(childFe, zIndex);
            }
            _designCanvas.Children.Add(child);
        }
    }

    private static Color ToMediaColor(ColorArgb color) => Color.FromArgb(color.A, color.R, color.G, color.B);

    public void RefreshCanvasLazy()
    {
        if (_vm == null) return;
        var list = _vm.SelectedWidgets.ToList();
        if (list.Count > 0)
        {
            _adorner?.RefreshHandles(list);
            _vertexAdorner?.RefreshVertexHandles(list);
            _tableGridLineAdorner?.RefreshGridLineHandles(list);
        }
        else
        {
            _adorner?.HideAll();
            _vertexAdorner?.HideAll();
            _tableGridLineAdorner?.HideAll();
        }

        // 越界提示随拖动/缩放实时刷新
        var screen = _vm.CurrentScreen;
        if (screen != null)
            RefreshOutOfBounds(screen);
    }

    // ═══════════════════════════════════════════
    //  手柄拖拽与几何变换（私有）
    // ═══════════════════════════════════════════

    private void HandleDragMove(Point pt, bool altDown)
    {
        if (_handleDragStartWidgets == null || _handleDragType == null) return;

        switch (_handleDragType.Value)
        {
            case HandleType.TopLeft:
                ScaleWidgetsFromTopLeft(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Left, pt.Y - _handleDragStartBounds.Top, altDown);
                break;
            case HandleType.TopRight:
                ScaleWidgetsFromTopRight(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Right, pt.Y - _handleDragStartBounds.Top, altDown);
                break;
            case HandleType.BottomLeft:
                ScaleWidgetsFromBottomLeft(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Left, pt.Y - _handleDragStartBounds.Bottom, altDown);
                break;
            case HandleType.BottomRight:
                ScaleWidgetsFromBottomRight(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Right, pt.Y - _handleDragStartBounds.Bottom, altDown);
                break;
            case HandleType.TopCenter:
                ScaleWidgetsFromTop(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.Y - _handleDragStartBounds.Top, altDown);
                break;
            case HandleType.BottomCenter:
                ScaleWidgetsFromBottom(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.Y - _handleDragStartBounds.Bottom, altDown);
                break;
            case HandleType.MiddleLeft:
                ScaleWidgetsFromLeft(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Left, altDown);
                break;
            case HandleType.MiddleRight:
                ScaleWidgetsFromRight(_handleDragStartWidgets, _handleDragStartBounds,
                    pt.X - _handleDragStartBounds.Right, altDown);
                break;
            case HandleType.Rotate:
                HandleRotate(pt);
                break;
        }

        RefreshCanvasLazy();
    }

    private void HandleRotate(Point pt)
    {
        if (_handleDragStartWidgets == null || _handleDragStartRotations == null) return;
        double cx = _handleDragStartBounds.Left + _handleDragStartBounds.Width / 2;
        double cy = _handleDragStartBounds.Top + _handleDragStartBounds.Height / 2;
        double currentAngle = Math.Atan2(pt.Y - cy, pt.X - cx) * 180 / Math.PI + 90;
        double deltaAngle = currentAngle - _handleDragStartAngle;
        // 仅旋转可旋转控件（顶点型图元无旋转能力，保持 Rotation=0）
        foreach (var (w, _) in _handleDragStartWidgets)
        {
            if (!WidgetRotation.SupportsRotation(w)) continue;
            double origRotation = _handleDragStartRotations[w];
            w.Rotation = (origRotation + deltaAngle) % 360;
        }
        // 实时更新角度提示标签（跟随手柄，显示当前角度）+ 旋转弧线指示（起始角 → 当前角）
        if (_handleDragStartRotations.Count > 0)
        {
            double centerAngle = ((_handleDragStartRotations.Values.First() + deltaAngle) % 360 + 360) % 360;
            _adorner?.UpdateAngleLabel(centerAngle, _handleDragStartAngle, new Point(cx, cy));
        }
    }

    private void CommitHandleDrag()
    {
        if (_vm == null || _handleDragStartWidgets == null) return;

        var cmds = new List<IUndoableCommand>();
        foreach (var (w, orig) in _handleDragStartWidgets)
        {
            if (Math.Abs(w.X - orig.X) > 0.5 || Math.Abs(w.Y - orig.Y) > 0.5
                || Math.Abs(w.Width - orig.Width) > 0.5 || Math.Abs(w.Height - orig.Height) > 0.5)
            {
                cmds.Add(new MoveWidgetCommand(w, orig.X, orig.Y, w.X, w.Y));
                cmds.Add(new ResizeWidgetCommand(w, orig.Width, orig.Height, w.Width, w.Height));
            }

            // 旋转变更
            if (_handleDragStartRotations != null && _handleDragStartRotations.TryGetValue(w, out var origRot)
                && Math.Abs(w.Rotation - origRot) > 0.01)
            {
                cmds.Add(new RotateWidgetCommand(w, origRot, w.Rotation));
            }
        }
        if (cmds.Count > 0)
            _vm.UndoRedo.Execute(new GroupUndoCommand(
                $"调整 {_handleDragStartWidgets.Count} 个控件", cmds.ToArray()));
        RefreshCanvas();
    }

    // ═══════════════════════════════════════════
    //  缩放变换辅助方法
    // ═══════════════════════════════════════════

    private static void ScaleWidgetsFromTopLeft(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, double dy, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width - dx, bounds.Width);
        double scaleY = SafeDivide(bounds.Height - dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relX = vx - bounds.X;
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + dx + relX * scaleX;
            double relY = vy - bounds.Y;
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + dy + relY * scaleY;

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX; w.Y = newVY;
                w.Width = newVW; w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(new Rect(newVX, newVY, newVW, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromTopRight(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, double dy, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width + dx, bounds.Width);
        double scaleY = SafeDivide(bounds.Height - dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relRX = (vx + vw) - (bounds.X + bounds.Width);
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + bounds.Width + dx - (newVW + relRX * scaleX);
            double relY = vy - bounds.Y;
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + dy + relY * scaleY;

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX; w.Y = newVY;
                w.Width = newVW; w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(new Rect(newVX, newVY, newVW, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromBottomLeft(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, double dy, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width - dx, bounds.Width);
        double scaleY = SafeDivide(bounds.Height + dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relX = vx - bounds.X;
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + dx + relX * scaleX;
            double relBY = (vy + vh) - (bounds.Y + bounds.Height);
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + bounds.Height + dy - (newVH + relBY * scaleY);

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX; w.Y = newVY;
                w.Width = newVW; w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(new Rect(newVX, newVY, newVW, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromBottomRight(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, double dy, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width + dx, bounds.Width);
        double scaleY = SafeDivide(bounds.Height + dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relRX = (vx + vw) - (bounds.X + bounds.Width);
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + bounds.Width + dx - (newVW + relRX * scaleX);
            double relBY = (vy + vh) - (bounds.Y + bounds.Height);
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + bounds.Height + dy - (newVH + relBY * scaleY);

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX; w.Y = newVY;
                w.Width = newVW; w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(new Rect(newVX, newVY, newVW, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromTop(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dy, bool raw)
    {
        double scaleY = SafeDivide(bounds.Height - dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relY = vy - bounds.Y;
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + dy + relY * scaleY;

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.Y = newVY;
                w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(
                    new Rect(vx, newVY, vw, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromBottom(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dy, bool raw)
    {
        double scaleY = SafeDivide(bounds.Height + dy, bounds.Height);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relBY = (vy + vh) - (bounds.Y + bounds.Height);
            double newVH = Math.Max(minSize, ClampFinite(vh * scaleY));
            double newVY = bounds.Y + bounds.Height + dy - (newVH + relBY * scaleY);

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.Y = newVY;
                w.Height = newVH;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(
                    new Rect(vx, newVY, vw, newVH), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromLeft(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width - dx, bounds.Width);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relX = vx - bounds.X;
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + dx + relX * scaleX;

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX;
                w.Width = newVW;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(
                    new Rect(newVX, vy, newVW, vh), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static void ScaleWidgetsFromRight(Dictionary<Widget, Rect> widgets, Rect bounds,
        double dx, bool raw)
    {
        double scaleX = SafeDivide(bounds.Width + dx, bounds.Width);
        foreach (var (w, orig) in widgets)
        {
            double minSize = w is LineWidget ? 1 : 10;
            var (vx, vy, vw, vh) = SelectionAdorner.GetRotatedBounds(orig.X, orig.Y, orig.Width, orig.Height, w.Rotation);
            double relRX = (vx + vw) - (bounds.X + bounds.Width);
            double newVW = Math.Max(minSize, ClampFinite(vw * scaleX));
            double newVX = bounds.X + bounds.Width + dx - (newVW + relRX * scaleX);

            if (Math.Abs(w.Rotation) < 0.001)
            {
                w.X = newVX;
                w.Width = newVW;
            }
            else
            {
                var (nx, ny, nw, nh) = DecomposeRotatedBounds(
                    new Rect(newVX, vy, newVW, vh), w.Rotation);
                w.X = nx; w.Y = ny;
                w.Width = nw; w.Height = nh;
            }
        }
    }

    private static double SafeDivide(double numerator, double denominator)
        => denominator == 0 ? 1.0 : numerator / denominator;

    private static double ClampFinite(double value)
        => double.IsFinite(value) ? value : 0;

    /// <summary>从旋转后的视觉AABB反算数据模型的 X/Y/Width/Height</summary>
    private static (double x, double y, double w, double h) DecomposeRotatedBounds(
        Rect visualBounds, double rotation)
    {
        if (Math.Abs(rotation) < 0.001)
            return (visualBounds.X, visualBounds.Y, visualBounds.Width, visualBounds.Height);

        double cx = visualBounds.X + visualBounds.Width / 2;
        double cy = visualBounds.Y + visualBounds.Height / 2;
        double halfVW = visualBounds.Width / 2;
        double halfVH = visualBounds.Height / 2;

        double rad = rotation * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(rad));
        double sin = Math.Abs(Math.Sin(rad));
        double det = cos * cos - sin * sin; // cos(2θ)

        double halfW, halfH;
        if (Math.Abs(det) < 1e-6)
        {
            // θ ≈ 45° / 135°：无法唯一确定宽高，保持等比例
            halfW = (halfVW + halfVH) / (2 * (cos + sin));
            halfH = halfW;
        }
        else
        {
            halfW = Math.Max((cos * halfVW - sin * halfVH) / det, 0);
            halfH = Math.Max((cos * halfVH - sin * halfVW) / det, 0);
        }

        halfW = Math.Max(1, halfW);
        halfH = Math.Max(1, halfH);

        return (cx - halfW, cy - halfH, halfW * 2, halfH * 2);
    }

    // ═══════════════════════════════════════════
    //  顶点编辑辅助
    // ═══════════════════════════════════════════

    /// <summary>获取控件的第 index 个顶点（控件局部坐标）[公开供 VertexHandleAdorner 调用]</summary>
    public static PointD GetVertexPointStatic(Widget widget, int index)
    {
        return widget switch
        {
            PolylineWidget pl => pl.Points.Count > index ? pl.Points[index] : PointD.Zero,
            PolygonWidget pg => pg.Points.Count > index ? pg.Points[index] : PointD.Zero,
            LineWidget line when index == 0 => line.StartPoint,
            LineWidget line when index == 1 => line.EndPoint,
            ArcWidget arc => GetArcHandleLocalPos(arc, index),
            _ => PointD.Zero
        };
    }

    /// <summary>获取控件的第 index 个顶点（控件局部坐标）</summary>
    private static PointD GetVertexPoint(Widget widget, int index)
        => GetVertexPointStatic(widget, index);

    /// <summary>设置控件的第 index 个顶点（控件局部坐标）[公开供 Undo/Redo 调用]</summary>
    public static void SetVertexPoint(Widget widget, int index, PointD pt)
    {
        switch (widget)
        {
            case PolylineWidget pl when index < pl.Points.Count:
                pl.Points[index] = pt;
                break;
            case PolygonWidget pg when index < pg.Points.Count:
                pg.Points[index] = pt;
                break;
            case LineWidget line when index == 0:
                line.StartPoint = pt;
                break;
            case LineWidget line when index == 1:
                line.EndPoint = pt;
                break;
            case ArcWidget arc when index == 0:
                // 拖拽起始角手柄：从局部坐标反算角度
                SetArcStartAngle(arc, pt);
                break;
            case ArcWidget arc when index == 1:
                // 拖拽终止角手柄：从局部坐标反算角度
                SetArcEndAngle(arc, pt);
                break;
            case ArcWidget arc when index == 2:
                // 拖拽半径手柄：从局部坐标到圆心的距离反算尺寸
                SetArcRadius(arc, pt);
                break;
        }
    }

    // ─── Arc 手柄辅助方法 ───

    /// <summary>计算 Arc 第 index 个手柄在控件局部坐标系中的位置</summary>
    private static PointD GetArcHandleLocalPos(ArcWidget arc, int index)
    {
        double cx = arc.Width / 2, cy = arc.Height / 2;
        double r = Math.Min(arc.Width, arc.Height) / 2 * 0.85;
        double startRad = arc.StartAngle * Math.PI / 180;
        double sweepRad = arc.SweepAngle * Math.PI / 180;

        return index switch
        {
            0 => new PointD(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad)),
            1 => new PointD(cx + r * Math.Cos(startRad + sweepRad), cy + r * Math.Sin(startRad + sweepRad)),
            2 => new PointD(cx + r * 1.3 * Math.Cos(startRad + sweepRad / 2), cy + r * 1.3 * Math.Sin(startRad + sweepRad / 2)),
            _ => new PointD(cx, cy)
        };
    }

    /// <summary>设置 Arc 起始角度（从局部坐标反算）</summary>
    private static void SetArcStartAngle(ArcWidget arc, PointD pt)
    {
        double cx = arc.Width / 2, cy = arc.Height / 2;
        double angle = Math.Atan2(pt.Y - cy, pt.X - cx) * 180 / Math.PI;
        // 保持 SweepAngle 不变，调整 StartAngle
        arc.StartAngle = ((angle % 360) + 360) % 360;
    }

    /// <summary>设置 Arc 终止角（从局部坐标反算）</summary>
    private static void SetArcEndAngle(ArcWidget arc, PointD pt)
    {
        double cx = arc.Width / 2, cy = arc.Height / 2;
        double endAngle = Math.Atan2(pt.Y - cy, pt.X - cx) * 180 / Math.PI;
        endAngle = ((endAngle % 360) + 360) % 360;
        double sweep = endAngle - arc.StartAngle;
        if (sweep < 0) sweep += 360;
        arc.SweepAngle = Math.Max(1, sweep);
    }

    /// <summary>设置 Arc 半径（从局部坐标到圆心距离反算）</summary>
    private static void SetArcRadius(ArcWidget arc, PointD pt)
    {
        double cx = arc.Width / 2, cy = arc.Height / 2;
        double dist = Math.Sqrt((pt.X - cx) * (pt.X - cx) + (pt.Y - cy) * (pt.Y - cy));
        double newSize = dist / 0.85 * 2;
        arc.Width = Math.Max(20, newSize);
        arc.Height = Math.Max(20, newSize);
    }

    /// <summary>在拖拽过程中快速刷新手柄和顶点标记</summary>
    private void RefreshVertexHandles()
    {
        if (_vm == null || _adorner == null) return;
        var list = _vm.SelectedWidgets.ToList();
        _adorner.RefreshHandles(list);
        _vertexAdorner?.RefreshVertexHandles(list);
    }

    // ═══════════════════════════════════════════
    //  包围盒自动扩展
    // ═══════════════════════════════════════════

    /// <summary>
    /// 统一几何语义：顶点型图元的 Width/Height 严格等于顶点内容包围盒，旋转中心 = 包围盒中心。
    /// 顶点拖拽超出包围盒时，仅将顶点 clamp 回 [0,Width]×[0,Height]，
    /// 绝不平移 widget.X/widget.Y、绝不平移顶点 —— 保证几何中心（= 旋转中心）恒定，
    /// 从根源消除旧实现（平移控件+平移顶点导致视觉中心漂移）引发的"拖动跳跃"。
    /// </summary>
    private static void AutoExpandWidgetBounds(Widget widget)
    {
        var points = GetPointsList(widget);
        if (points == null || points.Count == 0) return;

        double right = Math.Max(widget.Width, 10);
        double bottom = Math.Max(widget.Height, 10);

        for (int i = 0; i < points.Count; i++)
        {
            double x = Math.Clamp(points[i].X, 0, right);
            double y = Math.Clamp(points[i].Y, 0, bottom);
            points[i] = new PointD(x, y);
        }

        // Line 的端点是独立字段（points 为临时列表），需将 clamp 后的结果写回
        if (widget is LineWidget line && points.Count >= 2)
        {
            line.StartPoint = points[0];
            line.EndPoint = points[1];
        }
    }

    /// <summary>将局部坐标 clamp 到 [0,Width]×[0,Height]，保持旋转中心恒定</summary>
    private static PointD ClampToBounds(Widget widget, PointD pt)
    {
        double right = Math.Max(widget.Width, 10);
        double bottom = Math.Max(widget.Height, 10);
        return new PointD(Math.Clamp(pt.X, 0, right), Math.Clamp(pt.Y, 0, bottom));
    }

    /// <summary>获取控件的顶点列表（用于包围盒扩展计算）</summary>
    private static List<PointD>? GetPointsList(Widget widget)
    {
        return widget switch
        {
            PolylineWidget pl => pl.Points,
            PolygonWidget pg => pg.Points,
            LineWidget line => new List<PointD> { line.StartPoint, line.EndPoint },
            ArcWidget arc => new List<PointD>
            {
                GetArcHandleLocalPos(arc, 0),
                GetArcHandleLocalPos(arc, 1),
                GetArcHandleLocalPos(arc, 2),
            },
            _ => null
        };
    }
}

/// <summary>
/// 画布拖动判定与吸附数学（纯函数，不依赖视觉树，便于单元测试）。
/// <para>
/// 不变式：位移小于 <see cref="DragThreshold"/> 一律视为「点击」——
/// 调用方必须保持控件几何（X/Y/Width/Height/顶点）完全不变。
/// 否则纯点击（含鼠标按下后紧随而来的零位移 <c>MouseMove</c>、1~2px 抖动）
/// 就会触发一次吸附，把 Agent 生成的任意像素坐标（如 x=93、y=216）挪到 10 的整数倍。
/// </para>
/// </summary>
internal static class CanvasDragMath
{
    /// <summary>拖动阈值（像素）。小于该位移视为点击，不产生任何几何变更。</summary>
    internal const double DragThreshold = 3.0;

    /// <summary>位移是否已达到拖动阈值（横、纵任一方向达标即可）。</summary>
    internal static bool ExceedsThreshold(Vector delta)
        => Math.Abs(delta.X) >= DragThreshold || Math.Abs(delta.Y) >= DragThreshold;

    /// <summary>位移是否已达到拖动阈值（起点 → 当前点）。</summary>
    internal static bool ExceedsThreshold(Point start, Point current)
        => ExceedsThreshold(new Vector(current.X - start.X, current.Y - start.Y));

    /// <summary>
    /// 计算拖动后的控件左上角坐标；返回 <c>null</c> 表示「尚不构成拖动」，
    /// 调用方必须保持控件几何不变。
    /// </summary>
    /// <param name="widgetStart">按下鼠标时的控件左上角</param>
    /// <param name="rawDelta">鼠标位移（画布坐标，未吸附）</param>
    /// <param name="bypassSnap">按住 Alt：跳过吸附</param>
    /// <param name="snapEnabled">网格吸附开关</param>
    /// <param name="gridSize">网格大小（&lt;= 0 视为关闭）</param>
    internal static Point? ResolveDragPosition(
        Point widgetStart, Vector rawDelta, bool bypassSnap, bool snapEnabled, double gridSize)
    {
        if (!ExceedsThreshold(rawDelta)) return null;

        double x = widgetStart.X + rawDelta.X;
        double y = widgetStart.Y + rawDelta.Y;

        if (bypassSnap || !snapEnabled || gridSize <= 0)
            return new Point(x, y);

        return new Point(Math.Round(x / gridSize) * gridSize, Math.Round(y / gridSize) * gridSize);
    }
}
