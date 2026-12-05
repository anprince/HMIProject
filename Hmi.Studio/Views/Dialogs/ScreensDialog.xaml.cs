using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class ScreensDialog : Window
{
    public ObservableCollection<Screen> Screens { get; } = new();
    private readonly List<Screen> _allScreens;
    private bool _committed;
    private bool _isPopulating; // 防止 SelectionChanged 递归
    private readonly IMessageDialogService _dialogService;
    public string? StartScreenId { get; private set; }

    /// <summary>新建画面时使用的默认分辨率（由调用方设置）</summary>
    public SizeD DefaultResolution { get; set; } = new(1024, 768);

    public ScreensDialog(IEnumerable<Screen> existingScreens, string? currentStartId,
        IMessageDialogService dialogService)
    {
        InitializeComponent();
        DataContext = this;
        _dialogService = dialogService;

        _allScreens = new List<Screen>(existingScreens);
        foreach (var s in _allScreens)
            Screens.Add(s);

        StartScreenId = currentStartId;

        // 构建引用 ComboBox 数据（持久化，不随选中画面变化）
        BuildRefComboItems();
    }

    public List<Screen> GetResult() => _committed ? Screens.ToList() : new List<Screen>();

    /// <summary>构建底/上层引用下拉选项（所有窗口平等可选）</summary>
    private void BuildRefComboItems()
    {
        foreach (var combo in new[] { BottomRefCombo, MiddleRefCombo, TopRefCombo })
        {
            combo.Items.Clear();
            combo.Items.Add(new ComboBoxItem { Content = "(无)", Tag = null });
        }

        foreach (var s in _allScreens.OrderBy(s => s.ScreenNumber))
        {
            foreach (var combo in new[] { BottomRefCombo, MiddleRefCombo, TopRefCombo })
                combo.Items.Add(new ComboBoxItem { Content = $"{s.ScreenNumber}. {s.Name}", Tag = s.Id });
        }
    }

    /// <summary>ListBox 选中变化 → 回填所有属性控件</summary>
    private void ScreenList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScreenList.SelectedItem is not Screen screen) return;

        _isPopulating = true;

        // 底层/中层/顶层引用
        SelectRefByScreenId(BottomRefCombo, screen.BottomScreenId);
        SelectRefByScreenId(MiddleRefCombo, screen.MiddleScreenId);
        SelectRefByScreenId(TopRefCombo, screen.TopScreenId);

        // 遮罩
        ShowOverlayCheck.IsChecked = screen.ShowOverlay;
        OverlayColorBox.Text = screen.OverlayColor?.ToString() ?? "#80000000";

        // 可见性
        UpdateFieldVisibility();

        _isPopulating = false;
    }

    private static void SelectRefByScreenId(ComboBox combo, string? screenId)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (item.Tag?.ToString() == screenId || (screenId == null && item.Tag == null))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0; // fallback to "(无)"
    }

    /// <summary>Layer 下拉切换 → 更新可见性</summary>
    private void LayerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isPopulating) return;
        // 不再使用 ScreenLayer，引用行和遮罩行始终可见
        UpdateFieldVisibility();
    }

    private void UpdateFieldVisibility()
    {
        var show = ScreenList.SelectedItem != null ? Visibility.Visible : Visibility.Collapsed;
        LblBottomRef.Visibility = show; BottomRefCombo.Visibility = show;
        LblMiddleRef.Visibility = show; MiddleRefCombo.Visibility = show;
        LblTopRef.Visibility = show; TopRefCombo.Visibility = show;
        LblOverlay.Visibility = show; OverlayRow.Visibility = show;
    }

    private void RefCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isPopulating) return;
        if (ScreenList.SelectedItem is not Screen screen) return;

        if (sender == BottomRefCombo)
            screen.BottomScreenId = (BottomRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        else if (sender == MiddleRefCombo)
            screen.MiddleScreenId = (MiddleRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        else if (sender == TopRefCombo)
            screen.TopScreenId = (TopRefCombo.SelectedItem as ComboBoxItem)?.Tag as string;
    }

    private void Overlay_Changed(object sender, RoutedEventArgs e)
    {
        if (_isPopulating) return;
        if (ScreenList.SelectedItem is not Screen screen) return;

        screen.ShowOverlay = ShowOverlayCheck.IsChecked == true;
        screen.OverlayColor = string.IsNullOrEmpty(OverlayColorBox.Text) ? null : ColorArgb.Parse(OverlayColorBox.Text);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var maxNum = Screens.Any() ? Screens.Max(s => s.ScreenNumber) : 0;
        Screens.Add(new Screen
        {
            Name = $"Window{maxNum + 1}",
            ScreenNumber = maxNum + 1,
            Width = DefaultResolution.Width,
            Height = DefaultResolution.Height
        });
        ScreenList.SelectedIndex = Screens.Count - 1;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ScreenList.SelectedItem is not Screen screen) return;

        // 删除安全：检查引用关系
        var refScreens = Screens
            .Where(s => s.Id != screen.Id &&
                        (s.BottomScreenId == screen.Id || s.MiddleScreenId == screen.Id || s.TopScreenId == screen.Id))
            .ToList();

        if (refScreens.Count > 0)
        {
            var names = string.Join("、", refScreens.Select(s => s.Name));
            var msg = $"「{screen.Name}」正被以下 {refScreens.Count} 个窗口引用：\n\n{names}\n\n" +
                      "删除后这些窗口的引用将自动清空，是否继续？";
            if (!_dialogService.ShowQuestion(msg, "删除确认"))
                return;

            foreach (var rs in refScreens)
            {
                if (rs.BottomScreenId == screen.Id) rs.BottomScreenId = null;
                if (rs.MiddleScreenId == screen.Id) rs.MiddleScreenId = null;
                if (rs.TopScreenId == screen.Id) rs.TopScreenId = null;
            }
        }

        Screens.Remove(screen);
        if (StartScreenId == screen.Id)
            StartScreenId = null;
    }

    private void SetStart_Click(object sender, RoutedEventArgs e)
    {
        if (ScreenList.SelectedItem is Screen screen)
        {
            StartScreenId = screen.Id;
            _dialogService.ShowInfo($"已将「{screen.Name}」设为起始画面", "提示");
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var dupes = Screens.GroupBy(s => s.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
        {
            _dialogService.ShowWarning($"画面名称重复: {string.Join(", ", dupes)}", "校验错误");
            return;
        }
        _committed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
