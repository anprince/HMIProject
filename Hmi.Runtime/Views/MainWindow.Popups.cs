using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Runtime.Views;

/// <summary>
/// 运行端弹窗宿主（威纶通「弹出窗口」对象）。
/// </summary>
/// <remarks>
/// <para>
/// 弹窗内容就是工程里的一张普通画面（<see cref="PopupWindowWidget.TargetScreenId"/>），
/// 这里负责：渲染成浮动框（遮罩/标题栏/拖动/关闭按钮）→ 定位 → 接事件 → 并入轮询 → 按条件关闭。
/// </para>
/// <para>
/// 与分层画面（Bottom/Middle/Top）的关系：层是整屏、每槽位一张；弹窗是局部窗口、可多开、
/// 不占层槽位。弹窗不是 WPF 模态窗口（Kiosk 全屏下不需要真模态，且 <c>ShowDialog</c> 会阻塞 MCP 的
/// OnUi 编组——见 MainWindow.Navigation.cs 里 NavigateTo 的同款注释）。
/// </para>
/// </remarks>
public partial class MainWindow
{
    /// <summary>关闭原因——决定是否"压住"位触发，避免手动关掉后每 200ms 又被弹回来。</summary>
    private enum PopupCloseReason
    {
        /// <summary>用户主动关闭（✕ / 点击窗外）</summary>
        Manual,
        /// <summary>到点自动关闭</summary>
        AutoTimeout,
        /// <summary>位触发归零</summary>
        BitOff,
        /// <summary>切换画面 / 工程卸载</summary>
        Navigation,
        /// <summary>自动化（MCP / 脚本）关闭</summary>
        Automation,
        /// <summary>切换界面语言（弹窗内文案也要跟着换，先关掉）</summary>
        LanguageSwitch,
    }

    private sealed class PopupInstance
    {
        public required Widget Source { get; init; }
        public required string ScreenId { get; init; }
        public required FrameworkElement Frame { get; init; }
        public required Canvas Content { get; init; }
        public Border? Overlay { get; init; }
        public DateTime OpenedAt { get; init; } = DateTime.Now;

        /// <summary>是否由自动化（MCP / 脚本）打开——工程里找不到对应元件是正常的，`list_popups` 会标明来源。</summary>
        public bool FromAutomation { get; init; }
    }

    private readonly List<PopupInstance> _popups = new();

    /// <summary>
    /// 位触发被"用户主动关闭"后压在名单里：位仍为 1 时不再自动弹回，等位归零才清除。
    /// 否则 ✕ 关掉的下一个 200ms tick 立刻又弹出来，操作员会觉得关不掉。
    /// </summary>
    private readonly HashSet<string> _bitTriggerSuppressed = new(StringComparer.Ordinal);

    /// <summary>每 tick 复用的位触发候选缓冲（避免 5Hz 反复分配）。</summary>
    private readonly List<(FrameworkElement Actual, PopupWindowWidget Widget)> _bitTriggerCandidates = new();

    /// <summary>依次遍历"画面宿主 + 全部打开中的弹窗内容 + 自定义键盘内容"的渲染根。</summary>
    private IEnumerable<FrameworkElement> VisibleRenderRoots()
    {
        yield return ScreenHost;
        foreach (var popup in _popups)
            yield return popup.Content;
        if (_keypad.ActiveSurface?.ContentRoot is { } keypadRoot)
            yield return keypadRoot;
    }

    // ─── 打开 ───

