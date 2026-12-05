using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.Views.DesignCanvas;

namespace Hmi.Studio.Views.Dialogs;

public partial class ScreenPropertyDialog : Window
{
    private readonly Screen _screen;
    private readonly List<Screen> _allScreens;
    private readonly IMessageDialogService _dialogService;

    public ScreenPropertyDialog(Screen screen, List<Screen> allScreens,
        IMessageDialogService dialogService)
    {
        InitializeComponent();
        _screen = screen;
        _allScreens = allScreens;
        _dialogService = dialogService;

        // 回填属性
        NameBox.Text = screen.Name;
        NumberBox.Text = screen.ScreenNumber.ToString();
        WidthBox.Text = screen.Width.ToString();
        HeightBox.Text = screen.Height.ToString();
        ShowOverlayCheck.IsChecked = screen.ShowOverlay;

        // 底色 / 遮罩色：颜色框只放 RGB，A 由不透明度滑块决定；null = 不画
        LoadColorField(BackgroundColorBox, BackgroundAlphaSlider, BackgroundAlphaText, BackgroundPreview,
            screen.BackgroundColor);
        NoBackgroundCheck.IsChecked = screen.BackgroundColor == null;
        LoadColorField(OverlayColorBox, OverlayAlphaSlider, OverlayAlphaText, OverlayPreview,
            screen.OverlayColor ?? new ColorArgb(128, 0, 0, 0));

        BackgroundColorBox.TextChanged += (_, _) =>
            UpdateColorPreview(BackgroundColorBox, BackgroundAlphaSlider, BackgroundAlphaText, BackgroundPreview);
        BackgroundAlphaSlider.ValueChanged += (_, _) =>
            UpdateColorPreview(BackgroundColorBox, BackgroundAlphaSlider, BackgroundAlphaText, BackgroundPreview);
        OverlayColorBox.TextChanged += (_, _) =>
            UpdateColorPreview(OverlayColorBox, OverlayAlphaSlider, OverlayAlphaText, OverlayPreview);
        OverlayAlphaSlider.ValueChanged += (_, _) =>
            UpdateColorPreview(OverlayColorBox, OverlayAlphaSlider, OverlayAlphaText, OverlayPreview);
        NoBackgroundCheck.Checked += (_, _) => ApplyBackgroundEnabled();
        NoBackgroundCheck.Unchecked += (_, _) => ApplyBackgroundEnabled();
        ApplyBackgroundEnabled();

        // 安全级别 0~10（运行端进入画面所需的最低用户安全级别）
        for (var i = 0; i <= 10; i++)
        {
            SecurityLevelCombo.Items.Add(new ComboBoxItem { Content = i.ToString(), Tag = i });
        }
        SecurityLevelCombo.SelectedIndex = Math.Clamp(screen.MinSecurityLevel, 0, 10);
        SecurityLevelCombo.SelectionChanged += (_, _) =>
        {
            var idx = SecurityLevelCombo.SelectedIndex;
            SecurityLevelHint.Text = idx switch
            {
                0 => "不限制",
                <= 2 => "操作员可进入",
                <= 7 => "工程师级别",
                _ => "仅管理员",
            };
        };
        SecurityLevelHint.Text = screen.MinSecurityLevel switch
        {
            0 => "不限制",
            <= 2 => "操作员可进入",
            <= 7 => "工程师级别",
            _ => "仅管理员",
        };

        // 构建引用下拉
        BuildRefCombo(BottomRefCombo, screen.BottomScreenId);
        BuildRefCombo(MiddleRefCombo, screen.MiddleScreenId);
        BuildRefCombo(TopRefCombo, screen.TopScreenId);
    }

