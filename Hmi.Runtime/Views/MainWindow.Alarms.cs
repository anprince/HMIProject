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

    private void SetupAlarmEvents()
    {
        _alarmService.OnAlarmChanged += e =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                _alarmActive = e.Type == AlarmEventType.Raised;
                RefreshAlarmWidgets();
            }));
        };
    }

    /// <summary>订阅事件流缓冲，新事件到达时刷新 EventDisplay 控件</summary>
    private void SetupEventDisplay()
    {
        _eventBuffer.EntryAdded += _ =>
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(RefreshEventDisplays));
        };
    }

    /// <summary>刷新当前画面上的 AlarmBar 和 AlarmDisplay 控件</summary>
    private void RefreshAlarmWidgets()
    {
        if (_currentMainScreen == null) return;
        var activeAlarms = _alarmService.GetActiveAlarms();
        var blink = _alarmService.IsBlinkActive;

        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            switch (w)
            {
                case AlarmBarWidget abw:
                    UpdateAlarmBar(actual, activeAlarms, blink, abw);
                    break;
                case AlarmDisplayWidget adw:
                    UpdateAlarmDisplay(actual, activeAlarms, adw);
                    break;
                case EventDisplayWidget edw:
                    UpdateEventDisplay(actual, edw);
                    break;
            }
        }
    }

    /// <summary>仅刷新 EventDisplayWidget（事件流更新时调用）</summary>
    private void RefreshEventDisplays()
    {
        if (_currentMainScreen == null) return;
        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            if (w is EventDisplayWidget edw)
                UpdateEventDisplay(actual, edw);
        }
    }

    /// <summary>ColorArgb → WPF Color</summary>
    private static Color ToMediaColor(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>更新 AlarmBarWidget 显示</summary>
    private void UpdateAlarmBar(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, bool blink, AlarmBarWidget w)
    {
        if (fe is not Border { Child: TextBlock tb } || tb.Tag?.ToString() != "AlarmBarText") return;

        if (activeAlarms.Count == 0)
        {
            tb.Text = _localizer.GetString("no_alarm", "无报警");
            tb.Foreground = Brushes.LimeGreen;
        }
        else
        {
            // 取最高优先级报警
            var topAlarm = activeAlarms.OrderByDescending(a => a.Priority).First();
            tb.Text = $"[{topAlarm.Timestamp:HH:mm:ss}] {topAlarm.Message}";
            if (activeAlarms.Count > 1)
                tb.Text += $"  (+{activeAlarms.Count - 1})";

            // 根据报警项自定义颜色着色，否则按优先级
            var defColor = _project.AllAlarms.FirstOrDefault(d => d.Id == topAlarm.AlarmId)?.DisplayColor;
            var color = defColor.HasValue ? ToMediaColor(defColor.Value)
                : topAlarm.Priority >= 8 ? Colors.Red
                : topAlarm.Priority >= 5 ? Colors.Orange
                : Colors.Yellow;

            // 闪烁效果
            if (w.Blink && topAlarm.Type == AlarmEventType.Raised)
                color = blink ? color : Colors.DimGray;

            tb.Foreground = new SolidColorBrush(color);
        }
    }

    /// <summary>更新 AlarmDisplayWidget 显示</summary>
    private void UpdateAlarmDisplay(FrameworkElement fe, IReadOnlyList<AlarmEvent> activeAlarms, AlarmDisplayWidget w)
    {
        var grid = fe as Grid ?? (fe as Border)?.Child as Grid;
        if (grid == null) return;

        // 查找 ListBox
        System.Windows.Controls.ListBox? listBox = null;
        foreach (var child in grid.Children)
        {
            if (child is System.Windows.Controls.ListBox lb && lb.Tag?.ToString() == "AlarmList")
            {
                listBox = lb;
                break;
            }
        }
        if (listBox == null) return;

        // 过滤
        var filtered = activeAlarms.AsEnumerable();
        if (!w.ShowAcked)
            filtered = filtered.Where(a => a.Type != AlarmEventType.Acknowledged);
        if (w.MinPriority.HasValue)
            filtered = filtered.Where(a => a.Priority >= w.MinPriority.Value);

        var alarms = filtered.OrderByDescending(a => a.Priority).ToList();

        // 更新列表：与设计模式共用 BuildAlarmRow，保证列式结构一致
        listBox.Items.Clear();
        foreach (var alarm in alarms)
        {
            var isAcked = alarm.Type == AlarmEventType.Acknowledged;
            var displayColor = _project.AllAlarms.FirstOrDefault(d => d.Id == alarm.AlarmId)?.DisplayColor;
            var row = ScreenRenderer.BuildAlarmRow(
                alarm.Timestamp.ToString("HH:mm:ss"),
                alarm.Message,
                alarm.Priority,
                w.FontSize,
                isAcked,
                ackAction: isAcked ? null : () => _alarmService.Ack(alarm.AlarmId, _auth.CurrentUser?.Username ?? "Operator"),
                displayColor);

            var item = new System.Windows.Controls.ListBoxItem
            {
                Content = row,
                Background = isAcked
                    ? new SolidColorBrush(Color.FromRgb(30, 30, 30))
                    : Brushes.Transparent,
                Tag = alarm.AlarmId,
                Padding = new Thickness(0)
            };
            if (w.RowHeight > 0)
                item.Height = w.RowHeight;
            listBox.Items.Add(item);
        }
    }

    /// <summary>更新 EventDisplayWidget 显示（从事件缓冲按 LevelFilter 过滤）</summary>
    private void UpdateEventDisplay(FrameworkElement fe, EventDisplayWidget w)
    {
        var listBox = UnwrapBorderRadius(fe) as System.Windows.Controls.ListBox
            ?? (fe as Border)?.Child as System.Windows.Controls.ListBox;
        if (listBox?.Tag?.ToString() != "EventList") return;

        // 按级别过滤（All 显示全部，其余忽略大小写精确匹配）
        IEnumerable<EventLogEntry> events = _eventBuffer.Snapshot();
        if (!string.IsNullOrEmpty(w.LevelFilter) && !w.LevelFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var level = w.LevelFilter;
            events = events.Where(e => e.Level.Equals(level, StringComparison.OrdinalIgnoreCase));
        }
        var sorted = events.OrderByDescending(e => e.Timestamp).ToList();

        listBox.Items.Clear();
        foreach (var e in sorted)
        {
            listBox.Items.Add(ScreenRenderer.BuildEventRow(
                e.Timestamp.ToLocalTime().ToString("HH:mm:ss"),
                e.Level,
                e.Message,
                w.FontSize > 0 ? w.FontSize : 11));
        }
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
