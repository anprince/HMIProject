using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Runtime.Views.Controls;

namespace Hmi.Runtime.Views;

/// <summary>
/// 运行端「点击」门面（MCP / 脚本用）：列控件、按控件点、按坐标点。
/// </summary>
/// <remarks>
/// <para>
/// 两种点击方式各验一层，缺一不可：
/// <list type="bullet">
/// <item><c>invoke</c>（默认）：直接派发元素自己的事件（按钮 → <c>Click</c>，其它 → 左键按下+抬起）。
/// 验的是**控件接线**对不对，不动鼠标、不要求前台，可无人值守。</item>
/// <item><c>input</c>：在元素屏幕中心发真实鼠标点击。验的是**命中测试/Z 序/遮罩拦截**，
/// 需要运行端在前台（否则会把点击打到别的程序上，必须硬拒）。</item>
/// </list>
/// </para>
/// <para>
/// 两条路都**不绕过任何闸门**：触发的就是操作员点下去时那一套处理器，
/// 写值走 <c>PerformWrite</c>（用户权限/写入抑制），导航走 <c>NavigateTo</c>（画面安全级别），
/// 弹窗走 <c>OpenPopup</c>。因此点击按"写运行时"权限管理。
/// </para>
/// </remarks>
public partial class MainWindow
{
    /// <summary>`list_widgets` 的一行。</summary>
    internal sealed record AutomationWidgetInfo(
        string Id, string Type, string Name,
        double X, double Y, double Width, double Height,
        bool Clickable, string? BindingKey,
        string Layer, string ScreenId, string ScreenName,
        string? Text = null, string? TextKey = null);

    /// <summary>`click_widget` / `click_at` 的结果（含点击前后的画面/弹窗差异，供调用方判断"有没有生效"）。</summary>
    internal sealed record AutomationClickResult(
        bool Ok, string? Error,
        string? WidgetId, string? WidgetType, string? WidgetName,
        string? HitType, string Mode,
        string? ScreenBefore, string? ScreenAfter,
        int PopupCountBefore, int PopupCountAfter)
    {
        internal bool Navigated => !string.Equals(ScreenBefore, ScreenAfter, StringComparison.Ordinal);

        internal bool PopupOpened => PopupCountAfter > PopupCountBefore;
    }

    // ─── 列控件 ───

    /// <summary>列出当前可见画面（主画面 + 分层 + 可选弹窗）的控件，供 agent 选点击目标。</summary>
    internal IReadOnlyList<AutomationWidgetInfo> AutomationListWidgets(string? screenKey, bool includePopups,
        out string? error)
    {
        error = null;

        Screen? filter = null;
        if (!string.IsNullOrWhiteSpace(screenKey))
        {
            try
            {
                filter = AutomationResolveScreen(screenKey);
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                return Array.Empty<AutomationWidgetInfo>();
            }

            // 只有正在显示的画面才有渲染元素与视口坐标；别的画面返回空列表会被误读成"这页没有控件"
            if (!IsScreenVisible(filter.Id))
            {
                error = $"画面 [{filter.Name}] 当前未显示：list_widgets 只列当前可见画面" +
                        "（先用 navigate 切到该画面；弹窗内容在弹窗打开后才可见）";
                return Array.Empty<AutomationWidgetInfo>();
            }
        }

        var owner = BuildWidgetOwnerMap(includePopups);
        var list = new List<AutomationWidgetInfo>();

        foreach (var (actual, widget) in EnumerateVisibleWidgetsOnce())
        {
            if (!owner.TryGetValue(widget.Id, out var meta))
                meta = ("screen", _currentMainScreen.Id, _currentMainScreen.Name);

            if (meta.Layer == "popup" && !includePopups) continue;
            if (filter != null && !string.Equals(meta.ScreenId, filter.Id, StringComparison.Ordinal)) continue;

            var bounds = GetBoundsInHost(actual);
            var (text, textKey) = WidgetTextProbe.Read(actual, widget);
            list.Add(new AutomationWidgetInfo(
                widget.Id,
                _widgetRegistry.GetDiscriminator(widget) ?? widget.GetType().Name,
                string.IsNullOrEmpty(widget.Name) ? widget.Id : widget.Name,
                bounds.X, bounds.Y, bounds.Width, bounds.Height,
                WidgetClickPlanner.IsClickable(widget),
                (widget as IHasDataBinding)?.GetBindingKey(),
                meta.Layer, meta.ScreenId, meta.ScreenName,
                text, textKey));
        }

        return list;
    }

