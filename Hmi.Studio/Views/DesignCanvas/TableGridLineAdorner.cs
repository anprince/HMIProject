using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Studio.Views.DesignCanvas;

/// <summary>表格网格线可拖拽 Adorner —— 在单选 TableWidget 时绘制列/行分隔线手柄，支持拖动调整行列尺寸</summary>
public sealed class TableGridLineAdorner
{
    private readonly Canvas _adornerCanvas;
    private readonly double _handleThickness = 6;
    private readonly Brush _handleFill = new SolidColorBrush(Color.FromArgb(0x50, 0x21, 0x96, 0xF3));
    private readonly Brush _handleStroke = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3));

    private readonly List<Rectangle> _colHandles = new();
    private readonly List<Rectangle> _rowHandles = new();
    private TableWidget? _currentWidget;
    private bool _isVisible;

    /// <summary>计算得出的各列分隔线 X 偏移（相对 Widget 左上角）</summary>
    private double[]? _colSeparatorOffsets;
    /// <summary>计算得出的各行分隔线 Y 偏移（相对 Widget 左上角）</summary>
    private double[]? _rowSeparatorOffsets;

    public TableGridLineAdorner(Canvas adornerCanvas)
    {
        _adornerCanvas = adornerCanvas;
    }

    public TableWidget? CurrentWidget => _currentWidget;

    /// <summary>控件是否需要显示表格网格线手柄</summary>
    public static bool NeedsGridLineHandles(Widget? w) => w is TableWidget;

    /// <summary>刷新手柄位置</summary>
    public void RefreshGridLineHandles(IReadOnlyCollection<Widget> selected)
    {
        HideAll();

        if (selected.Count != 1) return;
        if (selected.First() is not TableWidget tw) return;

        _currentWidget = tw;
        _isVisible = true;

        // 计算各列/行的实际像素宽度（Star → 等分）
        var separators = ComputeSeparatorOffsets(tw);
        _colSeparatorOffsets = separators.ColOffsets;
        _rowSeparatorOffsets = separators.RowOffsets;

        // ── 列分隔线（竖线） ──
        int colSepCount = separators.ColOffsets.Length;
        EnsureHandles(_colHandles, colSepCount);
        for (int i = 0; i < colSepCount; i++)
        {
            var h = _colHandles[i];
            double x = tw.X + separators.ColOffsets[i] - _handleThickness / 2;
            h.Width = _handleThickness;
            h.Height = tw.Height;
            Canvas.SetLeft(h, x);
            Canvas.SetTop(h, tw.Y);
            h.Cursor = System.Windows.Input.Cursors.SizeWE;
            h.Visibility = Visibility.Visible;
        }
        for (int i = colSepCount; i < _colHandles.Count; i++)
            _colHandles[i].Visibility = Visibility.Collapsed;

        // ── 行分隔线（横线） ──
        int rowSepCount = separators.RowOffsets.Length;
        EnsureHandles(_rowHandles, rowSepCount);
        for (int i = 0; i < rowSepCount; i++)
        {
            var h = _rowHandles[i];
            double y = tw.Y + separators.RowOffsets[i] - _handleThickness / 2;
            h.Width = tw.Width;
            h.Height = _handleThickness;
            Canvas.SetLeft(h, tw.X);
            Canvas.SetTop(h, y);
            h.Cursor = System.Windows.Input.Cursors.SizeNS;
            h.Visibility = Visibility.Visible;
        }
        for (int i = rowSepCount; i < _rowHandles.Count; i++)
            _rowHandles[i].Visibility = Visibility.Collapsed;
    }

    /// <summary>隐藏所有表格网格线手柄</summary>
    public void HideAll()
    {
        _isVisible = false;
        _currentWidget = null;
        _colSeparatorOffsets = null;
        _rowSeparatorOffsets = null;
        foreach (var h in _colHandles.Concat(_rowHandles))
            h.Visibility = Visibility.Collapsed;
    }

    /// <summary>命中检测：返回 (isColumn: bool, separatorIndex: int)[0=第0列和1列之间]；null=未命中</summary>
    public (bool isColumn, int separatorIndex)? HitTestGridLine(Point canvasPoint)
    {
        if (!_isVisible || _currentWidget == null
            || _colSeparatorOffsets == null || _rowSeparatorOffsets == null)
            return null;

        double wX = _currentWidget.X;
        double wY = _currentWidget.Y;
        double wW = _currentWidget.Width;
        double wH = _currentWidget.Height;

        // 检查列分隔线
        for (int i = 0; i < _colSeparatorOffsets.Length; i++)
        {
            double sepCenter = wX + _colSeparatorOffsets[i];
            double half = _handleThickness / 2 + 2; // +2 容差
            if (canvasPoint.X >= sepCenter - half && canvasPoint.X <= sepCenter + half
                && canvasPoint.Y >= wY && canvasPoint.Y <= wY + wH)
                return (true, i);
        }

        // 检查行分隔线
        for (int i = 0; i < _rowSeparatorOffsets.Length; i++)
        {
            double sepCenter = wY + _rowSeparatorOffsets[i];
            double half = _handleThickness / 2 + 2;
            if (canvasPoint.Y >= sepCenter - half && canvasPoint.Y <= sepCenter + half
                && canvasPoint.X >= wX && canvasPoint.X <= wX + wW)
                return (false, i);
        }

        return null;
    }

    /// <summary>将当前所有行列转换为显式像素值写入 ColumnWidths/RowHeights，返回原始副本</summary>
    public (List<double> oldColWidths, List<double> oldRowHeights) ConvertAllToPixelValues()
    {
        var oldCol = new List<double>(_currentWidget?.ColumnWidths ?? new());
        var oldRow = new List<double>(_currentWidget?.RowHeights ?? new());

        if (_currentWidget == null) return (oldCol, oldRow);
        var tw = _currentWidget;

        var separators = ComputeSeparatorOffsets(tw);

        // 转换列宽为显式像素值
        tw.ColumnWidths.Clear();
        double prevX = 0;
        for (int i = 0; i < separators.ColOffsets.Length + 1; i++)
        {
            double nextX = i < separators.ColOffsets.Length ? separators.ColOffsets[i] : tw.Width;
            tw.ColumnWidths.Add(Math.Max(10, nextX - prevX));
            prevX = nextX;
        }

        // 转换行高为显式像素值
        // RowHeights 只存数据行高度（与 RenderTable 读取方式一致）
        // 表头高度单独写入 HeaderHeight 属性
        tw.RowHeights.Clear();
        double prevY = 0;
        for (int i = 0; i < separators.RowOffsets.Length + 1; i++)
        {
            double nextY = i < separators.RowOffsets.Length ? separators.RowOffsets[i] : tw.Height;
            double h = Math.Max(10, nextY - prevY);
            if (tw.ShowHeader && i == 0)
            {
                // 表头高度写入 HeaderHeight
                tw.HeaderHeight = h;
            }
            else
            {
                // 数据行高度
                tw.RowHeights.Add(h);
            }
            prevY = nextY;
        }

        return (oldCol, oldRow);
    }

    // ─── 辅助计算 ───

    /// <summary>计算各列/行分隔线的偏移位置（相对 Widget 左上角）</summary>
    public static (double[] ColOffsets, double[] RowOffsets) ComputeSeparatorOffsets(TableWidget w)
    {
        int cols = Math.Max(1, w.Columns);
        int totalRows = w.ShowHeader ? Math.Max(1, w.Rows) + 1 : Math.Max(1, w.Rows);

        // 列宽
        double pixelColTotal = 0;
        int starCols = 0;
        var colWidths = new double[cols];
        for (int c = 0; c < cols; c++)
        {
            double cw = c < w.ColumnWidths.Count ? w.ColumnWidths[c] : w.DefaultColumnWidth;
            if (cw > 0) { colWidths[c] = cw; pixelColTotal += cw; }
            else starCols++;
        }
        double starColW = starCols > 0 ? Math.Max(0, (w.Width - pixelColTotal) / starCols) : 0;
        for (int c = 0; c < cols; c++)
            if (colWidths[c] <= 0) colWidths[c] = starColW;

        double cumX = 0;
        var colOffsets = new double[cols - 1];
        for (int c = 0; c < cols - 1; c++)
        {
            cumX += colWidths[c];
            colOffsets[c] = cumX;
        }

        // 行高
        double pixelRowTotal = 0;
        int starRows = 0;
        var rowHeights = new double[totalRows];
        for (int r = 0; r < totalRows; r++)
        {
            bool isHeader = w.ShowHeader && r == 0;
            double rh;
            if (isHeader && w.HeaderHeight > 0)
                rh = w.HeaderHeight;
            else
            {
                int dataRow = isHeader ? -1 : (w.ShowHeader ? r - 1 : r);
                rh = dataRow >= 0 && dataRow < w.RowHeights.Count ? w.RowHeights[dataRow] : w.DefaultRowHeight;
            }
            if (rh > 0) { rowHeights[r] = rh; pixelRowTotal += rh; }
            else starRows++;
        }
        double starRowH = starRows > 0 ? Math.Max(0, (w.Height - pixelRowTotal) / starRows) : 0;
        for (int r = 0; r < totalRows; r++)
            if (rowHeights[r] <= 0) rowHeights[r] = starRowH;

        double cumY = 0;
        var rowOffsets = new double[totalRows - 1];
        for (int r = 0; r < totalRows - 1; r++)
        {
            cumY += rowHeights[r];
            rowOffsets[r] = cumY;
        }

        return (colOffsets, rowOffsets);
    }

    /// <summary>确保有足够数量的手柄元素可用</summary>
    private void EnsureHandles(List<Rectangle> handles, int count)
    {
        while (handles.Count < count)
        {
            var rect = new Rectangle
            {
                Fill = _handleFill,
                Stroke = _handleStroke,
                StrokeThickness = 1,
                IsHitTestVisible = true,
                Visibility = Visibility.Collapsed
            };
            Panel.SetZIndex(rect, 1000);
            handles.Add(rect);
            _adornerCanvas.Children.Add(rect);
        }
    }
}
