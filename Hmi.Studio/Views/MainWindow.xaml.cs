using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels;
using Hmi.Studio.ViewModels.Commands;

namespace Hmi.Studio.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly IDesignCanvasService _canvasService;
    private readonly IWindowLayoutService _layoutService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IPanelRegistry _panelRegistry;

    public MainWindow(MainWindowViewModel viewModel, IDesignCanvasService canvasService,
        IWindowLayoutService layoutService, IFileDialogService fileDialogService,
        IPanelRegistry panelRegistry)
    {
        InitializeComponent();
        _vm = viewModel;
        _canvasService = canvasService;
        _layoutService = layoutService;
        _fileDialogService = fileDialogService;
        _panelRegistry = panelRegistry;
        DataContext = _vm;

        // 初始化 AvalonDock 主题（同时订阅主题切换事件）
        _layoutService.ApplyInitialTheme();

        // 监听画布刷新请求（来自 ViewModel）
        _vm.CanvasRefreshRequested += () => _canvasService.RefreshCanvas();

        // 启动时：附加服务 + 保存默认布局 + 弹出方案列表
        this.Loaded += (_, _) =>
        {
            _layoutService.Attach(DockManager, _vm);
            _canvasService.Attach(DesignCanvas, AdornerCanvas, _vm);

            _layoutService.SaveDefaultLayoutReference();
            // 延迟加载保存的布局；随后重新插入插件面板并生成插件菜单
            // （此时 Prism 模块已完成 OnInitialized，插件已注册到 IPanelRegistry）
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _layoutService.LoadLayout();
                // 旧布局可能不含插件面板，加载后再重新插入，避免被整体覆盖抹掉
                _layoutService.EnsurePluginPanelsExist();
                // 插件已注册，动态生成"窗口"下拉里的插件面板菜单入口
                BuildPluginMenuItems();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
            // 弹出方案列表（命令行已指定工程时不弹：它是模态窗，无人值守启动下会一直挡在
            // 界面前等人点，与自动化/联机调试场景冲突）
            if (!App.HasStartupProjectPath)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _vm.OpenSolutionListCommand.Execute(null);
                }), System.Windows.Threading.DispatcherPriority.Loaded);

                // 交互式启动（无命令行工程）也要给出就绪信号：此时 shell 已上屏、没有待加载的工程，
                // 对 CLI 而言就是「可以连了」。带工程启动时由 OpenProjectFromPathAsync 在加载完成后标记。
                Hmi.Automation.AutomationTokenFile.MarkReady(Hmi.Automation.AutomationRoles.Studio, null);
            }
        };

        // 用 PreviewKeyDown（隧道事件）而非 KeyDown（冒泡）：确保在子控件
        // （属性面板 TextBox 等）拦截 Delete 之前，窗口先捕获到快捷键。
        this.PreviewKeyDown += OnKeyDown;

        // 无边框窗口任务栏适配
        SourceInitialized += (s, e) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var source = System.Windows.Interop.HwndSource.FromHwnd(handle);
            source?.AddHook(WndProc);
        };

        // PropertyGrid 属性值改变 → UndoRedo 管道
        PropertyGridControl.PropertyValueChanging += (s, e) =>
        {
            var widget = _vm.PropertyPanel.CurrentWidget;
            if (widget == null || !typeof(Widget).IsAssignableFrom(e.PropertyInfo.DeclaringType!)) return;

            var cmd = new PropertyChangeCommand<object?>(widget, e.PropertyInfo, e.OldValue, e.NewValue);
            _vm.UndoRedo.Execute(cmd);
            _canvasService.RefreshCanvas();
            PropertyGridControl.Refresh();
            e.Handled = true;
        };
    }

    /// <summary>PropertyGrid 文件浏览请求 → IFileDialogService 处理</summary>
    private void OnFileBrowseRequested(object sender, FileBrowseEventArgs e)
    {
        e.SelectedPath = _fileDialogService.ShowOpenFileDialog(e.Filter, "选择文件",
            string.IsNullOrEmpty(e.FileName) ? null : System.IO.Path.GetDirectoryName(e.FileName));
    }

    /// <summary>PropertyGrid 变量选择请求 → 弹出 TagPickerDialog（按分组筛选）</summary>
    private void OnTagPickerRequested(object sender, TagPickerEventArgs e)
    {
        var dlg = new Views.Dialogs.TagPickerDialog(_vm.TagGroups, e.CurrentTag)
        {
            Owner = this,
        };
        if (dlg.ShowDialog() == true)
            e.SelectedTag = dlg.SelectedTag;
        e.Handled = true;
    }

    /// <summary>
    /// 属性面板 LangKey 编辑器的"＋"：把建议 Key 写进工程每种语言的空词条，再回填控件的 *Key 属性。
    /// 属性回填走 <c>PropertyItem.Value</c>，与普通属性编辑同一条 Undo/脏标记通道。
    /// </summary>
    private void OnLanguageKeyCreateRequested(object sender, LanguageKeyCreateEventArgs e)
    {
        var project = _vm.Project;
        if (project == null) return;

        if (project.Languages == null || project.Languages.Count == 0)
        {
            project.Languages = new Dictionary<string, string>
            {
                ["zh"] = "{}",
                ["en"] = "{}",
            };
        }

        foreach (var lang in project.Languages.Keys.ToList())
            project.Languages[lang] = AddTranslationEntry(project.Languages[lang], e.Key);

        _vm.RefreshLanguageOptions();
        e.Item.Value = e.Key;
        _vm.MarkDirty();
        e.Handled = true;
        _vm.Log($"新建词条: {e.Key}（各语言待填译文）");
    }

    /// <summary>在语言 JSON 里补一条空词条（已存在则保留原译文）。</summary>
    private static string AddTranslationEntry(string? json, string key)
    {
        Dictionary<string, string> map;
        try
        {
            map = string.IsNullOrWhiteSpace(json)
                ? new Dictionary<string, string>()
                : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                  ?? new Dictionary<string, string>();
        }
        catch (System.Text.Json.JsonException)
        {
            map = new Dictionary<string, string>();
        }

        map.TryAdd(key, "");
        return System.Text.Json.JsonSerializer.Serialize(map);
    }

    // ═══════════════════════════════════════════
    //  工程树事件
    // ═══════════════════════════════════════════

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ViewModels.ProjectTreeNode node)
        {
            if (node.NodeType == "Screen" && node.Tag is Screen screen)
            {
                _vm.EditingScreen = screen;
                _vm.Log($"切换到画面: {screen.Name}");
            }
            else if (node.NodeType == "Widget" && node.Tag is Widget widget)
            {
                // 找到该控件所属的画面，必要时切换
                var parentScreen = _vm.Project?.Screens.FirstOrDefault(s => s.Widgets.Contains(widget));
                if (parentScreen != null)
                {
                    if (parentScreen != _vm.CurrentScreen)
                        _vm.EditingScreen = parentScreen;
                    _vm.SelectWidget(widget);
                }
            }
        }
    }

    private void ProjectTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeView tv) return;
        if (tv.SelectedItem is not ViewModels.ProjectTreeNode node) return;

        if (node.NodeType == "Script" && node.Tag is ScriptDef script)
        {
            _vm.OpenScriptEditor(script);
            e.Handled = true;
        }
        else if (node.NodeType == "Scripts")
        {
            _vm.OpenScriptEditor(null);
            e.Handled = true;
        }
    }

    private void Menu_ScriptEditor_Click(object sender, RoutedEventArgs e)
    {
        _vm.OpenScriptEditor(null);
        ClosePopup(sender, e);
    }

    private void TreeView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not TreeView tv || tv.ContextMenu is not ContextMenu cm) return;

        // 找到右键点击的实际节点（不只是已选中的）
        var clickedTvi = FindTreeViewItem(e.OriginalSource as DependencyObject);
        var clickedNode = clickedTvi?.DataContext as ViewModels.ProjectTreeNode;

        // 更新选中状态到右键点击的节点
        if (clickedNode != null)
        {
            _vm.ProjectTree.SelectedNode = clickedNode;
            clickedTvi!.IsSelected = true;
        }

        var node = clickedNode ?? tv.SelectedItem as ViewModels.ProjectTreeNode;
        bool isScreen = node?.Tag is Screen;
        bool isWidget = node?.Tag is Widget;
        bool isScreensParent = node?.NodeType == "Screens";
        bool isDevice = node?.Tag is DeviceConfig;
        bool isDevicesParent = node?.NodeType == "Devices";
        bool isTagGroup = node?.Tag is TagGroup;
        bool isTag = node?.Tag is Tag;
        bool isTagsParent = node?.NodeType == "Tags";
        bool isAlarmGroup = node?.Tag is AlarmGroup;
        bool isAlarm = node?.Tag is AlarmDef;
        bool isAlarmsParent = node?.NodeType == "Alarms";

        foreach (var obj in cm.Items)
        {
            if (obj is Separator sep)
            {
                sep.Visibility =
                    (sep.Name == "ctxWidgetSep" && isWidget) ||
                    (sep.Name == "ctxScreenSep1" && isScreen) ||
                    (sep.Name == "ctxScreenSep2" && isScreen) ||
                    (sep.Name == "ctxDeviceSep" && (isDevice || isDevicesParent)) ||
                    (sep.Name == "ctxTagGroupSep" && (isTagGroup || isTagsParent)) ||
                    (sep.Name == "ctxTagSep" && (isTag || isTagsParent)) ||
                    (sep.Name == "ctxAlarmGroupSep" && (isAlarmGroup || isAlarmsParent)) ||
                    (sep.Name == "ctxAlarmSep" && (isAlarm || isAlarmsParent))
                        ? Visibility.Visible : Visibility.Collapsed;
                continue;
            }
            if (obj is not MenuItem item) continue;
            var header = item.Header?.ToString();
            item.Visibility = header switch
            {
                "新建窗口" => (isScreensParent || isScreen) ? Visibility.Visible : Visibility.Collapsed,
                "属性" or "设为起始" or "复制窗口" or "上移" or "下移" => isScreen ? Visibility.Visible : Visibility.Collapsed,
                "删除窗口" => isScreen ? Visibility.Visible : Visibility.Collapsed,
                "复制控件" or "删除控件" => isWidget ? Visibility.Visible : Visibility.Collapsed,
                "新建设备" or "复制设备" or "删除设备" => (isDevice || isDevicesParent) ? Visibility.Visible : Visibility.Collapsed,
                "新建变量分组" or "复制变量分组" or "删除变量分组" => (isTagGroup || isTagsParent) ? Visibility.Visible : Visibility.Collapsed,
                "新建变量" or "复制变量" or "删除变量" => (isTag || isTagsParent) ? Visibility.Visible : Visibility.Collapsed,
                "新建报警分组" or "复制报警分组" or "删除报警分组" => (isAlarmGroup || isAlarmsParent) ? Visibility.Visible : Visibility.Collapsed,
                "新建报警" or "复制报警" or "删除报警" => (isAlarm || isAlarmsParent) ? Visibility.Visible : Visibility.Collapsed,
                _ => Visibility.Collapsed
            };
        }
    }

    private void Menu_NewScreen_Click(object sender, RoutedEventArgs e) => _vm.AddNewScreenCommand.Execute(null);
    private void Menu_ScreenProperty_Click(object sender, RoutedEventArgs e) => _vm.OpenScreenPropertyCommand.Execute(null);
    private void Menu_DuplicateScreen_Click(object sender, RoutedEventArgs e) => _vm.DuplicateScreenCommand.Execute(null);
    private void Menu_DeleteScreen_Click(object sender, RoutedEventArgs e) => _vm.DeleteCurrentScreenCommand.Execute(null);
    private void Menu_SetStartScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ProjectTree.SelectedNode?.Tag is Screen screen)
            _vm.SetStartScreenCommand.Execute(screen);
    }
    private void Menu_MoveUp_Click(object sender, RoutedEventArgs e) => _vm.MoveScreenUpCommand.Execute(null);
    private void Menu_MoveDown_Click(object sender, RoutedEventArgs e) => _vm.MoveScreenDownCommand.Execute(null);

    /// <summary>工程树 Widget 节点右键 → 复制控件</summary>
    private void Menu_CopyTreeWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ProjectTree.SelectedNode?.Tag is not Widget widget) return;
        // 切换到该控件所属的画面
        var parentScreen = _vm.Project?.Screens.FirstOrDefault(s => s.Widgets.Contains(widget));
        if (parentScreen != null && parentScreen != _vm.CurrentScreen)
            _vm.EditingScreen = parentScreen;
        _vm.SelectWidget(widget);
        _vm.CopyWidgetsCommand.Execute(null);
    }

    /// <summary>工程树 Widget 节点右键 → 删除控件</summary>
    private void Menu_DeleteTreeWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ProjectTree.SelectedNode?.Tag is not Widget widget) return;
        var parentScreen = _vm.Project?.Screens.FirstOrDefault(s => s.Widgets.Contains(widget));
        if (parentScreen != null && parentScreen != _vm.CurrentScreen)
            _vm.EditingScreen = parentScreen;
        _vm.SelectWidget(widget);
        _vm.DeleteWidgetCommand.Execute(null);
    }

    // ═══════════════════════════════════════════
    //  工程树右键 → 设备 / 变量 / 报警 增删复制
    // ═══════════════════════════════════════════

    private void Menu_AddDevice_Click(object sender, RoutedEventArgs e) => _vm.AddDeviceCommand.Execute(null);
    private void Menu_DuplicateDevice_Click(object sender, RoutedEventArgs e) => _vm.DuplicateDeviceCommand.Execute(null);
    private void Menu_DeleteDevice_Click(object sender, RoutedEventArgs e) => _vm.DeleteDeviceCommand.Execute(null);

    private void Menu_AddTagGroup_Click(object sender, RoutedEventArgs e) => _vm.AddTagGroupCommand.Execute(null);
    private void Menu_DuplicateTagGroup_Click(object sender, RoutedEventArgs e) => _vm.DuplicateTagGroupCommand.Execute(null);
    private void Menu_DeleteTagGroup_Click(object sender, RoutedEventArgs e) => _vm.DeleteTagGroupCommand.Execute(null);

    private void Menu_AddTag_Click(object sender, RoutedEventArgs e) => _vm.AddTagCommand.Execute(null);
    private void Menu_DuplicateTag_Click(object sender, RoutedEventArgs e) => _vm.DuplicateTagCommand.Execute(null);
    private void Menu_DeleteTag_Click(object sender, RoutedEventArgs e) => _vm.DeleteTagCommand.Execute(null);

    private void Menu_AddAlarmGroup_Click(object sender, RoutedEventArgs e) => _vm.AddAlarmGroupCommand.Execute(null);
    private void Menu_DuplicateAlarmGroup_Click(object sender, RoutedEventArgs e) => _vm.DuplicateAlarmGroupCommand.Execute(null);
    private void Menu_DeleteAlarmGroup_Click(object sender, RoutedEventArgs e) => _vm.DeleteAlarmGroupCommand.Execute(null);

    private void Menu_AddAlarm_Click(object sender, RoutedEventArgs e) => _vm.AddAlarmCommand.Execute(null);
    private void Menu_DuplicateAlarm_Click(object sender, RoutedEventArgs e) => _vm.DuplicateAlarmCommand.Execute(null);
    private void Menu_DeleteAlarm_Click(object sender, RoutedEventArgs e) => _vm.DeleteAlarmCommand.Execute(null);

    // ═══════════════════════════════════════════
    //  键盘快捷键
    // ═══════════════════════════════════════════

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        // 当键盘焦点在文本输入控件（TextBox / 可编辑 ComboBox / PasswordBox）时，
        // 不处理 Delete 等编辑键，避免误删控件、干扰用户输入。
        if (e.Key == Key.Delete && IsTextEditingFocused())
            return;

        var ctrl = (e.KeyboardDevice.Modifiers & ModifierKeys.Control) != 0;
        var shift = (e.KeyboardDevice.Modifiers & ModifierKeys.Shift) != 0;

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z: _vm.UndoCommand.Execute(null); e.Handled = true; break;
                case Key.Y: _vm.RedoCommand.Execute(null); e.Handled = true; break;
                case Key.S: _vm.SaveProjectCommand.Execute(null); e.Handled = true; break;
                case Key.N: _vm.NewProjectCommand.Execute(null); e.Handled = true; break;
                case Key.C: _vm.CopyWidgetsCommand.Execute(null); e.Handled = true; break;
                case Key.V: _vm.PasteWidgetsCommand.Execute(null); e.Handled = true; break;
                case Key.A: _vm.SelectAllCommand.Execute(null); e.Handled = true; break;
                case Key.D0: _canvasService.ResetZoom(); e.Handled = true; break;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Delete: _vm.DeleteWidgetCommand.Execute(null); e.Handled = true; break;
                case Key.F1: _vm.OpenHelpCommand.Execute(null); e.Handled = true; break;
                case Key.F5: _vm.TestRunCommand.Execute(null); e.Handled = true; break;

                case Key.Left:  _canvasService.NudgeSelected(-(shift ? 10 : 1), 0); e.Handled = true; break;
                case Key.Right: _canvasService.NudgeSelected(shift ? 10 : 1, 0); e.Handled = true; break;
                case Key.Up:    _canvasService.NudgeSelected(0, -(shift ? 10 : 1)); e.Handled = true; break;
                case Key.Down:  _canvasService.NudgeSelected(0, shift ? 10 : 1); e.Handled = true; break;
            }
        }
    }

    /// <summary>当前键盘焦点是否在文本输入控件上（用于避免删除控件时误伤输入框）</summary>
    private static bool IsTextEditingFocused()
    {
        var focused = Keyboard.FocusedElement;
        return focused is System.Windows.Controls.TextBox
               || focused is System.Windows.Controls.PasswordBox
               || (focused is System.Windows.Controls.ComboBox cb && cb.IsEditable);
    }

    // ═══════════════════════════════════════════
    //  工具箱拖拽 → 画布放置
    // ═══════════════════════════════════════════

    private Point _toolboxDragStart;
    private bool _toolboxDragValid;

    private void Toolbox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // 点击在滚动条区域时直接放行，让 ScrollBar 自身接管拖动，避免中断 Thumb 跟踪
        if (HitsScrollBar(e.OriginalSource as DependencyObject)) return;
        _toolboxDragStart = e.GetPosition(null);
        // 仅当点击来源是 TreeViewItem 时才允许拖拽（排除滚动条等 chrome 误触发）
        _toolboxDragValid = sender is TreeView tv
            && IsTreeViewItemDescendant(tv.InputHitTest(e.GetPosition(tv)) as DependencyObject);
    }

    /// <summary>向上遍历可视化树，查找 TreeViewItem（用于右键点击判断）</summary>
    private static TreeViewItem? FindTreeViewItem(DependencyObject? item)
    {
        while (item != null)
        {
            if (item is TreeViewItem tvi) return tvi;
            item = VisualTreeHelper.GetParent(item);
        }
        return null;
    }

    /// <summary>向上遍历可视化树，判断元素是否为 TreeViewItem 的后代</summary>
    private static bool IsTreeViewItemDescendant(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is TreeViewItem) return true;
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    /// <summary>向上遍历可视化树，判断元素是否命中滚动条（ScrollBar）区域</summary>
    private static bool HitsScrollBar(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is ScrollBar) return true;
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private void Toolbox_MouseMove(object sender, MouseEventArgs e)
    {
        // 拖动发生在滚动条区域时直接放行，避免 DragDrop 中断 ScrollBar 的 Thumb 拖动
        if (HitsScrollBar(e.OriginalSource as DependencyObject)) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(null);
        var diff = _toolboxDragStart - pos;

        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance
         || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            if (sender is TreeView tv && _toolboxDragValid && tv.SelectedItem is WidgetSchema schema)
            {
                var data = new DataObject();
                data.SetData("WidgetType", schema.WidgetType.FullName);
                DragDrop.DoDragDrop(tv, data, DragDropEffects.Copy);
            }
        }
    }

    private void Canvas_Drop(object sender, DragEventArgs e)
    {
        var schema = _canvasService.TryGetDropSchema(e);
        if (schema != null)
        {
            var pt = e.GetPosition(DesignCanvas);
            _vm.SelectWidget(null);
            _vm.AddWidget(schema, _vm.SnapValue(pt.X), _vm.SnapValue(pt.Y));
        }
    }

    private void Canvas_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent("WidgetType"))
            e.Effects = DragDropEffects.Copy;
    }

    // ═══════════════════════════════════════════
    //  画布交互（委托给 IDesignCanvasService）
    // ═══════════════════════════════════════════

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _canvasService.HandleMouseDown(e.GetPosition(DesignCanvas), Keyboard.Modifiers);
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        _canvasService.HandleMouseMove(e.GetPosition(DesignCanvas), Keyboard.Modifiers,
            e.LeftButton == MouseButtonState.Pressed);
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _canvasService.HandleMouseUp(e.GetPosition(DesignCanvas));
    }

    /// <summary>画布右键 → 命中控件则弹出控件菜单，未命中则使用默认菜单</summary>
    private void Canvas_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(DesignCanvas);
        var hit = _vm.HitTest(pos.X, pos.Y);

        if (hit != null)
        {
            // 选中该控件（若尚未选中）
            if (!_vm.SelectedWidgets.Contains(hit))
                _vm.SelectWidget(hit);

            // 构建控件右键菜单
            var cm = new ContextMenu();
            var propertyItem = new MenuItem { Header = "属性(_P)" };
            propertyItem.Click += (s, args) => _layoutService.ShowPropertyPanel();
            var copyItem = new MenuItem { Header = "复制(_C)" };
            copyItem.Click += (s, args) => _vm.CopyWidgetsCommand.Execute(null);
            var deleteItem = new MenuItem { Header = "删除(_D)" };
            deleteItem.Click += (s, args) => _vm.DeleteWidgetCommand.Execute(null);
            cm.Items.Add(propertyItem);
            cm.Items.Add(copyItem);
            cm.Items.Add(deleteItem);
            cm.IsOpen = true;
            e.Handled = true;
        }
        // 未命中控件 → 不处理，让默认 CanvasEmptyContextMenu 显示
    }

    private void CanvasScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        e.Handled = true;
        _canvasService.HandleMouseWheel(e.Delta, e.GetPosition(DesignCanvas), CanvasScroller);
    }

    // ═══════════════════════════════════════════
    //  主题切换
    // ═══════════════════════════════════════════

    private void ThemeToggle_Click(object sender, RoutedEventArgs e) => Hmi.Controls.ThemeManager.SwitchTheme();

    // ═══════════════════════════════════════════
    //  自定义标题栏
    // ═══════════════════════════════════════════

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            DragMove();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (btnMaximize == null) return;
        var iconMax = btnMaximize.Template.FindName("iconMax", btnMaximize) as FrameworkElement;
        var iconRestore = btnMaximize.Template.FindName("iconRestore", btnMaximize) as FrameworkElement;
        if (iconMax == null || iconRestore == null) return;

        iconMax.Visibility = WindowState == WindowState.Maximized ? Visibility.Collapsed : Visibility.Visible;
        iconRestore.Visibility = WindowState == WindowState.Maximized ? Visibility.Visible : Visibility.Collapsed;
    }

    // ═══════════════════════════════════════════
    //  「文件 → 最近打开方案」子菜单
    // ═══════════════════════════════════════════

    /// <summary>悬停即展开（模板换过之后，WPF 原生菜单那套 hover 语义不再生效，这里显式处理）。</summary>
    private void MenuRecent_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is MenuItem item && item.IsEnabled)
            item.IsSubmenuOpen = true;
    }

    private void MenuRecent_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not MenuItem item) return;

        // MenuItem 的默认行为是"点击切换"：悬停已经展开后再点一下会收起来，
        // 用户感觉是"点不动"。这里统一成"点击只展开"。
        item.IsSubmenuOpen = true;
        e.Handled = true;
    }

    private void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        // 命令由 MenuItem 在 Click 之后自己执行：这里延后一拍再收弹层，
        // 否则先拆掉 Popup 有可能连命令一起丢掉。
        Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() => ClosePopup(sender, e)));
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        // 失焦时弹层还挂在最上层会很别扭（StaysOpen=True 后没人替我们关了）
        if (popupFile.IsOpen) popupFile.IsOpen = false;
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // popupFile 用的是 StaysOpen=True（原因见 XAML 注释），"点空白关闭"由这里兜底。
        // 点弹层内部不会走到这里——弹层在独立 HWND 里。点 btnFile 要放行，
        // 否则 ToggleButton 的"展开/收起"会被先关一次再重新打开。
        if (!popupFile.IsOpen) return;
        if (e.OriginalSource is DependencyObject source && IsInside(source, btnFile)) return;

        popupFile.IsOpen = false;
    }

    /// <summary>沿可视树/逻辑树判断 <paramref name="node"/> 是否位于 <paramref name="ancestor"/> 之内。</summary>
    private static bool IsInside(DependencyObject? node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = node is Visual
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return false;
    }

    private void ClosePopup(object sender, RoutedEventArgs e)
    {
        popupFile.IsOpen = false;
        // 子菜单是独立 HWND，父级关了它不会自己收，必须显式收起
        if (menuRecent != null) menuRecent.IsSubmenuOpen = false;
        popupEdit.IsOpen = false;
        popupProject.IsOpen = false;
        popupHelp.IsOpen = false;
        popupWindow.IsOpen = false;
    }

    // ═══════════════════════════════════════════
    //  窗口关闭（提示保存）
    // ═══════════════════════════════════════════

    private async void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_vm.IsDirty)
        {
            var result = MessageBox.Show(
                "工程有未保存的修改，是否保存后再退出？\n\n选择「是」保存并退出\n选择「否」放弃修改并退出\n选择「取消」返回继续编辑",
                "确认退出",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                e.Cancel = true;
                await _vm.SaveProject();
                if (!_vm.IsDirty)
                {
                    _layoutService.SaveLayout();
                    Close();
                }
                return;
            }
            else if (result == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
        }
        _layoutService.SaveLayout();
    }

    // ═══════════════════════════════════════════
    //  布局 & Agent 面板菜单（委托给 IWindowLayoutService）
    // ═══════════════════════════════════════════

    private void MenuSaveLayout_Click(object sender, RoutedEventArgs e) { _layoutService.SaveLayout(); ClosePopup(sender, e); }
    private void MenuResetLayout_Click(object sender, RoutedEventArgs e) { _layoutService.ResetLayout(); ClosePopup(sender, e); }
    private void BtnAgent_Click(object sender, RoutedEventArgs e) => _layoutService.ShowAgentPanel();
    private void MenuShowAgent_Click(object sender, RoutedEventArgs e) { _layoutService.ShowAgentPanel(); ClosePopup(sender, e); }

    /// <summary>将注册表中的插件面板注入到"窗口"下拉菜单（在 AI Agent 项之后）</summary>
    private void BuildPluginMenuItems()
    {
        var plugins = _panelRegistry.GetAll();
        var withMenu = plugins.Where(p => !string.IsNullOrEmpty(p.MenuLabel)).ToList();
        if (withMenu.Count == 0) return;

        WindowMenuPluginSeparator.Visibility = Visibility.Visible;
        foreach (var plugin in withMenu)
        {
            var item = new MenuItem { Header = plugin.MenuLabel };
            var contentId = plugin.ContentId;
            item.Click += (s, e) => { _layoutService.ShowPanel(contentId); ClosePopup(s, e); };
            WindowMenuPanel.Children.Insert(
                WindowMenuPanel.Children.IndexOf(WindowMenuPluginSeparator), item);
        }
    }

    // ═══════════════════════════════════════════
    //  无边框窗口任务栏适配（Win32 互操作，纯 View 层）
    // ═══════════════════════════════════════════

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg == WM_GETMINMAXINFO)
        {
            var mmi = System.Runtime.InteropServices.Marshal.PtrToStructure<MINMAXINFO>(lParam);
            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var monitorInfo = new MONITORINFO();
            monitorInfo.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(monitorInfo);
            NativeMethods.GetMonitorInfo(monitor, ref monitorInfo);

            mmi.ptMaxPosition.x = monitorInfo.rcWork.Left - monitorInfo.rcMonitor.Left;
            mmi.ptMaxPosition.y = monitorInfo.rcWork.Top - monitorInfo.rcMonitor.Top;
            mmi.ptMaxSize.x = monitorInfo.rcWork.Right - monitorInfo.rcWork.Left;
            mmi.ptMaxSize.y = monitorInfo.rcWork.Bottom - monitorInfo.rcWork.Top;

            System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, true);
            handled = true;
        }
        return IntPtr.Zero;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT ptReserved; public POINT ptMaxSize; public POINT ptMaxPosition; public POINT ptMinTrackSize; public POINT ptMaxTrackSize; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    private static class NativeMethods
    {
        public const int MONITOR_DEFAULTTONEAREST = 2;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    }

    // ═══════════════════════════════════════════
    //  输出面板右键菜单
    // ═══════════════════════════════════════════

    /// <summary>复制选中日志行（无选中时复制全部），以换行分隔</summary>
    private void OutputLog_Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Parent is not ContextMenu cm
            || cm.PlacementTarget is not ListBox lb)
            return;

        var lines = new List<string>();
        if (lb.SelectedItems.Count > 0)
        {
            foreach (var item in lb.SelectedItems)
                if (item is string s) lines.Add(s);
        }
        else
        {
            foreach (var item in lb.Items)
                if (item is string s) lines.Add(s);
        }

        if (lines.Count == 0) return;

        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            _vm.Log($"已复制 {lines.Count} 条日志到剪贴板");
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制到剪贴板失败：" + ex.Message, "复制失败",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>打开 NLog 日志目录（AppContext.BaseDirectory\Logs）</summary>
    private void OutputLog_OpenLogDir_Click(object sender, RoutedEventArgs e)
    {
        var logDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Logs");
        if (!Directory.Exists(logDir))
        {
            MessageBox.Show($"日志目录不存在：\n{logDir}", "打开日志目录",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(logDir) { UseShellExecute = true };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开日志目录失败：" + ex.Message, "打开日志目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