    /// <summary>该画面当前是否正被显示（主画面 / 分层 / 打开中的弹窗）。</summary>
    private bool IsScreenVisible(string screenId)
    {
        if (string.Equals(_currentMainScreen.Id, screenId, StringComparison.Ordinal)) return true;
        if (string.Equals(_currentBottomScreen?.Id, screenId, StringComparison.Ordinal)) return true;
        if (string.Equals(_currentMiddleScreen?.Id, screenId, StringComparison.Ordinal)) return true;
        if (string.Equals(_currentTopScreen?.Id, screenId, StringComparison.Ordinal)) return true;
        if (string.Equals(_keypad.ActiveSurface?.SourceScreen?.Id, screenId, StringComparison.Ordinal)) return true;

        return _popups.Any(p => string.Equals(p.ScreenId, screenId, StringComparison.Ordinal));
    }

    /// <summary>控件 Id → （图层, 所属画面）。组容器子控件靠 <c>Screen.EnumerateWidgets</c> 一起覆盖。</summary>
    private Dictionary<string, (string Layer, string ScreenId, string ScreenName)> BuildWidgetOwnerMap(bool includePopups)
    {
        var map = new Dictionary<string, (string Layer, string ScreenId, string ScreenName)>(StringComparer.Ordinal);

        void Tag(Screen? screen, string layer)
        {
            if (screen == null) return;
            foreach (var widget in Screen.EnumerateWidgets(new[] { screen }))
                map[widget.Id] = (layer, screen.Id, screen.Name);
        }

        Tag(_currentMainScreen, "screen");
        Tag(_currentBottomScreen, "bottom");
        Tag(_currentMiddleScreen, "middle");
        Tag(_currentTopScreen, "top");

        if (includePopups && _project != null)
        {
            foreach (var popup in _popups)
                Tag(_project.FindScreen(popup.ScreenId), "popup");
        }

        if (_keypad.ActiveSurface?.SourceScreen is { } keypadScreen)
            Tag(keypadScreen, "keypad");

        return map;
    }

    /// <summary>遍历"画面宿主 + 弹窗内容"里的控件（弹窗内容不随 ScreenHost 遍历，见 Popups 注释）。</summary>
    private IEnumerable<(FrameworkElement Actual, Widget Widget)> EnumerateVisibleWidgetsOnce()
    {
        foreach (var root in VisibleRenderRoots())
        {
            foreach (var item in EnumerateWidgets(root))
                yield return item;
        }
    }

    // ─── 按控件点击 ───

    /// <summary>点击指定控件（Id 精确 / Name 大小写不敏感；重名报错并给出候选 Id）。</summary>
    internal AutomationClickResult AutomationClickWidget(string widgetKey, string? mode)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "invoke" : mode.Trim().ToLowerInvariant();
        if (normalizedMode is not ("invoke" or "input"))
            return Fail($"mode 只支持 invoke / input，收到 '{mode}'");

        var target = FindClickTarget(widgetKey, out var resolveError);
        if (target == null) return Fail(resolveError ?? "找不到点击目标");

        var (widget, element) = target.Value;

        var before = ClickSnapshot();

        if (normalizedMode == "input")
        {
            if (!TrySendRealClick(element, out var inputError)) return Fail(inputError ?? "真实点击失败");
        }
        else
        {
            DispatchGesture(element);
        }

