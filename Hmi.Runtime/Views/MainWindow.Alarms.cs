using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;
using Hmi.Storage;

namespace Hmi.Runtime.Views;

public partial class MainWindow
{

    /// <summary>是否已排队一次报警刷新（事件合流用）</summary>
    private bool _alarmRefreshQueued;

    /// <summary>
    /// 报警列表的每列表状态：内容签名（不变则跳过重建）+ 已建行（供闪烁刷新直接改前景色）。
    /// </summary>
    /// <remarks>
    /// 闪烁**不进入签名**：否则每 200ms 都会判定"内容变了"→ 重建整表 → 操作员选中的行被清空，
    /// 而"确认选中"依赖选中项。闪烁只改行内消息文本的前景色，不动列表结构。
    /// </remarks>
    private sealed class AlarmListRefreshState
    {
        public string Signature = "";
        public List<(TextBlock Message, Brush Normal, bool Blink)> Rows = new();
    }

    private readonly ConditionalWeakTable<System.Windows.Controls.ListBox, AlarmListRefreshState> _alarmListStates = new();

    /// <summary>未确认行闪烁的暗态色（与报警条闪烁同一取值）</summary>
    private static readonly Brush AlarmBlinkDim = Brushes.DimGray;

    /// <summary>
    /// 事件列表上次刷新状态：先用"缓冲版本号 + 显示属性"短路（无新事件时连 Snapshot 都不做），
    /// 有变化时再用内容签名决定是否真要重建（新事件被 LevelFilter 过滤掉时内容其实没变）。
    /// 原先每 tick 都会 Snapshot() + 过滤 + 排序 + ToList，纯分配。
    /// </summary>
    private readonly ConditionalWeakTable<System.Windows.Controls.ListBox, EventListRefreshState> _eventListStates = new();

    private sealed class EventListRefreshState
    {
        public long Version;
        public string Props = "";
        public string Signature = "";
    }

    private void SetupAlarmEvents()
    {
        _alarmService.OnAlarmChanged += e =>
        {
            _alarmActive = e.Type == AlarmEventType.Raised;
            // 历史报警控件的事件驱动刷新依据（1s 去抖后才真正查库，见 MainWindow.AlarmHistory.cs）
            _alarmEventUtc = DateTime.UtcNow;
            ScheduleAlarmRefresh();
        };
    }