    /// <summary>点击/位触发打开弹窗（同一元件已打开则幂等返回）。</summary>
    private bool OpenPopup(PopupWindowWidget widget, FrameworkElement? trigger, bool fromAutomation = false)
    {
        if (_project == null) return false;

        if (string.IsNullOrWhiteSpace(widget.TargetScreenId))
        {
            ShowStatus("弹窗元件未指定目标画面");
            return false;
        }

        var screen = _project.FindScreen(widget.TargetScreenId);
        if (screen == null)
        {
            ShowStatus($"弹窗目标画面不存在: {widget.TargetScreenId}");
            Logger.Warn("[Popup] 目标画面不存在: {ScreenId} (widget={WidgetId})",
                widget.TargetScreenId, widget.Id);
            return false;
        }

        // 已经开着 = 目标状态已达成（位触发每 200ms 都会走到这里，自动化也可能重复调用）
        if (FindOpenPopup(widget) != null) return true;

        // 画面安全级别：口径与 NavigateTo 一致，但**不弹模态登录框**
        if (screen.MinSecurityLevel > 0 && !_auth.HasSecurityLevel(screen.MinSecurityLevel))
        {
            ShowStatus($"无权打开弹窗 [{screen.Name}]: 需要安全级别 {screen.MinSecurityLevel}（请先登录）");
            Audit("PopupDenied", $"Popup denied: screen={screen.Name}, need L{screen.MinSecurityLevel}, user={_auth.CurrentUser?.Username ?? "(未登录)"}");
            return false;
        }

        if (_renderer.Render(screen, designMode: false) is not Canvas content)
        {
            Logger.Warn("[Popup] 画面渲染失败: {ScreenId}", screen.Id);
            return false;
        }

        var contentWidth = widget.PopupWidth > 0 ? widget.PopupWidth : screen.Width;
        var contentHeight = widget.PopupHeight > 0 ? widget.PopupHeight : screen.Height;

        FrameworkElement contentHost = content;
        if (Math.Abs(contentWidth - screen.Width) > 0.01 || Math.Abs(contentHeight - screen.Height) > 0.01)
        {
            // 指定了内容区尺寸且与画面尺寸不同 → 等比缩放到该尺寸（不拉伸变形）
            contentHost = new Viewbox
            {
                Width = contentWidth,
                Height = contentHeight,
                Stretch = Stretch.Uniform,
                Child = content,
            };
        }

        // 外框带 1px 边框：外框尺寸 = 内容区 + 边框 + 标题栏，保证内容区正好是 contentWidth×contentHeight
        const double frameBorder = 1;
        var frameWidth = contentWidth + frameBorder * 2;
        var frameHeight = contentHeight + (widget.ShowTitleBar ? PopupLayout.TitleBarHeight : 0) + frameBorder * 2;

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var frame = new Border
        {
            Width = frameWidth,
            Height = frameHeight,
            BorderThickness = new Thickness(frameBorder),
            CornerRadius = new CornerRadius(Math.Max(0, widget.BorderRadius)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            SnapsToDevicePixels = true,
            Child = stack,
        };
        frame.SetResourceReference(Border.BackgroundProperty, "ThemeSecondaryBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "ThemeAccentColor");
        if (widget.FrameBackgroundColor.HasValue)
            frame.Background = new SolidColorBrush(ToMediaColor(widget.FrameBackgroundColor.Value));
        if (widget.BorderColor.HasValue)
            frame.BorderBrush = new SolidColorBrush(ToMediaColor(widget.BorderColor.Value));
        if (widget.ShowShadow)
        {
            frame.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 4,
                Opacity = 0.45,
            };
        }

        if (widget.ShowTitleBar)
            stack.Children.Add(BuildPopupTitleBar(widget, screen, frame));

        stack.Children.Add(new Border
        {
            Width = contentWidth,
            Height = contentHeight,
            ClipToBounds = true,
            Child = contentHost,
        });

        // 遮罩与窗口分两个元素入宿主：遮罩铺满可视区（拦截下层输入），窗口按 ZOrder 叠在上面
        var zBase = 100 + Math.Max(0, widget.ZOrder) * 2;
        Panel.SetZIndex(frame, zBase + 1);

        Border? overlay = null;
        if (widget.DimBackground)
        {
            overlay = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = new SolidColorBrush(
                    ToMediaColor(widget.OverlayColor ?? new ColorArgb(128, 0, 0, 0))),
            };
            Panel.SetZIndex(overlay, zBase);
            if (widget.CloseOnOutsideClick)
                overlay.MouseLeftButtonUp += (_, _) => ClosePopupBySource(widget);
            PopupHost.Children.Add(overlay);
        }

        PopupHost.Children.Add(frame);

        // 定位：宿主还没有实际尺寸时（首帧）退回主画面尺寸，避免算到 0
        var hostWidth = PopupHost.ActualWidth > 0 ? PopupHost.ActualWidth : _currentMainScreen.Width;
        var hostHeight = PopupHost.ActualHeight > 0 ? PopupHost.ActualHeight : _currentMainScreen.Height;

        // 没有触发元件（自动化/脚本打开）时，"跟随元件"退化为居中——否则会算到 (0,0) 贴左上角
        var positionMode = widget.PositionMode;
        if (positionMode == PopupPositionMode.AlignToObject && trigger == null)
            positionMode = PopupPositionMode.Center;

        var anchor = positionMode == PopupPositionMode.AlignToObject
            ? GetBoundsInHost(trigger!)
            : RectD.Empty;

        var absoluteX = 0.0;
        var absoluteY = 0.0;
        if (positionMode == PopupPositionMode.Absolute)
        {
            var abs = ToHostPoint(ScreenHost, new Point(widget.AbsoluteX, widget.AbsoluteY));
            absoluteX = abs.X;
            absoluteY = abs.Y;
        }

        var position = PopupLayout.Compute(positionMode, anchor,
            frameWidth, frameHeight, hostWidth, hostHeight,
            widget.OffsetX, widget.OffsetY, absoluteX, absoluteY);
        frame.Margin = new Thickness(position.X, position.Y, 0, 0);

        var instance = new PopupInstance
        {
            Source = widget,
            ScreenId = screen.Id,
            Frame = frame,
            Content = content,
            Overlay = overlay,
            FromAutomation = fromAutomation,
        };
        _popups.Add(instance);

        // 弹窗里的控件与画面控件同样接线；数值回填由 RefreshPopups 每 200ms 做
        RegisterWidgetEvents(content);
        UpdateDisplayValues(content, _cache);

        // 弹窗画面的变量要并入扫描组，否则里面的控件永远读不到值
        RebuildPolling();

        _ = _scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenLoad, screen.Id);
        Audit("PopupOpen", $"Popup opened: screen={screen.Name}, widget={widget.Name}, trigger={widget.TriggerMode}, automation={fromAutomation}");
        return true;
    }

    /// <summary>构造标题栏：标题文字 + 可选关闭按钮 + 可选拖动。</summary>
    private FrameworkElement BuildPopupTitleBar(PopupWindowWidget widget, Screen screen, Border frame)
    {
        var bar = new Grid { Height = PopupLayout.TitleBarHeight, Cursor = Cursors.Hand };
        bar.SetResourceReference(Panel.BackgroundProperty, "ThemeChromeBackground");

        var titleText = _renderer.ResolveWidgetText(widget.Title, widget.TitleKey);
        if (string.IsNullOrWhiteSpace(titleText)) titleText = screen.Name;

        var title = new TextBlock
        {
            Text = titleText,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 36, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSecondaryText");
        bar.Children.Add(title);

        if (widget.ShowCloseButton)
        {
            var icon = new TextBlock { Text = IconGlyph.Close, FontSize = 12 };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "FASolid");
            var close = new Button
            {
                Content = icon,
                Width = 32,
                Height = PopupLayout.TitleBarHeight,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = "关闭",
            };
            close.Click += (_, _) => ClosePopupBySource(widget);
            bar.Children.Add(close);
        }

        if (widget.AllowDrag)
        {
            // 拖动 = 改外框 Margin（外框在 Grid 里以 Left/Top 对齐定位）
            var dragging = false;
            var origin = new Point();
            var marginOrigin = new Thickness();

            bar.PreviewMouseLeftButtonDown += (_, e) =>
            {
                dragging = true;
                origin = e.GetPosition(PopupHost);
                marginOrigin = frame.Margin;
                bar.CaptureMouse();
                e.Handled = true;
            };
            bar.PreviewMouseMove += (_, e) =>
            {
                if (!dragging) return;
                var current = e.GetPosition(PopupHost);
                frame.Margin = new Thickness(
                    marginOrigin.Left + (current.X - origin.X),
                    marginOrigin.Top + (current.Y - origin.Y),
                    0, 0);
            };
            bar.PreviewMouseLeftButtonUp += (_, _) =>
            {
                dragging = false;
                bar.ReleaseMouseCapture();
            };
        }

        return bar;
    }

    // ─── 关闭 ───

    /// <summary>按元件关掉它开出来的那个弹窗（✕ / 点窗外 / 遮罩点击都走这里）。</summary>
    private void ClosePopupBySource(PopupWindowWidget widget)
    {
        var instance = FindOpenPopup(widget);
        if (instance != null) ClosePopup(instance, PopupCloseReason.Manual);
    }

    private PopupInstance? FindOpenPopup(PopupWindowWidget widget)
        => _popups.FirstOrDefault(p =>
            ReferenceEquals(p.Source, widget) || string.Equals(p.Source.Id, widget.Id, StringComparison.Ordinal));

    private void ClosePopup(PopupInstance instance, PopupCloseReason reason)
    {
        if (!_popups.Remove(instance)) return;

        if (instance.Overlay != null) PopupHost.Children.Remove(instance.Overlay);
        PopupHost.Children.Remove(instance.Frame);

        if (instance.Source is PopupWindowWidget { TriggerMode: PopupTriggerMode.BitLevel } bitWidget)
        {
            // 手动/超时/自动化关闭 → 压住，等位归零再允许重开；位归零关闭 → 解除压制。
            // 不压住的话：agent/操作员刚关掉的窗口，下一个 200ms tick 就被位=1 又弹回来。
            if (reason is PopupCloseReason.Manual or PopupCloseReason.AutoTimeout or PopupCloseReason.Automation)
                _bitTriggerSuppressed.Add(bitWidget.Id);
            else
                _bitTriggerSuppressed.Remove(bitWidget.Id);
        }

        // 弹窗里的就地编辑/浮动键盘随窗口一起收起，避免残留状态指向已移除的元素
        CloseNumericInput();

        RebuildPolling();

        _ = _scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenUnload, instance.ScreenId);
        Logger.Info("[Popup] closed ({Reason}): screen={ScreenId}", reason, instance.ScreenId);
    }

    /// <summary>关闭全部弹窗（切画面 / 工程退出）。<paramref name="rebuildPolling"/> = false 时由调用方统一重建。</summary>
    private void CloseAllPopups(PopupCloseReason reason, bool rebuildPolling = true)
    {
        if (_popups.Count == 0) return;

        var closing = _popups.ToArray();
        _popups.Clear();
        _bitTriggerSuppressed.Clear();

        foreach (var instance in closing)
        {
            if (instance.Overlay != null) PopupHost.Children.Remove(instance.Overlay);
            PopupHost.Children.Remove(instance.Frame);
            _ = _scriptExecutor.ExecuteTriggerAsync(ScriptTriggerType.OnScreenUnload, instance.ScreenId);
        }

        CloseNumericInput();

        if (rebuildPolling) RebuildPolling();
        Logger.Info("[Popup] closed all ({Reason}): {Count} window(s)", reason, closing.Length);
    }

    /// <summary>按画面 Id 找打开中的弹窗（自动化用：它不知道自己会命中哪个元件开的窗口）。</summary>
    private PopupInstance? FindOpenPopupByScreen(string screenId)
        => _popups.FirstOrDefault(p => string.Equals(p.ScreenId, screenId, StringComparison.Ordinal));

    /// <summary>关闭某画面开出的全部弹窗，返回关闭数量。</summary>
    private int ClosePopupsByScreen(string screenId, PopupCloseReason reason)
    {
        var closing = _popups
            .Where(p => string.Equals(p.ScreenId, screenId, StringComparison.Ordinal))
            .ToArray();

        foreach (var instance in closing)
            ClosePopup(instance, reason);

        return closing.Length;
    }

    // ─── 每 200ms tick ───

    /// <summary>
    /// 弹窗周期刷新：内容数值回填 + 自动关闭 + 位触发电平判定。
    /// 由 <c>RefreshScreen</c> 尾部调用（与画面数值刷新同一节拍）。
    /// </summary>
    private void RefreshPopups()
    {
        if (_popups.Count > 0)
        {
            foreach (var popup in _popups.ToArray())
                UpdateDisplayValues(popup.Content, _cache);

            var now = DateTime.Now;
            foreach (var popup in _popups.ToArray())
            {
                if (popup.Source is PopupWindowWidget widget
                    && PopupCloseRule.ShouldAutoClose(widget, popup.OpenedAt, now))
                {
                    ClosePopup(popup, PopupCloseReason.AutoTimeout);
                }
            }
        }

        EvaluateBitTriggers();
    }

    /// <summary>
    /// 位触发扫描：绑定位=1 打开、=0 关闭（电平语义）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 读不到值（通信中断 / 未绑定变量 / Quality 非 Good）时**不动作**——把"读不到"当成 0 会把
    /// 操作员正在看的窗口关掉，把"读不到"当成 1 会在通信抖动时反复弹窗。
    /// </para>
    /// <para>
    /// 先把候选元件收进小列表再判定：判定里会 Open/Close 弹窗并重建扫描组，
    /// 边遍历边改 <c>_popups</c> 会撞上集合修改异常；同时这样每 tick 只按真实候选数分配。
    /// </para>
    /// </remarks>
    private void EvaluateBitTriggers()
    {
        _bitTriggerCandidates.Clear();
        foreach (var root in VisibleRenderRoots())
        {
            foreach (var (actual, widget) in EnumerateWidgets(root))
            {
                if (widget is PopupWindowWidget { TriggerMode: PopupTriggerMode.BitLevel } candidate)
                    _bitTriggerCandidates.Add((actual, candidate));
            }
        }

        foreach (var (actual, popup) in _bitTriggerCandidates)
        {
            bool? bit = null;
            var key = popup.GetBindingKey();
            if (!string.IsNullOrEmpty(key))
            {
                var value = _cache.Get(key);
                if (value.Quality == Quality.Good && value.Raw != null)
                    bit = RawValue.ToBool(value.Raw);
            }

            var open = FindOpenPopup(popup);

            if (PopupCloseRule.ShouldOpenByBit(popup.TriggerMode, bit))
            {
                if (open == null && !_bitTriggerSuppressed.Contains(popup.Id))
                    OpenPopup(popup, actual);
                continue;
            }

            if (PopupCloseRule.ShouldCloseByBit(popup.TriggerMode, bit))
            {
                _bitTriggerSuppressed.Remove(popup.Id);
                if (open != null) ClosePopup(open, PopupCloseReason.BitOff);
            }
        }
    }

    // ─── 命中与坐标 ───

    /// <summary>触点是否落在弹窗（或遮罩）上——触摸事件不该再被当成画面控件命中处理。</summary>
    private bool IsPointOverPopup(Point pointInWindow)
    {
        if (_popups.Count == 0) return false;
        try
        {
            var local = this.TranslatePoint(pointInWindow, PopupHost);
            return PopupHost.InputHitTest(local) != null;
        }
        catch (InvalidOperationException)
        {
            // 视觉树尚未连接（启动早期）→ 当作不在弹窗上
            return false;
        }
    }

    /// <summary>元素在弹窗宿主坐标系里的矩形。</summary>
    private RectD GetBoundsInHost(FrameworkElement element)
    {
        var origin = ToHostPoint(element, new Point(0, 0));
        var width = element.ActualWidth > 0 ? element.ActualWidth : element.Width;
        var height = element.ActualHeight > 0 ? element.ActualHeight : element.Height;
        if (double.IsNaN(width)) width = 0;
        if (double.IsNaN(height)) height = 0;
        return new RectD(origin.X, origin.Y, width, height);
    }

    /// <summary>把元素坐标换算到弹窗宿主坐标系（自动吸收画面滚动/缩放）。</summary>
    private Point ToHostPoint(FrameworkElement from, Point point)
    {
        try
        {
            return from.TransformToVisual(PopupHost).Transform(point);
        }
        catch (InvalidOperationException)
        {
            return point;
        }
    }
}