    private void BuildRefCombo(ComboBox combo, string? selectedId)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = "(无)", Tag = null });

        foreach (var s in _allScreens.OrderBy(s => s.ScreenNumber))
        {
            // 排除自身
            if (s.Id == _screen.Id) continue;
            combo.Items.Add(new ComboBoxItem { Content = $"{s.ScreenNumber}. {s.Name}", Tag = s.Id });
            if (s.Id == selectedId)
                combo.SelectedIndex = combo.Items.Count - 1;
        }

        if (combo.SelectedIndex < 0)
            combo.SelectedIndex = 0;
    }

    /// <summary>回填「RGB 文本框 + 不透明度滑块 + 预览块」；颜色为 null 时仍显示一个默认色。</summary>
    private static void LoadColorField(TextBox hexBox, Slider alphaSlider, TextBlock alphaText, Border preview,
        ColorArgb? color)
    {
        var c = color ?? ColorArgb.White;
        hexBox.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        alphaSlider.Value = color == null ? 100 : c.A * 100.0 / 255.0;
        UpdateColorPreview(hexBox, alphaSlider, alphaText, preview);
    }

    /// <summary>刷新预览块与百分比读数；hex 非法时预览清空并给提示（输入过程中不弹窗）。</summary>
    private static void UpdateColorPreview(TextBox hexBox, Slider alphaSlider, TextBlock alphaText, Border preview)
    {
        alphaText.Text = $"{alphaSlider.Value:0}%";

        if (!TryReadColor(hexBox, alphaSlider, out var color))
        {
            preview.Background = Brushes.Transparent;
            preview.ToolTip = $"颜色格式无效：{hexBox.Text}";
            return;
        }

        preview.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        preview.ToolTip = color.ToString();
    }

    /// <summary>读取「RGB 文本框 + 不透明度滑块」：颜色框只取 RGB，A 由滑块决定。</summary>
    private static bool TryReadColor(TextBox hexBox, Slider alphaSlider, out ColorArgb color)
    {
        color = default;
        ColorArgb rgb;
        try
        {
            rgb = ColorArgb.Parse(hexBox.Text);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentNullException)
        {
            return false;
        }

        var alpha = (byte)Math.Round(alphaSlider.Value / 100.0 * 255);
        color = new ColorArgb(alpha, rgb.R, rgb.G, rgb.B);
        return true;
    }

    /// <summary>勾选「透明背景」时禁用颜色与滑块，预览改成棋盘格。</summary>
    private void ApplyBackgroundEnabled()
    {
        var hasBackground = NoBackgroundCheck.IsChecked != true;
        BackgroundColorBox.IsEnabled = hasBackground;
        BackgroundAlphaSlider.IsEnabled = hasBackground;

        if (hasBackground)
        {
            UpdateColorPreview(BackgroundColorBox, BackgroundAlphaSlider, BackgroundAlphaText, BackgroundPreview);
        }
        else
        {
            BackgroundPreview.Background = TransparencyBoard.Brush;
            BackgroundPreview.ToolTip = "透明背景（不画底色）";
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 校验
        var name = NameBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            _dialogService.ShowWarning("窗口名称不能为空", "校验错误");
            return;
        }

        // 名称重复检查（排除自身）
        var dupes = _allScreens.Where(s => s.Id != _screen.Id && s.Name == name).ToList();
        if (dupes.Count > 0)
        {
            _dialogService.ShowWarning($"窗口名称已存在: {name}", "校验错误");
            return;
        }

        // 颜色先解析再落盘：非法输入不能留下"改了一半"的画面对象
        ColorArgb? backgroundColor = null;
        if (NoBackgroundCheck.IsChecked != true)
        {
            if (!TryReadColor(BackgroundColorBox, BackgroundAlphaSlider, out var parsedBackground))
            {
                _dialogService.ShowWarning(
                    $"背景色格式无效：{BackgroundColorBox.Text}（支持 #RGB / #RRGGBB / #AARRGGBB）", "校验错误");
                return;
            }
            backgroundColor = parsedBackground;
        }

        ColorArgb? overlayColor = null;
        if (!string.IsNullOrWhiteSpace(OverlayColorBox.Text))
        {
            if (!TryReadColor(OverlayColorBox, OverlayAlphaSlider, out var parsedOverlay))
            {
                _dialogService.ShowWarning(
                    $"遮罩颜色格式无效：{OverlayColorBox.Text}（支持 #RGB / #RRGGBB / #AARRGGBB）", "校验错误");
                return;
            }
            overlayColor = parsedOverlay;
        }

        // 写入属性
        _screen.Name = name;
        _screen.ScreenNumber = int.TryParse(NumberBox.Text, out var num) ? num : _screen.ScreenNumber;
        _screen.Width = double.TryParse(WidthBox.Text, out var w) ? w : _screen.Width;
        _screen.Height = double.TryParse(HeightBox.Text, out var h) ? h : _screen.Height;

        _screen.BottomScreenId = (BottomRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        _screen.MiddleScreenId = (MiddleRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        _screen.TopScreenId = (TopRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        _screen.MinSecurityLevel = SecurityLevelCombo.SelectedIndex < 0
            ? _screen.MinSecurityLevel
            : SecurityLevelCombo.SelectedIndex;

        _screen.BackgroundColor = backgroundColor;
        _screen.ShowOverlay = ShowOverlayCheck.IsChecked == true;
        _screen.OverlayColor = overlayColor;

        DialogResult = true;
        Close();
    }
}