        return BuildResult(widget, element, normalizedMode, before);
    }

    /// <summary>
    /// 按坐标点击：先做真实命中测试（弹窗层优先），再对命中的元素派发点击。
    /// </summary>
    /// <param name="space">
    /// "screen"（默认）= 画面设计坐标，与 <c>list_widgets</c> 的输出一致；
    /// "viewport" = 窗口客户区坐标。<paramref name="x"/>/<paramref name="y"/> 一律是同一个坐标系，
    /// 由这里逐宿主换算——画面被 Viewbox 缩放后，三个宿主的原点与单位都不相同，不能共用一个点。
    /// </param>
    internal AutomationClickResult AutomationClickAt(double x, double y, string? space)
    {
        var isViewport = string.Equals(space, "viewport", StringComparison.OrdinalIgnoreCase);
        var point = new Point(x, y);

        Point ToHost(FrameworkElement host) => isViewport
            ? this.TranslatePoint(point, host)                      // 窗口 → 宿主局部
            : ScreenHost.TransformToVisual(host).Transform(point);   // 画面设计 → 宿主局部

        // 与 Window_TouchDown 同口径：谁在最上层谁先命中。
        // 数字小键盘（ZIndex 900）浮在弹窗与画面之上，必须最先命中，否则坐标点击会穿透到下层控件。
        IInputElement? hit = FloatingKeypadHost.InputHitTest(ToHost(FloatingKeypadHost));
        hit ??= _popups.Count > 0 ? PopupHost.InputHitTest(ToHost(PopupHost)) : null;
        hit ??= ScreenHost.InputHitTest(ToHost(ScreenHost));

        if (hit is not FrameworkElement hitElement)
        {
            return Fail($"坐标 ({x:0},{y:0}) 处没有可点击元素（空白/透明区域）");
        }

        // 命中点常是按钮内部的 TextBlock：向上找带 Widget Tag 的可交互元素；
        // 键盘按钮没有 Widget Tag，退而找最近的 ButtonBase，保证 Click 能被派发。
        var element = FindWidgetAncestor(hitElement) ?? FindButtonAncestor(hitElement) ?? hitElement;
        var widget = element.Tag as Widget;

        var before = ClickSnapshot();
        DispatchGesture(element);

        return BuildResult(widget, element, "at", before);
    }

    // ─── 内部实现 ───

    private (Widget Widget, FrameworkElement Element)? FindClickTarget(string key, out string? error)
    {
        error = null;

        var candidates = EnumerateVisibleWidgetsOnce().ToList();
        var matches = WidgetClickPlanner.Match(candidates.Select(c => c.Widget), key);

        // 同一 Id 只因树里出现两处（极少）不算重名：先按 Id 去重
        var distinct = matches.GroupBy(m => m.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();

        if (distinct.Count == 0)
        {
            error = $"找不到控件 '{key}'：先用 list_widgets 取 Id / 名称";
            return null;
        }

        if (distinct.Count > 1)
        {
            error = $"控件名 '{key}' 不唯一，请改用 Id：" + string.Join("、",
                distinct.Select(m => $"{m.Id}（{_widgetRegistry.GetDiscriminator(m) ?? m.GetType().Name}）"));
            return null;
        }

        var widget = distinct[0];

        if (!WidgetClickPlanner.IsClickable(widget))
        {
            error = $"控件 '{key}'（{_widgetRegistry.GetDiscriminator(widget) ?? widget.GetType().Name}）没有点击语义：" +
                    "它是只读显示类控件，改用 write_tag 或相应工具";
            return null;
        }

        var element = candidates.First(c => ReferenceEquals(c.Widget, widget)).Actual;
        return (widget, element);
    }

    /// <summary>派发点击：按钮走 Click，其它走左键按下+抬起。</summary>
    private static void DispatchGesture(FrameworkElement element)
    {
        switch (WidgetClickPlanner.ChooseGesture(element.GetType()))
        {
            case ClickGesture.InvokeClick:
                element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, element));
                break;

            case ClickGesture.MousePress:
                var device = Mouse.PrimaryDevice;
                var timestamp = Environment.TickCount;

                element.RaiseEvent(new MouseButtonEventArgs(device, timestamp, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                    Source = element,
                });
                element.RaiseEvent(new MouseButtonEventArgs(device, timestamp, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                    Source = element,
                });
                break;
        }
    }

    /// <summary>命中点若在按钮内部的文字/图形上，向上找带 Widget Tag 的元素。</summary>
    private static FrameworkElement? FindWidgetAncestor(FrameworkElement element)
    {
        DependencyObject? current = element;
        while (current != null)
        {
            if (current is FrameworkElement fe && fe.Tag is Widget) return fe;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>命中点若在键盘按钮内部的文字上，向上找最近的 ButtonBase（键盘按钮没有 Widget Tag）。</summary>
    private static FrameworkElement? FindButtonAncestor(FrameworkElement element)
    {
        DependencyObject? current = element;
        while (current != null)
        {
            if (current is System.Windows.Controls.Primitives.ButtonBase button) return button;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>
    /// 数字小键盘的自动化视图：是否打开、视口位置/尺寸、每个按钮的中心坐标。
    /// 键盘按钮不是 Widget，click_at 需要这份坐标才能稳定命中。
    /// </summary>
    internal object AutomationKeypadInfo()
    {
        var surface = _keypad.ActiveSurface;
        if (!_keypad.IsOpen || surface == null)
            return new { isOpen = false };

        var buttons = new List<object>();
        if (surface is ScreenKeypadSurface custom)
        {
            CollectCustomKeypadButtons(custom.ContentRoot!, buttons);
            return new
            {
                isOpen = true,
                isCustom = true,
                screenId = custom.SourceScreen?.Id,
                screenName = custom.SourceScreen?.Name,
                left = Canvas.GetLeft(surface.Root),
                top = Canvas.GetTop(surface.Root),
                width = surface.Root.ActualWidth,
                height = surface.Root.ActualHeight,
                displayText = custom.DisplayText,
                buttons,
            };
        }

        CollectKeypadButtons(surface.Root, buttons);
        return new
        {
            isOpen = true,
            isCustom = false,
            left = Canvas.GetLeft(surface.Root),
            top = Canvas.GetTop(surface.Root),
            width = surface.Root.ActualWidth,
            height = surface.Root.ActualHeight,
            buttons,
        };
    }

    private void CollectKeypadButtons(DependencyObject root, List<object> buttons)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is Button { IsVisible: true } button && button.Content is string text)
            {
                var center = button.TransformToVisual(this)
                    .Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                buttons.Add(new { text, x = center.X, y = center.Y });
            }

            CollectKeypadButtons(child, buttons);
        }
    }

    private void CollectCustomKeypadButtons(DependencyObject root, List<object> buttons)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is Button { IsVisible: true, Tag: FunctionKeyWidget key } button)
            {
                var center = button.TransformToVisual(this)
                    .Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                buttons.Add(new
                {
                    text = button.Content as string ?? key.Label,
                    action = key.Action.ToString(),
                    value = key.Value,
                    x = center.X,
                    y = center.Y,
                });
            }

            CollectCustomKeypadButtons(child, buttons);
        }
    }

    private void FlushUiEvents()
        => Dispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private (string? ScreenId, int PopupCount) ClickSnapshot()
        => (_currentMainScreen?.Id, _popups.Count);

    /// <summary>派发后组结果：把"点击前拍下的快照"和当前状态放在一起，调用方据此判断有没有生效。</summary>
    private AutomationClickResult BuildResult(Widget? widget, FrameworkElement element, string mode,
        (string? ScreenId, int PopupCount) before)
    {
        FlushUiEvents();

        if (widget == null)
        {
            // 命中遮罩等非控件元素：只能报命中元素的类型，仍如实给出前后差异
            return new AutomationClickResult(true, null, null, null, null,
                element.GetType().Name, mode,
                before.ScreenId, _currentMainScreen?.Id, before.PopupCount, _popups.Count);
        }

        return new AutomationClickResult(true, null,
            widget.Id,
            _widgetRegistry.GetDiscriminator(widget) ?? widget.GetType().Name,
            string.IsNullOrEmpty(widget.Name) ? widget.Id : widget.Name,
            element.GetType().Name, mode,
            before.ScreenId, _currentMainScreen?.Id, before.PopupCount, _popups.Count);
    }

    private static AutomationClickResult Fail(string error)
        => new(false, error, null, null, null, null, "invoke", null, null, 0, 0);

    // ─── 真实鼠标点击 ───

    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

    /// <summary>
    /// 在元素中心发送真实鼠标点击。
    /// </summary>
    /// <remarks>
    /// 三重防护，缺一不可：① 运行端必须在前台（否则点击会落到别的程序上）；
    /// ② 点击点必须落在窗口客户区内（否则会点到桌面/任务栏）；
    /// ③ 元素必须有实际尺寸。任一不满足都返回可读错误，绝不"发出去再说"。
    /// </remarks>
    private bool TrySendRealClick(FrameworkElement element, out string? error)
    {
        error = null;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            error = "运行端窗口句柄无效（窗口尚未创建）";
            return false;
        }

        if (GetForegroundWindow() != handle)
        {
            error = "运行端不在前台，未发送真实点击（避免把点击打到其它程序上）。" +
                    "请先把运行端切到前台，或改用 mode:\"invoke\"";
            return false;
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            error = "目标元素尺寸为 0（不可见或尚未布局），无法定位点击点";
            return false;
        }

        try
        {
            var center = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
            var origin = PointToScreen(new Point(0, 0));

            if (center.X < origin.X || center.Y < origin.Y
                || center.X > origin.X + ActualWidth || center.Y > origin.Y + ActualHeight)
            {
                error = $"目标元素中心 ({center.X:0},{center.Y:0}) 不在运行端窗口内（可能被滚动到可视区外）";
                return false;
            }

            SetCursorPos((int)Math.Round(center.X), (int)Math.Round(center.Y));
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            return true;
        }
        catch (Exception ex)
        {
            error = $"真实点击发送失败: {ex.Message}";
            return false;
        }
    }
}
