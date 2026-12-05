using System.Windows;
using System.Windows.Controls;
using Hmi.Core;
using Hmi.Studio.Services;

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
        OverlayColorBox.Text = screen.OverlayColor?.ToString() ?? "#80000000";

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

        _screen.ShowOverlay = ShowOverlayCheck.IsChecked == true;
        _screen.OverlayColor = string.IsNullOrEmpty(OverlayColorBox.Text) ? null : ColorArgb.Parse(OverlayColorBox.Text);

        DialogResult = true;
        Close();
    }
}