    /// <summary>
    /// 请求刷新报警控件：同一轮消息循环内的多个报警事件只触发一次刷新。
    /// 原先每个事件各 BeginInvoke 一次，报警抖动时会与 200ms 周期刷新叠加，
    /// 让 UI 线程被同质刷新淹没。
    /// </summary>
    private void ScheduleAlarmRefresh()
    {
        if (_alarmRefreshQueued) return;
        _alarmRefreshQueued = true;

        _ = Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            _alarmRefreshQueued = false;
            RefreshAlarmWidgets();
        }), DispatcherPriority.Background);
    }

    /// <summary>订阅事件流缓冲，新事件到达时刷新 EventDisplay 控件</summary>
    private void SetupEventDisplay()
    {
        _eventBuffer.EntryAdded += _ =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(RefreshEventDisplays));
        };
    }

    /// <summary>刷新当前画面上的 AlarmBar / AlarmDisplay / AlarmHistory / EventDisplay 控件</summary>
    private void RefreshAlarmWidgets()
    {
        if (_currentMainScreen == null) return;
        var activeAlarms = _alarmService.GetActiveAlarms();
        var blink = _alarmService.IsBlinkActive;

        foreach (var root in VisibleRenderRoots())
        {
            foreach (var (actual, w) in EnumerateWidgets(root))
            {
                switch (w)
                {
                    case AlarmBarWidget abw:
                        UpdateAlarmBar(actual, activeAlarms, blink, abw);
                        break;
                    case AlarmDisplayWidget adw:
                        UpdateAlarmDisplay(actual, activeAlarms, adw);
                        break;
                    case AlarmHistoryWidget ahw:
                        // 只做周期性的"该不该查"判定，真正的查询是事件驱动 + 去抖的（见 MainWindow.AlarmHistory.cs）
                        UpdateAlarmHistory(actual, ahw);
                        break;
                    case EventDisplayWidget edw:
                        UpdateEventDisplay(actual, edw);
                        break;
                }
            }
        }
    }

    /// <summary>仅刷新 EventDisplayWidget（事件流更新时调用）</summary>
    private void RefreshEventDisplays()
    {
        if (_currentMainScreen == null) return;
        foreach (var root in VisibleRenderRoots())
        {
            foreach (var (actual, w) in EnumerateWidgets(root))
            {
                if (w is EventDisplayWidget edw)
                    UpdateEventDisplay(actual, edw);
            }
        }
    }

    /// <summary>ColorArgb → WPF Color</summary>
    private static Color ToMediaColor(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>报警条三态渲染状态（弱表：画面重建后旧元素被回收即自动失效）</summary>
    private sealed class AlarmBarState
    {
        public string TextSignature = "";
        public int CarouselIndex;
        public DateTime LastSwitchUtc;
        public bool Animated;
    }

    private readonly ConditionalWeakTable<FrameworkElement, AlarmBarState> _alarmBarStates = new();

    /// <summary>
    /// 更新 AlarmBarWidget 显示（静态 / 横向滚动 / 多条轮播三态）。
    /// 三态共用同一份"优先级降序"数据；滚动只在文本变化时重启动画，轮播的索引推进挂在既有 200ms tick 上
    /// （不引入每控件定时器，也就不会出现定时器泄漏与画面切换后的回调写回旧元素）。
    /// </summary>
    private void UpdateAlarmBar(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, bool blink, AlarmBarWidget w)
    {
        var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarText");
        if (text == null) return;

        var state = _alarmBarStates.GetOrCreateValue(fe);

        if (activeAlarms.Count == 0)
        {
            state.TextSignature = "";
            state.CarouselIndex = 0;
            StopBarAnimations(text, state);
            SetBarText(text, _localizer.GetString("no_alarm", "无报警"), Brushes.LimeGreen);
            SetBarCount(fe, "");
            return;
        }

        // 优先级降序；同级按触发时间升序，保证轮播顺序稳定不跳
        var ordered = activeAlarms.OrderByDescending(a => a.Priority).ThenBy(a => a.Timestamp).ToList();

        switch (w.ScrollMode)
        {
            case AlarmBarScrollMode.Scroll:
                {
                    var top = ordered[0];
                    var brush = ResolveBarBrush(top, blink, w);
                    var body = $"[{LocalTime(top.Timestamp):HH:mm:ss}] {top.Message}";

                    SetBarAccent(fe, brush);
                    SetBarCount(fe, ordered.Count > 1 ? $"(+{ordered.Count - 1})" : "");

                    if (state.TextSignature != body)
                    {
                        state.TextSignature = body;
                        SetBarText(text, body, brush);
                        StartScrollAnimation(fe, text, w);
                        state.Animated = true;
                    }
                    else
                    {
                        text.Foreground = brush; // 闪烁色每 tick 变，但不重启动画（否则文字原地抖动）
                    }
                    break;
                }

            case AlarmBarScrollMode.Carousel:
                {
                    var take = Math.Clamp(w.DisplayCount, 1, ordered.Count);
                    var list = ordered.Take(take).ToList();
                    SetBarCount(fe, ""); // i/N 已写在文本里

                    if (list.Count == 1)
                    {
                        // 单条不轮播：按静态规则显示（含 (+n) 计数）
                        var only = list[0];
                        var onlyBrush = ResolveBarBrush(only, blink, w);
                        SetBarAccent(fe, onlyBrush);
                        StopBarAnimations(text, state);
                        SetBarText(text, ComposeStaticText(only, ordered.Count - 1), onlyBrush);
                        state.TextSignature = "";
                        break;
                    }

                    var now = DateTime.UtcNow;
                    if (state.LastSwitchUtc == default) state.LastSwitchUtc = now;
                    if (now - state.LastSwitchUtc >= TimeSpan.FromMilliseconds(Math.Max(w.CarouselIntervalMs, 500)))
                    {
                        state.CarouselIndex = (state.CarouselIndex + 1) % list.Count;
                        state.LastSwitchUtc = now;
                        state.TextSignature = ""; // 置空以触发切换过渡
                    }
                    if (state.CarouselIndex >= list.Count) state.CarouselIndex = 0;

                    var current = list[state.CarouselIndex];
                    var currentBrush = ResolveBarBrush(current, blink, w);
                    SetBarAccent(fe, currentBrush);

                    var body = $"{state.CarouselIndex + 1}/{list.Count}  [{LocalTime(current.Timestamp):HH:mm:ss}] {current.Message}";
                    if (state.TextSignature != body)
                    {
                        state.TextSignature = body;
                        SetBarText(text, body, currentBrush);
                        StartCarouselTransition(text);
                        state.Animated = true;
                    }
                    else
                    {
                        text.Foreground = currentBrush;
                    }
                    break;
                }

            default:
                {
                    // 静态（默认）：保持旧行为——最高优先级一条 + 计数直接拼进文本
                    var top = ordered[0];
                    var brush = ResolveBarBrush(top, blink, w);
                    StopBarAnimations(text, state);
                    SetBarAccent(fe, brush);
                    SetBarCount(fe, "");
                    SetBarText(text, ComposeStaticText(top, ordered.Count - 1), brush);
                    state.TextSignature = "";
                    break;
                }
        }
    }

    /// <summary>
    /// 报警时间统一按本地时区显示：落库与事件时间都是 UTC（驱动用 DateTime.UtcNow），
    /// 旧实现直接格式化，界面上的报警时间与墙上时钟差一个时区。
    /// </summary>
    private static DateTime LocalTime(DateTime value) => UnixTime.AsLocal(value);

    private static string ComposeStaticText(AlarmEvent alarm, int others)
    {
        var text = $"[{LocalTime(alarm.Timestamp):HH:mm:ss}] {alarm.Message}";
        return others > 0 ? $"{text}  (+{others})" : text;
    }

    /// <summary>报警条着色：自定义色优先，否则按优先级四档；未确认且开启闪烁时按闪烁相位转暗</summary>
    private Brush ResolveBarBrush(AlarmEvent alarm, bool blink, AlarmBarWidget w)
    {
        var defColor = _project?.AllAlarms.FirstOrDefault(d => d.Id == alarm.AlarmId)?.DisplayColor;
        var color = defColor.HasValue ? ToMediaColor(defColor.Value)
            : alarm.Priority >= 8 ? Colors.Red
            : alarm.Priority >= 5 ? Colors.Orange
            : Colors.Yellow;

        if (w.Blink && alarm.Type == AlarmEventType.Raised)
            color = blink ? color : Colors.DimGray;

        return new SolidColorBrush(color);
    }

    private static void SetBarText(TextBlock text, string value, Brush foreground)
    {
        if (text.Text != value) text.Text = value;
        text.Foreground = foreground;
    }

    /// <summary>左侧优先级色条（仅滚动/轮播有该元素，静态不存在则跳过）</summary>
    private static void SetBarAccent(FrameworkElement fe, Brush brush)
    {
        if (ScreenRenderer.FindTaggedChild<Border>(fe, "AlarmBarAccent") is { } accent)
            accent.Background = brush;
    }

    private static void SetBarCount(FrameworkElement fe, string value)
    {
        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmBarCount") is not { } count) return;
        count.Text = value;
        count.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 启动横向滚动：文本从右边缘匀速左移，单圈时长 =（可视宽 + 文本宽）/ 速度。
    /// 只在文本变化时调用——每 tick 重启动画会让文字原地抖动。
    /// </summary>
    private static void StartScrollAnimation(FrameworkElement fe, TextBlock text, AlarmBarWidget w)
    {
        if (text.RenderTransform is not TranslateTransform transform) return;

        var textWidth = MeasureTextWidth(text);
        var viewport = fe.ActualWidth > 1 ? fe.ActualWidth : Math.Max(w.Width, 1);
        var duration = TimeSpan.FromSeconds(Math.Max(viewport + textWidth, 1) / Math.Max(w.ScrollSpeed, 1));

        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation
        {
            From = viewport,
            To = -textWidth,
            Duration = duration,
            RepeatBehavior = RepeatBehavior.Forever
        });
    }

    /// <summary>文本实际宽度：布局尚未完成时 ActualWidth 为 0，用 FormattedText 按同一字体字号兜底</summary>
    private static double MeasureTextWidth(TextBlock text)
    {
        if (text.ActualWidth > 1) return text.ActualWidth;

        var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        var formatted = new FormattedText(text.Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, text.FontSize > 0 ? text.FontSize : 14,
            Brushes.Black, VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return formatted.Width;
    }

    /// <summary>轮播切换过渡：200ms 淡入 + 轻微位移，替代硬切</summary>
    private static void StartCarouselTransition(TextBlock text)
    {
        text.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        if (text.RenderTransform is TranslateTransform transform)
            transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200)));
    }

    /// <summary>停止滚动/过渡动画并复位位移与透明度（仅在确实动过时才清，避免每 tick 触碰动画系统）</summary>
    private static void StopBarAnimations(TextBlock text, AlarmBarState state)
    {
        if (!state.Animated) return;
        state.Animated = false;

        text.BeginAnimation(UIElement.OpacityProperty, null);
        text.Opacity = 1;
        if (text.RenderTransform is TranslateTransform transform)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = 0;
        }
    }

    /// <summary>报警列表行状态（活动/已清除/已确认）——与历史报警同一套判定</summary>
    private static AlarmHistoryStateKind AlarmStateOf(AlarmEvent alarm) => alarm.Type switch
    {
        AlarmEventType.Acknowledged => AlarmHistoryStateKind.Acked,
        AlarmEventType.Cleared => AlarmHistoryStateKind.Cleared,
        _ => AlarmHistoryStateKind.Active,
    };

    /// <summary>
    /// 报警确认统一闸门：画面报警列表（行内按钮/双击/批量确认）共用。
    /// 无 <see cref="Permission.AckAlarm"/> 权限时拒绝并写审计——此前该权限位定义了却没人消费。
    /// 仅在工程配置了用户（用户管理启用）时生效——空用户表的存量工程不受影响。
    /// </summary>
    private bool RequireAckPermission(string target)
    {
        if (!UserManagementEnabled || _auth.HasPermission(Permission.AckAlarm)) return true;
        Audit("AckDenied", $"Alarm ack denied (no AckAlarm permission): {target}, user={_auth.CurrentUser?.Username ?? "(未登录)"}");
        ShowStatus("确认被拒绝: 当前账号无确认报警权限");
        return false;
    }

    private string AlarmStateTextOf(AlarmHistoryStateKind kind) => kind switch
    {
        AlarmHistoryStateKind.Acked => _localizer.GetString("history_state_acked", "已确认"),
        AlarmHistoryStateKind.Cleared => _localizer.GetString("history_state_cleared", "已清除"),
        _ => _localizer.GetString("history_state_active", "活动"),
    };

    /// <summary>
    /// 更新 AlarmDisplayWidget：投影（过滤/排序/截断）→ 列配置驱动建行 → 计数与空态 → 闪烁。
    /// </summary>
    private void UpdateAlarmDisplay(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, AlarmDisplayWidget w)
    {
        if (ScreenRenderer.FindTaggedChild<System.Windows.Controls.ListBox>(fe, "AlarmList") is not { } listBox) return;

        // 过滤 / 排序 / 截断：纯函数（Hmi.Engine.AlarmListProjection），可单测
        var options = new AlarmListOptions(
            w.ShowAcked, w.MinPriority,
            string.IsNullOrWhiteSpace(w.CategoryFilter) ? null : w.CategoryFilter,
            w.SortBy, w.SortDescending, w.MaxRows);
        var alarms = AlarmListProjection.Apply(activeAlarms, options);

        var state = _alarmListStates.GetOrCreateValue(listBox);
        var layout = ScreenRenderer.ResolveAlarmLayout(w);

        // 内容签名：**数据 + 全部显示配置**（漏加属性会导致"改了属性界面不刷新"，是已知易漏点）；
        // 闪烁相位刻意不入签名，见 AlarmListRefreshState 的注释。
        var signature = RowListSignature.Build(
            alarms.Select(a => $"{a.AlarmId}|{a.Timestamp.Ticks}|{a.Priority}|{a.Type}|{a.Message}|{a.Group}|{a.Operator}"),
            $"{w.FontSize}|{w.RowHeight}|{w.ShowAcked}|{w.MinPriority}|{w.CategoryFilter}|{w.SortBy}|{w.SortDescending}|{w.MaxRows}"
            + $"|{w.ShowTimeColumn}|{w.ShowPriorityColumn}|{w.ShowCategoryColumn}|{w.ShowStateColumn}|{w.ShowOperatorColumn}"
            + $"|{w.TimeColumnWidth}|{w.PriorityColumnWidth}|{w.CategoryColumnWidth}|{w.StateColumnWidth}|{w.OperatorColumnWidth}"
            + $"|{w.TimeFormat}|{w.ShowAckButtons}|{w.ShowJumpButton}|{w.RowClickAction}|{w.TargetScreenId}|{w.ShowBulkAckButtons}");

        if (state.Signature != signature)
        {
            RebuildAlarmRows(listBox, state, w, layout, alarms);
            state.Signature = signature;
        }

        ApplyAlarmBlink(state, _alarmService.IsBlinkActive);

        // 计数与空态（每 tick 刷新：数量变化不需要重建行）
        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmCount") is { } count)
        {
            var unacked = alarms.Count(a => a.Type != AlarmEventType.Acknowledged);
            count.Text = $"{_localizer.GetString("alarm_unacked", "未确认")} {unacked} / " +
                         $"{_localizer.GetString("alarm_total", "共")} {alarms.Count}";
        }
        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmEmpty") is { } empty)
            empty.Visibility = alarms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RebuildAlarmRows(System.Windows.Controls.ListBox listBox, AlarmListRefreshState state,
        AlarmDisplayWidget w, ScreenRenderer.AlarmListLayout layout, IReadOnlyList<AlarmEvent> alarms)
    {
        // 重建前记住当前选中项，重建后按 AlarmId 还原（只有内容确实变化时才走到这里）
        var selectedAlarmId = (listBox.SelectedItem as System.Windows.Controls.ListBoxItem)?.Tag as string;
        var operatorName = _auth.CurrentUser?.Username ?? "Operator";

        listBox.Items.Clear();
        state.Rows = new List<(TextBlock, Brush, bool)>();

        foreach (var alarm in alarms)
        {
            var kind = AlarmStateOf(alarm);
            var isAcked = kind == AlarmHistoryStateKind.Acked;
            var displayColor = _project?.AllAlarms.FirstOrDefault(d => d.Id == alarm.AlarmId)?.DisplayColor;
            var jumpEnabled = w.ShowJumpButton && !string.IsNullOrEmpty(w.TargetScreenId);

            var row = ScreenRenderer.BuildAlarmRow(
                new ScreenRenderer.AlarmRowData(
                    AlarmTimeText.Format(alarm.Timestamp, w.TimeFormat),  // UTC 落库、本地显示
                    alarm.Message, alarm.Priority, alarm.Group, kind, AlarmStateTextOf(kind), alarm.Operator),
                layout, w.FontSize, isAcked,
                ackAction: w.ShowAckButtons && !isAcked
                    ? () => { if (RequireAckPermission(alarm.AlarmId)) _alarmService.Ack(alarm.AlarmId, operatorName); }
                    : null,
                jumpAction: jumpEnabled ? () => this.NavigateTo(w.TargetScreenId) : null,
                displayColor,
                ackText: _localizer.GetString("alarm_ack", "确认"),
                jumpText: _localizer.GetString("alarm_jump", "跳转"));

            var item = new System.Windows.Controls.ListBoxItem
            {
                Content = row,
                Tag = alarm.AlarmId,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            if (w.RowHeight > 0) item.Height = w.RowHeight;

            // 行点击=跳转（行内跳转按钮之外的另一种入口；默认是选中，不干扰"确认选中"）
            if (w.RowClickAction == AlarmRowClickAction.Navigate && !string.IsNullOrEmpty(w.TargetScreenId))
                item.MouseLeftButtonUp += (_, _) => this.NavigateTo(w.TargetScreenId);

            listBox.Items.Add(item);

            // 记录闪烁目标（未确认行才闪）
            if (ScreenRenderer.FindTaggedChild<TextBlock>(row, "AlarmRowMessage") is { } message)
                state.Rows.Add((message, message.Foreground, layout.HighlightUnacked && !isAcked));
        }

        // 还原选中项：内容变化（例如新报警到达）不该把操作员选中的那一行弄丢
        if (!string.IsNullOrEmpty(selectedAlarmId))
        {
            foreach (var item in listBox.Items)
            {
                if (item is System.Windows.Controls.ListBoxItem li && (li.Tag as string) == selectedAlarmId)
                {
                    listBox.SelectedItem = li;
                    break;
                }
            }
        }

        // 排序=时间降序且开启"自动滚到最新"时把视图拉到顶部（最新的在最上面）
        if (w.AutoScrollToNewest && w.SortBy == AlarmSortField.Time && w.SortDescending && listBox.Items.Count > 0)
            listBox.ScrollIntoView(listBox.Items[0]);
    }

    /// <summary>闪烁：只改未确认行的消息前景色（暗相位转 DimGray），不动列表结构</summary>
    private static void ApplyAlarmBlink(AlarmListRefreshState state, bool blinkOn)
    {
        if (state.Rows.Count == 0) return;
        foreach (var (message, normal, shouldBlink) in state.Rows)
            message.Foreground = shouldBlink && !blinkOn ? AlarmBlinkDim : normal;
    }

    /// <summary>更新 EventDisplayWidget 显示（从事件缓冲按 LevelFilter 过滤）</summary>
    private void UpdateEventDisplay(FrameworkElement fe, EventDisplayWidget w)
    {
        var listBox = UnwrapBorderRadius(fe) as System.Windows.Controls.ListBox
            ?? (fe as Border)?.Child as System.Windows.Controls.ListBox;
        if (listBox?.Tag?.ToString() != "EventList") return;

        // 一级短路：缓冲版本 + 显示属性都没变 → 连 Snapshot 都不做
        //（原先每 tick 都会快照 + 过滤 + 排序 + ToList，纯分配）
        var props = $"{w.FontSize}|{w.LevelFilter}";
        var version = _eventBuffer.Version;
        var state = _eventListStates.GetOrCreateValue(listBox);
        if (state.Version == version && state.Props == props) return;

        // 有变化才取快照：按级别过滤（All 显示全部，其余忽略大小写精确匹配）
        IEnumerable<EventLogEntry> events = _eventBuffer.Snapshot();
        if (!string.IsNullOrEmpty(w.LevelFilter) && !w.LevelFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var level = w.LevelFilter;
            events = events.Where(e => e.Level.Equals(level, StringComparison.OrdinalIgnoreCase));
        }
        var sorted = events.OrderByDescending(e => e.Timestamp).ToList();

        // 二级短路：新事件被级别过滤掉时内容其实没变，只记版本、不重建列表
        var signature = RowListSignature.Build(
            sorted.Select(e => $"{e.Timestamp.Ticks}|{e.Level}|{e.Message}"),
            props);
        if (state.Signature == signature)
        {
            state.Version = version;
            state.Props = props;
            return;
        }

        listBox.Items.Clear();
        foreach (var e in sorted)
        {
            listBox.Items.Add(ScreenRenderer.BuildEventRow(
                e.Timestamp.ToLocalTime().ToString("HH:mm:ss"),
                e.Level,
                e.Message,
                w.FontSize > 0 ? w.FontSize : 11));
        }

        state.Signature = signature;
        state.Version = version;
        state.Props = props;
    }

    private void SetupSoundPlayer()
    {
        // 注册声音事件回调
        _alarmService.OnSoundRequested += soundFile =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 如果有自定义声音文件则播放，否则用默认 Beep
                if (!string.IsNullOrEmpty(soundFile) && File.Exists(soundFile))
                {
                    try
                    {
                        var player = new MediaPlayer();
                        player.Open(new Uri(soundFile));
                        player.Play();
                    }
                    catch { /* 忽略播放失败 */ }
                }
            }));
        };

        _alarmService.OnSoundStopRequested += () =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 声音停止由 AlarmService 状态控制
            }));
        };
    }

    private void SetupIdleDetection()
    {
        _idleTimer.Interval = TimeSpan.FromSeconds(1);
        _idleTimer.Tick += (_, _) =>
        {
            _idleSeconds++;
            if (_idleSeconds > 600)
                ScreenHost.Opacity = 0.1;
            if (_idleSeconds > 605) ScreenHost.Opacity = 1;
        };
        _idleTimer.Start();
        MouseMove += (_, _) => { _idleSeconds = 0; ScreenHost.Opacity = 1; _kiosk?.Touch(); };
        TouchDown += (_, _) => { _idleSeconds = 0; ScreenHost.Opacity = 1; _kiosk?.Touch(); };
    }

    private void SetupUITimer()
    {
        _uiTimer.Interval = TimeSpan.FromMilliseconds(200);
        _uiTimer.Tick += (_, _) =>
        {
            UpdateStatusBar();
            // 先按索引变量刷新控件地址偏移，再刷新画面：索引变化后本帧就能读到新地址的值
            // （地址集合变了会在这里重建扫描组，内部有 ≥300ms 节流）
            SyncAddressOffsets();
            RefreshScreen();
            // 周期兜底刷新报警条/报警列表：与 OnAlarmChanged 事件并行，
            // 确保冷启动后 PLC 已产生的报警（TagCache 收第一条 BatchUpdate 后）
            // 能在下一个 200ms tick 内显示，避免 AlarmBar/AlarmDisplay 停在初始"无报警"状态。
            RefreshAlarmWidgets();
            TimeText.Text = DateTime.Now.ToString("HH:mm:ss");
        };
        _uiTimer.Start();

        SetupAnimTimer();
    }

    /// <summary>独立 50ms 动画定时器：驱动管道流动 / 鼓风机旋转 / 传送带运动。</summary>
    private void SetupAnimTimer()
    {
        _animTimer.Interval = TimeSpan.FromMilliseconds(50);
        _animTimer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            var dt = (now - _lastAnimTick).TotalSeconds;
            _lastAnimTick = now;
            // 防御：首次 tick 或系统休眠导致 dt 异常时跳过，避免跳变
            if (dt <= 0 || dt > 1.0) return;

            UpdateAnimations(dt);
        };
        _animTimer.Start();
    }

    private void UpdateStatusBar()
    {
        var stats = _alarmService.GetStats();
        _alarmActive = stats.UnackedCount > 0;

        if (_alarmService.IsBlinkActive)
        {
            ConnStatusText.Text = $"ALARM! ({stats.UnackedCount} unacked)";
            ConnStatusText.Foreground = Brushes.OrangeRed;
            ConnStatusText.ToolTip = "未确认报警";
        }
        else if (!_alarmActive)
        {
            var states = _dm.GetConnectionStates();

            if (states.Count == 0)
            {
                // 无设备: Demo 模式或工程未配置设备
                ConnStatusText.Text = "NO DEV";
                ConnStatusText.Foreground = Brushes.Gray;
                ConnStatusText.ToolTip = "未配置任何设备（检查工程设备列表）";
            }
            else
            {
                int total = states.Count;
                int connected = states.Values.Count(v => v);
                int offline = total - connected;

                if (offline == 0)
                {
                    ConnStatusText.Text = $"LIVE ({total})";
                    ConnStatusText.Foreground = Brushes.LimeGreen;
                    ConnStatusText.ToolTip = $"所有 {total} 个设备已连接";
                }
                else
                {
                    ConnStatusText.Text = $"LIVE {connected}/{total}";
                    ConnStatusText.Foreground = connected > 0
                        ? Brushes.Orange      // 部分在线
                        : Brushes.Red;        // 全部离线

                    // 列出每个设备的状态
                    var detail = string.Join("\n", states.Select(kv =>
                        kv.Value
                            ? $"  ✓ {kv.Key}"
                            : $"  ✗ {kv.Key} - {_dm.GetLastError(kv.Key) ?? "未知错误"}"));
                    ConnStatusText.ToolTip = $"设备连接状态 ({connected}/{total}):\n{detail}";
                }
            }
        }
    }
}
