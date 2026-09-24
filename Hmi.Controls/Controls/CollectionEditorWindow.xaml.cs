using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>集合编辑器窗口 —— 用于编辑 Points、Thresholds、States 等复杂集合属性（纯代码构建）</summary>
public class CollectionEditorWindow : Window
{
    private readonly string _editorType;
    private readonly IList _originalCollection;
    private readonly DataGrid _editorGrid;
    private readonly TextBlock _titleBlock;

    public CollectionEditorWindow(string editorType, string propertyName, IList collection)
    {
        _editorType = editorType;
        _originalCollection = collection;
        Title = $"编辑 {propertyName}";
        Width = 550;
        Height = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var bgColor = (Brush)new BrushConverter().ConvertFrom("#2D2D30")!;
        var panelBg = (Brush)new BrushConverter().ConvertFrom("#3C3C3C")!;
        var ctrlBg = (Brush)new BrushConverter().ConvertFrom("#4A4A4A")!;
        var accent = (Brush)new BrushConverter().ConvertFrom("#007ACC")!;
        var textColor = (Brush)new BrushConverter().ConvertFrom("#E0E0E0")!;
        var secondaryText = (Brush)new BrushConverter().ConvertFrom("#A0A0A0")!;
        var borderColor = (Brush)new BrushConverter().ConvertFrom("#555555")!;

        Background = bgColor;

        var rootGrid = new Grid { Margin = new Thickness(12) };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Title
        _titleBlock = new TextBlock
        {
            Text = propertyName,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Foreground = accent,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(_titleBlock, 0);
        rootGrid.Children.Add(_titleBlock);

        // DataGrid
        _editorGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            CanUserDeleteRows = true,
            CanUserReorderColumns = false,
            Background = panelBg,
            RowBackground = panelBg,
            AlternatingRowBackground = ctrlBg,
            Foreground = textColor,
            BorderBrush = borderColor,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeight = 30,
            ColumnHeaderHeight = 32,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        Grid.SetRow(_editorGrid, 1);
        rootGrid.Children.Add(_editorGrid);

        // Buttons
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
            Cursor = System.Windows.Input.Cursors.Hand,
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
            Cursor = System.Windows.Input.Cursors.Hand,
            IsCancel = true
        };
        cancelBtn.Click += CancelButton_Click;
        btnPanel.Children.Add(cancelBtn);

        Grid.SetRow(btnPanel, 2);
        rootGrid.Children.Add(btnPanel);

        Content = rootGrid;

        // Build columns based on editor type
        switch (editorType)
        {
            case "Points": BuildPointsEditor(); break;
            case "Thresholds": BuildThresholdsEditor(); break;
            case "States": BuildStatesEditor(); break;
            case "Strings": BuildStringsEditor(); break;
            case "Numbers": BuildNumbersEditor(); break;
            case "PieSlices": BuildPieSlicesEditor(); break;
        }
    }

