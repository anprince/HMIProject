using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hmi.Controls;

/// <summary>表格文本编辑器 —— 以 2D 网格形式同时编辑 TableWidget 的 HeaderTexts 和 CellTexts（纯代码构建）</summary>
public class TableTextEditorWindow : Window
{
    private readonly TableWidget _widget;
    private readonly List<string> _originalHeaderTexts;
    private readonly List<string> _originalCellTexts;
    private TextBox?[,]? _headerBoxes;
    private TextBox?[,]? _cellBoxes;

    public TableTextEditorWindow(TableWidget widget)
    {
        _widget = widget;
        _originalHeaderTexts = new List<string>(widget.HeaderTexts);
        _originalCellTexts = new List<string>(widget.CellTexts);

        int rows = Math.Max(widget.Rows, 0);
        int cols = Math.Max(widget.Columns, 0);
        bool showHeader = widget.ShowHeader;

        // 窗口尺寸自适应
        Width = Math.Min(Math.Max(550, 130 * cols + 100), 1200);
        Height = Math.Min(Math.Max(350, 36 * (rows + (showHeader ? 3 : 1)) + 80), 800);
        Title = $"编辑表格文本 — {widget.Name}";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        // 暗色主题配色（与 CollectionEditorWindow 一致）
        var bgColor = (Brush)new BrushConverter().ConvertFrom("#2D2D30")!;
        var panelBg = (Brush)new BrushConverter().ConvertFrom("#3C3C3C")!;
        var ctrlBg = (Brush)new BrushConverter().ConvertFrom("#4A4A4A")!;
        var accent = (Brush)new BrushConverter().ConvertFrom("#007ACC")!;
        var textColor = (Brush)new BrushConverter().ConvertFrom("#E0E0E0")!;
        var labelColor = (Brush)new BrushConverter().ConvertFrom("#A0A0A0")!;
        var borderColor = (Brush)new BrushConverter().ConvertFrom("#555555")!;

        Background = bgColor;

        // 主网格：数据行 + 列表头行（ScrollViewer 包裹）
        int dataStartRow = showHeader ? 2 : 0; // 表头占 2 行：列标签 + 编辑行

        var contentGrid = new Grid { Margin = new Thickness(12, 8, 12, 8) };
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 标题
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 表格区域
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 按钮

        // 标题
        var titleBlock = new TextBlock
        {
            Text = $"编辑表格文本 — {widget.Name}",
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Foreground = accent,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(titleBlock, 0);
        contentGrid.Children.Add(titleBlock);

        // 表格区域（ScrollViewer → 内层 Grid）
        var scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var tableGrid = new Grid { Background = panelBg };

        // 行定义：表头标签行/编辑行（可选）+ 数据行
        int totalGridRows = showHeader ? (2 + rows) : rows;
        // 高度 = 0 时等分剩余空间
        for (int i = 0; i < totalGridRows; i++)
            tableGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 列定义：行标签列 + 数据列
        tableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) }); // 行标签列
        for (int c = 0; c < cols; c++)
            tableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        int tabIndex = 0;

        // ─── 表头部分（仅在 ShowHeader=true 时构建）───
        if (showHeader)
        {
            // Row 0: 列标签行
            var rowLabel = CreateLabel("列标签", labelColor, true);
            Grid.SetRow(rowLabel, 0); Grid.SetColumn(rowLabel, 0);
            tableGrid.Children.Add(rowLabel);

            for (int c = 0; c < cols; c++)
            {
                var colLabel = CreateLabel($"{(char)('A' + c)}", textColor, true);
                colLabel.TextAlignment = TextAlignment.Center;
                colLabel.FontWeight = FontWeights.Bold;
                Grid.SetRow(colLabel, 0); Grid.SetColumn(colLabel, c + 1);
                tableGrid.Children.Add(colLabel);
            }

            // Row 1: 表头编辑行
            var headerRowLabel = CreateLabel("表头文本", labelColor, true);
            Grid.SetRow(headerRowLabel, 1); Grid.SetColumn(headerRowLabel, 0);
            tableGrid.Children.Add(headerRowLabel);

            _headerBoxes = new TextBox[1, cols];
            for (int c = 0; c < cols; c++)
            {
                string text = c < _widget.HeaderTexts.Count ? (_widget.HeaderTexts[c] ?? "") : "";
                var tb = CreateCellTextBox(text, ctrlBg, textColor, true, ref tabIndex);
                _headerBoxes[0, c] = tb;
                Grid.SetRow(tb, 1); Grid.SetColumn(tb, c + 1);
                tableGrid.Children.Add(tb);
            }
        }

        // ─── 数据行 ───
        _cellBoxes = new TextBox[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            int gridRow = showHeader ? (2 + r) : r;

            // 行标签
            var dataRowLabel = CreateLabel($"行{r + 1}", labelColor, false);
            Grid.SetRow(dataRowLabel, gridRow); Grid.SetColumn(dataRowLabel, 0);
            tableGrid.Children.Add(dataRowLabel);

            for (int c = 0; c < cols; c++)
            {
                int cellIdx = r * cols + c;
                string text = cellIdx < _widget.CellTexts.Count ? (_widget.CellTexts[cellIdx] ?? "") : "";
                var tb = CreateCellTextBox(text, ctrlBg, textColor, false, ref tabIndex);
                _cellBoxes[r, c] = tb;
                Grid.SetRow(tb, gridRow); Grid.SetColumn(tb, c + 1);
                tableGrid.Children.Add(tb);
            }
        }

        scrollViewer.Content = tableGrid;
        Grid.SetRow(scrollViewer, 1);
        contentGrid.Children.Add(scrollViewer);

        // ─── 底部按钮 ───
        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var okBtn = new Button
        {
            Content = "确定",
            Width = 80,
            Background = accent,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            Cursor = Cursors.Hand,
            IsDefault = true,
            Margin = new Thickness(0, 0, 8, 0)
        };
        okBtn.Click += OkButton_Click;
        btnPanel.Children.Add(okBtn);

        var cancelBtn = new Button
        {
            Content = "取消",
            Width = 80,
            Background = ctrlBg,
            Foreground = textColor,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            Cursor = Cursors.Hand,
            IsCancel = true
        };
        cancelBtn.Click += CancelButton_Click;
        btnPanel.Children.Add(cancelBtn);

        Grid.SetRow(btnPanel, 2);
        contentGrid.Children.Add(btnPanel);

        Content = contentGrid;
    }

    /// <summary>创建标签文本块</summary>
    private static TextBlock CreateLabel(string text, Brush fg, bool isBold)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = fg,
            FontSize = 13,
            FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
    }

    /// <summary>创建可编辑单元格 TextBox</summary>
    private static TextBox CreateCellTextBox(string text, Brush bg, Brush fg, bool isBold, ref int tabIndex)
    {
        var tb = new TextBox
        {
            Text = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = (Brush)new BrushConverter().ConvertFrom("#555555")!,
            BorderThickness = new Thickness(1),
            FontSize = 13,
            FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(4, 2, 4, 2),
            Height = 28,
            Margin = new Thickness(1),
            TabIndex = tabIndex++
        };
        // GotFocus → 全选文本，方便覆盖输入
        tb.GotFocus += (_, _) => tb.SelectAll();
        return tb;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int rows = Math.Max(_widget.Rows, 0);
            int cols = Math.Max(_widget.Columns, 0);

            // 写回 HeaderTexts
            if (_widget.ShowHeader && _headerBoxes != null)
            {
                _widget.HeaderTexts.Clear();
                for (int c = 0; c < cols; c++)
                    _widget.HeaderTexts.Add(_headerBoxes[0, c]?.Text ?? "");
            }

            // 写回 CellTexts
            if (_cellBoxes != null)
            {
                _widget.CellTexts.Clear();
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        _widget.CellTexts.Add(_cellBoxes[r, c]?.Text ?? "");
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"保存数据失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        // 恢复原始快照
        _widget.HeaderTexts.Clear();
        _widget.HeaderTexts.AddRange(_originalHeaderTexts);
        _widget.CellTexts.Clear();
        _widget.CellTexts.AddRange(_originalCellTexts);

        DialogResult = false;
        Close();
    }
}
