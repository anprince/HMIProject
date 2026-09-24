using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 日期时间选择窗（属性面板 <c>[WidgetEditor("DateTime")]</c> 属性用，如历史趋势的起止时间）。
/// </summary>
/// <remarks>
/// <para>
/// 纯代码构建，配色与交互对齐 <see cref="CollectionEditorWindow"/>（同一套暗色取值，避免再引一套主题资源）。
/// </para>
/// <para>
/// 为什么不是"只放一个 TextBox 让用户手打"：历史趋势的时间边界是班次切换点（08:00:00 / 20:00:00 这类），
/// 手打既容易打错也看不出打错；日历 + 时间框 + 常用时刻快捷键把最常见的操作降到一次点击。
/// </para>
/// </remarks>
public class DateTimePickerWindow : Window
{
    private readonly DatePicker _datePicker;
    private readonly TextBox _timeBox;
    private readonly TextBlock _preview;
    private readonly TextBlock _error;

    /// <summary>用户确认后的时间（取消时保持初始值）。</summary>
    public DateTime SelectedDateTime { get; private set; }

    public DateTimePickerWindow(string propertyName, DateTime initial)
    {
        SelectedDateTime = initial;

        Title = $"选择 {propertyName}";
        Width = 380;
        Height = 300;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var bgColor = (Brush)new BrushConverter().ConvertFrom("#2D2D30")!;
        var ctrlBg = (Brush)new BrushConverter().ConvertFrom("#4A4A4A")!;
        var accent = (Brush)new BrushConverter().ConvertFrom("#007ACC")!;
        var textColor = (Brush)new BrushConverter().ConvertFrom("#E0E0E0")!;
        var secondaryText = (Brush)new BrushConverter().ConvertFrom("#A0A0A0")!;
        var errorBrush = (Brush)new BrushConverter().ConvertFrom("#F48771")!;

        Background = bgColor;

        var root = new Grid { Margin = new Thickness(14) };
        for (var i = 0; i < 6; i++)
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = propertyName,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Foreground = accent,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(title, 0);
        root.Children.Add(title);

        var dateLabel = new TextBlock { Text = "日期", Foreground = secondaryText, Margin = new Thickness(0, 0, 0, 4) };
        Grid.SetRow(dateLabel, 1);
        root.Children.Add(dateLabel);

        _datePicker = new DatePicker
        {
            SelectedDate = initial.Date,
            Height = 28,
            Background = ctrlBg,
            Foreground = textColor,
            BorderBrush = ctrlBg,
            SelectedDateFormat = DatePickerFormat.Short
        };
        _datePicker.SelectedDateChanged += (_, _) => UpdatePreview();
        Grid.SetRow(_datePicker, 2);
        root.Children.Add(_datePicker);

        var timeLabel = new TextBlock
        {
            Text = "时间（时:分:秒）",
            Foreground = secondaryText,
            Margin = new Thickness(0, 10, 0, 4)
        };
        Grid.SetRow(timeLabel, 3);
        root.Children.Add(timeLabel);

        _timeBox = new TextBox
        {
            Text = initial.ToString("HH:mm:ss"),
            Height = 28,
            Background = ctrlBg,
            Foreground = textColor,
            BorderBrush = ctrlBg,
            Padding = new Thickness(6, 3, 6, 3)
        };
        _timeBox.TextChanged += (_, _) => UpdatePreview();
        Grid.SetRow(_timeBox, 4);
        root.Children.Add(_timeBox);

        // 常用时刻：班次边界是历史趋势最常用的时间范围，一次点击胜过手打
        var quick = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        quick.Children.Add(QuickButton("现在", () => DateTime.Now, ctrlBg, textColor));
        quick.Children.Add(QuickButton("今天 00:00", () => DateTime.Today, ctrlBg, textColor));
        quick.Children.Add(QuickButton("今天 08:00", () => DateTime.Today.AddHours(8), ctrlBg, textColor));
        quick.Children.Add(QuickButton("今天 20:00", () => DateTime.Today.AddHours(20), ctrlBg, textColor));
        quick.Children.Add(QuickButton("今天 23:59:59", () => DateTime.Today.AddDays(1).AddSeconds(-1), ctrlBg, textColor));
        quick.Children.Add(QuickButton("昨天 00:00", () => DateTime.Today.AddDays(-1), ctrlBg, textColor));
        Grid.SetRow(quick, 5);
        root.Children.Add(quick);

        var previewPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 8), VerticalAlignment = VerticalAlignment.Top };
        _preview = new TextBlock { Foreground = textColor, FontSize = 13 };
        _error = new TextBlock { Foreground = errorBrush, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        previewPanel.Children.Add(_preview);
        previewPanel.Children.Add(_error);
        Grid.SetRow(previewPanel, 6);
        root.Children.Add(previewPanel);

        var buttons = new StackPanel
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
        okBtn.Click += (_, _) => Confirm();
        buttons.Children.Add(okBtn);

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
        buttons.Children.Add(cancelBtn);

        Grid.SetRow(buttons, 7);
        root.Children.Add(buttons);

        Content = root;

        UpdatePreview();
        Loaded += (_, _) => _timeBox.SelectAll();
    }

    private Button QuickButton(string text, Func<DateTime> valueFactory, Brush background, Brush foreground)
    {
        var btn = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(8, 3, 8, 3),
            Background = background,
            Foreground = foreground,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += (_, _) =>
        {
            var value = valueFactory();
            _datePicker.SelectedDate = value.Date;
            _timeBox.Text = value.ToString("HH:mm:ss");
        };
        return btn;
    }

    /// <summary>把「日历选的日期 + 手填的时间」合成一个时刻；解析失败时给出行内提示而不是静默取当前时间。</summary>
    private bool TryCompose(out DateTime value)
    {
        value = default;
        var date = _datePicker.SelectedDate ?? DateTime.Today;
        if (!DateTimeText.TryParse($"{date:yyyy-MM-dd} {_timeBox.Text}", out value))
            return false;
        return true;
    }

    private void UpdatePreview()
    {
        if (TryCompose(out var value))
        {
            _preview.Text = $"将写入：{DateTimeText.ToText(value)}";
            _error.Text = string.Empty;
        }
        else
        {
            _preview.Text = string.Empty;
            _error.Text = "时间格式无法识别（示例：08:30:00 或 08:30）";
        }
    }

    private void Confirm()
    {
        if (!TryCompose(out var value)) return;
        SelectedDateTime = value;
        DialogResult = true;
    }
}