    /// <summary>饼图扇区：标签 / 变量 / 静态值 / 颜色（颜色留空 = 用内置调色板）。</summary>
    private void BuildPieSlicesEditor()
    {
        var items = new ObservableCollection<PieSliceEditorItem>();
        foreach (var slice in _originalCollection.OfType<PieSlice>())
            items.Add(new PieSliceEditorItem
            {
                Label = slice.Label,
                TagName = slice.TagName,
                Value = slice.Value,
                Color = slice.Color?.ToString() ?? ""
            });

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "标签", Binding = new Binding("Label") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "变量（留空用静态值）", Binding = new Binding("TagName") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1.4, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "静态值", Binding = new Binding("Value") { StringFormat = "0.##", UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(0.8, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "颜色(#HEX, 空=自动)", Binding = new Binding("Color") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void BuildPointsEditor()
    {
        var items = new ObservableCollection<PointEditorItem>();
        foreach (PointD pt in _originalCollection)
            items.Add(new PointEditorItem { X = pt.X, Y = pt.Y });
        for (int i = 0; i < items.Count; i++) items[i].Index = i + 1;

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "序号", Binding = new Binding("Index"), IsReadOnly = true, Width = 50 });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "X", Binding = new Binding("X") { StringFormat = "F1" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "Y", Binding = new Binding("Y") { StringFormat = "F1" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void BuildThresholdsEditor()
    {
        var items = new ObservableCollection<ThresholdEditorItem>();
        foreach (dynamic t in _originalCollection)
            items.Add(new ThresholdEditorItem { Min = t.Item1, Max = t.Item2, Color = t.Item3 });

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "最小值", Binding = new Binding("Min") { StringFormat = "F2" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "最大值", Binding = new Binding("Max") { StringFormat = "F2" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "颜色(#HEX)", Binding = new Binding("Color"), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void BuildStringsEditor()
    {
        var items = new ObservableCollection<StringEditorItem>();
        int idx = 0;
        foreach (string s in _originalCollection)
            items.Add(new StringEditorItem { Index = ++idx, Text = s ?? "" });

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "序号", Binding = new Binding("Index"), IsReadOnly = true, Width = 50 });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "文本", Binding = new Binding("Text") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void BuildNumbersEditor()
    {
        var items = new ObservableCollection<NumberEditorItem>();
        int idx = 0;
        foreach (double v in _originalCollection)
            items.Add(new NumberEditorItem { Index = ++idx, Value = v });

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "序号", Binding = new Binding("Index"), IsReadOnly = true, Width = 50 });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "值(像素, 0=自动)", Binding = new Binding("Value") { StringFormat = "F0", UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void BuildStatesEditor()
    {
        var items = new ObservableCollection<StateEditorItem>();
        foreach (dynamic t in _originalCollection)
            items.Add(new StateEditorItem { Value = t.Item1?.ToString() ?? "", Image = t.Item2?.ToString() ?? "" });

        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "状态值", Binding = new Binding("Value"), Width = 100 });
        _editorGrid.Columns.Add(new DataGridTextColumn { Header = "图片/标签", Binding = new Binding("Image"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _editorGrid.ItemsSource = items;
        _editorGrid.Tag = items;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _originalCollection.Clear();
            switch (_editorType)
            {
                case "Points":
                    if (_editorGrid.Tag is ObservableCollection<PointEditorItem> pts)
                        foreach (var p in pts) _originalCollection.Add(new PointD(p.X, p.Y));
                    break;
                case "Thresholds":
                    if (_editorGrid.Tag is ObservableCollection<ThresholdEditorItem> ths)
                        foreach (var t in ths) _originalCollection.Add((t.Min, t.Max, t.Color));
                    break;
                case "States":
                    if (_editorGrid.Tag is ObservableCollection<StateEditorItem> sts)
                    {
                        var args = _originalCollection.GetType().GenericTypeArguments[0].GenericTypeArguments;
                        bool isIntString = args[0] == typeof(int);
                        foreach (var s in sts)
                        {
                            if (isIntString && int.TryParse(s.Value, out int iv))
                                _originalCollection.Add((iv, s.Image));
                            else if (!isIntString)
                                _originalCollection.Add((s.Value, s.Image));
                        }
                    }
                    break;
                case "Strings":
                    if (_editorGrid.Tag is ObservableCollection<StringEditorItem> strs)
                        foreach (var s in strs) _originalCollection.Add(s.Text);
                    break;
                case "Numbers":
                    if (_editorGrid.Tag is ObservableCollection<NumberEditorItem> nums)
                        foreach (var n in nums) _originalCollection.Add(n.Value);
                    break;
                case "PieSlices":
                    if (_editorGrid.Tag is ObservableCollection<PieSliceEditorItem> pieSlices)
                        foreach (var s in pieSlices)
                            _originalCollection.Add(new PieSlice
                            {
                                Label = s.Label?.Trim() ?? "",
                                TagName = s.TagName?.Trim() ?? "",
                                Value = s.Value,
                                Color = ParseColorOrNull(s.Color)
                            });
                    break;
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
        DialogResult = false;
        Close();
    }

    /// <summary>
    /// 颜色文本 → <see cref="ColorArgb"/>；留空表示"用内置调色板"。
    /// 填错的那一格按自动配色处理而不是整张表保存失败（编辑到一半时最容易出现半截 hex）。
    /// </summary>
    private static ColorArgb? ParseColorOrNull(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return ColorArgb.Parse(text.Trim()); }
        catch (FormatException) { return null; }
    }

    // ─── Editor wrapper classes ───

    private class PointEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private int _idx; public int Index { get => _idx; set { _idx = value; Notify(); } }
        private double _x; public double X { get => _x; set { _x = value; Notify(); } }
        private double _y; public double Y { get => _y; set { _y = value; Notify(); } }
    }

    private class ThresholdEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private double _min; public double Min { get => _min; set { _min = value; Notify(); } }
        private double _max; public double Max { get => _max; set { _max = value; Notify(); } }
        private string _color = "#000000"; public string Color { get => _color; set { _color = value; Notify(); } }
    }

    private class StateEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private string _val = ""; public string Value { get => _val; set { _val = value; Notify(); } }
        private string _img = ""; public string Image { get => _img; set { _img = value; Notify(); } }
    }

    private class StringEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private int _idx; public int Index { get => _idx; set { _idx = value; Notify(); } }
        private string _text = ""; public string Text { get => _text; set { _text = value; Notify(); } }
    }

    private class NumberEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private int _idx; public int Index { get => _idx; set { _idx = value; Notify(); } }
        private double _val; public double Value { get => _val; set { _val = value; Notify(); } }
    }

    private class PieSliceEditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        private string _label = ""; public string Label { get => _label; set { _label = value; Notify(); } }
        private string _tag = ""; public string TagName { get => _tag; set { _tag = value; Notify(); } }
        private double _value; public double Value { get => _value; set { _value = value; Notify(); } }
        private string _color = ""; public string Color { get => _color; set { _color = value; Notify(); } }
    }
}
