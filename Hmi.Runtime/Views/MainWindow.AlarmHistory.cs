using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Runtime.Views;

/// <summary>
/// 「历史报警」控件的运行端装配：查询落库的报警历史、分页/过滤交互、CSV 导出。
/// <para>
/// 刷新策略：**不**在 200ms UI tick 里查库（异步 IO + 全表扫描会拖垮 UI）。
/// tick 只做三件轻量事——首次装配、基于报警事件的 1s 去抖刷新（且仅当停留在最新页）、提示条过期。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>历史报警控件的每元素状态（弱表：画面重建后旧元素被回收即自动失效）</summary>
    private sealed class AlarmHistoryState
    {
        public bool Wired;
        public AlarmHistoryRange Range = AlarmHistoryRange.Today;
        public DateTime? CustomFrom;
        public DateTime? CustomTo;
        public DateTime FromUtc;
        public DateTime ToUtc;
        public int Page;
        public int Total;
        public bool QueryInFlight;
        public DateTime LastQueryUtc;
        public DateTime ToastUntilUtc;
    }

    private readonly ConditionalWeakTable<FrameworkElement, AlarmHistoryState> _alarmHistoryStates = new();

    /// <summary>最近一次报警事件时刻——历史列表据此做 1s 去抖刷新</summary>
    private DateTime _alarmEventUtc = DateTime.MinValue;

    /// <summary>事件驱动刷新去抖窗口：报警抖动时不反复查库</summary>
    private static readonly TimeSpan HistoryRefreshDebounce = TimeSpan.FromSeconds(1);

    /// <summary>
    /// 历史报警控件的周期入口（200ms tick，见 RefreshAlarmWidgets）。
    /// </summary>
    private void UpdateAlarmHistory(FrameworkElement fe, AlarmHistoryWidget w)
    {
        if (ScreenRenderer.FindTaggedChild<ListBox>(fe, "AlarmHistoryList") == null) return;

        var state = _alarmHistoryStates.GetOrCreateValue(fe);
        var now = DateTime.UtcNow;

        // 1) 首次出现：装配交互 + 首次查询
        if (!state.Wired)
        {
            state.Wired = true;
            state.Range = w.DefaultRange;
            ApplyRange(state, w);
            WireAlarmHistoryEvents(fe, w, state);
            QueryAlarmHistory(fe, w, state);
        }

        // 2) 事件驱动刷新：只在"最新页 + 有新报警落库 + 抖动已停止"时才重新查询
        if (state.Page == 0
            && _alarmEventUtc != DateTime.MinValue
            && _alarmEventUtc > state.LastQueryUtc
            && now - _alarmEventUtc >= HistoryRefreshDebounce)
        {
            QueryAlarmHistory(fe, w, state);
        }

        // 3) 导出/失败提示条自动消失（3s）
        if (state.ToastUntilUtc != default && now >= state.ToastUntilUtc)
        {
            state.ToastUntilUtc = default;
            if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryToast") is { } toast)
                toast.Visibility = Visibility.Collapsed;
        }
    }

    // ─── 交互装配 ───

    private void WireAlarmHistoryEvents(FrameworkElement fe, AlarmHistoryWidget w, AlarmHistoryState state)
    {
        if (ScreenRenderer.FindTaggedChild<ComboBox>(fe, "AlarmHistoryRange") is { } rangePicker)
        {
            rangePicker.SelectionChanged += (_, _) =>
            {
                var index = rangePicker.SelectedIndex;
                if (index < 0 || index > (int)AlarmHistoryRange.Custom) return;
                state.Range = (AlarmHistoryRange)index;

                // 自定义：展开起止日期选择器（默认今天 → 现在）
                if (ScreenRenderer.FindTaggedChild<StackPanel>(fe, "AlarmHistoryCustomRange") is { } custom)
                    custom.Visibility = state.Range == AlarmHistoryRange.Custom ? Visibility.Visible : Visibility.Collapsed;

                ApplyRange(state, w);
                state.Page = 0;
                QueryAlarmHistory(fe, w, state);
            };
        }

        foreach (var (tag, isFrom) in new[] { ("AlarmHistoryFrom", true), ("AlarmHistoryTo", false) })
        {
            if (ScreenRenderer.FindTaggedChild<DatePicker>(fe, tag) is not { } picker) continue;
            picker.SelectedDateChanged += (_, _) =>
            {
                if (state.Range != AlarmHistoryRange.Custom) return;
                if (isFrom) state.CustomFrom = picker.SelectedDate;
                else state.CustomTo = picker.SelectedDate;
                ApplyRange(state, w);
                state.Page = 0;
                QueryAlarmHistory(fe, w, state);
            };
        }

        if (ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryPrev") is { } prev)
        {
            prev.Click += (_, _) =>
            {
                if (state.Page <= 0) return;
                state.Page--;
                QueryAlarmHistory(fe, w, state);
            };
        }

        if (ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryNext") is { } next)
        {
            next.Click += (_, _) =>
            {
                var pageSize = Math.Max(w.PageSize, 1);
                var pages = Math.Max(1, (state.Total + pageSize - 1) / pageSize);
                if (state.Page >= pages - 1) return;
                state.Page++;
                QueryAlarmHistory(fe, w, state);
            };
        }

        if (ScreenRenderer.FindTaggedChild<Button>(fe, "AlarmHistoryExport") is { } export)
            export.Click += (_, _) => ExportAlarmHistory(fe, w, state);
    }

    // ─── 时间范围 ───

    /// <summary>把控件属性/用户选择的范围换算成 UTC 查询区间（UI 上是本地时间，"今天"以本地零点为准）</summary>
    private static void ApplyRange(AlarmHistoryState state, AlarmHistoryWidget w)
    {
        var nowLocal = DateTime.Now;
        var todayStart = nowLocal.Date;

        var (fromLocal, toLocal) = state.Range switch
        {
            AlarmHistoryRange.Today => (todayStart, nowLocal),
            AlarmHistoryRange.Last24Hours => (nowLocal.AddHours(-24), nowLocal),
            AlarmHistoryRange.Last7Days => (todayStart.AddDays(-6), nowLocal),
            AlarmHistoryRange.Last30Days => (todayStart.AddDays(-29), nowLocal),
            AlarmHistoryRange.All => (new DateTime(1970, 1, 1), nowLocal),
            _ => (state.CustomFrom ?? todayStart,
                  (state.CustomTo ?? nowLocal).Date.AddDays(1).AddTicks(-1)) // 止日期含当天
        };

        state.FromUtc = UnixTime.AsUtc(fromLocal);
        state.ToUtc = UnixTime.AsUtc(toLocal);
    }

    // ─── 查询与渲染 ───

    private AlarmQuery BuildAlarmQuery(AlarmHistoryWidget w, AlarmHistoryState state, int take)
        => new()
        {
            From = state.FromUtc,
            To = state.ToUtc,
            GroupName = string.IsNullOrWhiteSpace(w.CategoryFilter) ? null : w.CategoryFilter,
            MinPriority = w.MinPriority,
            AckFilter = w.AckFilter switch
            {
                AlarmHistoryAckFilter.Acked => Hmi.Core.AckFilter.Acked,
                AlarmHistoryAckFilter.Unacked => Hmi.Core.AckFilter.Unacked,
                _ => Hmi.Core.AckFilter.All
            },
            Skip = take > 0 ? state.Page * Math.Max(w.PageSize, 1) : 0,
            Take = take
        };

    private void QueryAlarmHistory(FrameworkElement fe, AlarmHistoryWidget w, AlarmHistoryState state)
    {
        var repository = _auditRepo;
        if (repository == null || state.QueryInFlight) return;

        state.QueryInFlight = true;
        state.LastQueryUtc = DateTime.UtcNow;
        SetHistoryBusy(fe, true);

        var query = BuildAlarmQuery(w, state, take: Math.Max(w.PageSize, 1));

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var result = await repository.QueryAlarmsPagedAsync(query).ConfigureAwait(false);
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    state.QueryInFlight = false;
                    SetHistoryBusy(fe, false);
                    RenderAlarmHistory(fe, w, state, result);
                }));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[AlarmHistory] 查询失败");
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    state.QueryInFlight = false;
                    SetHistoryBusy(fe, false);
                    ShowHistoryToast(fe, state, _localizer.GetString("history_error", "查询失败"), isError: true);
                }));
            }
        });
    }

    private void RenderAlarmHistory(FrameworkElement fe, AlarmHistoryWidget w, AlarmHistoryState state, AlarmQueryResult result)
    {
        state.Total = result.Total;

        if (ScreenRenderer.FindTaggedChild<ListBox>(fe, "AlarmHistoryList") is not { } listBox) return;

        listBox.Items.Clear();
        foreach (var record in result.Rows)
        {
            listBox.Items.Add(ScreenRenderer.BuildAlarmHistoryRow(
                record,
                UnixTime.AsLocal(record.Raised).ToString("MM-dd HH:mm:ss"),
                HistoryStateText(record),
                w.FontSize > 0 ? w.FontSize : 12,
                _project?.AllAlarms.FirstOrDefault(d => d.Id == record.AlarmId)?.DisplayColor));
        }

        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryEmpty") is { } empty)
            empty.Visibility = result.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryPageLabel") is { } pageLabel)
        {
            var pageSize = Math.Max(w.PageSize, 1);
            var pages = Math.Max(1, (result.Total + pageSize - 1) / pageSize);
            var page = Math.Min(state.Page, pages - 1);
            state.Page = page;
            pageLabel.Text = $"{page + 1}/{pages} {_localizer.GetString("history_page", "页")}   " +
                             $"{result.Total} {_localizer.GetString("history_records", "条记录")}";
        }
    }

    private string HistoryStateText(AlarmRecord record)
        => ScreenRenderer.ResolveHistoryState(record) switch
        {
            AlarmHistoryStateKind.Acked => _localizer.GetString("history_state_acked", "已确认"),
            AlarmHistoryStateKind.Cleared => _localizer.GetString("history_state_cleared", "已清除"),
            _ => _localizer.GetString("history_state_active", "活动")
        };

    private static void SetHistoryBusy(FrameworkElement fe, bool busy)
    {
        if (ScreenRenderer.FindTaggedChild<ProgressBar>(fe, "AlarmHistoryBusy") is { } bar)
            bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowHistoryToast(FrameworkElement fe, AlarmHistoryState state, string message, bool isError)
    {
        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryToast") is not { } toast) return;

        toast.Text = message;
        toast.Foreground = System.Windows.Media.Brushes.White;
        toast.Background = new System.Windows.Media.SolidColorBrush(
            isError ? System.Windows.Media.Color.FromRgb(0xE5, 0x39, 0x35)   // 失败红
                    : System.Windows.Media.Color.FromRgb(0x2E, 0x7D, 0x32)); // 成功绿
        toast.Visibility = Visibility.Visible;
        state.ToastUntilUtc = DateTime.UtcNow.AddSeconds(3);
    }

    // ─── CSV 导出 ───

    /// <summary>
    /// 导出「当前过滤条件下的全部记录」（不受分页限制）：
    /// 后台线程查库 → 组装 CSV（Hmi.Core 纯函数）→ 前台弹保存对话框落盘 → 提示条反馈。
    /// </summary>
    private void ExportAlarmHistory(FrameworkElement fe, AlarmHistoryWidget w, AlarmHistoryState state)
    {
        var repository = _auditRepo;
        if (repository == null) return;

        var query = BuildAlarmQuery(w, state, take: 0); // Take ≤ 0 = 全量
        ShowHistoryToast(fe, state, _localizer.GetString("history_exporting", "正在导出…"), isError: false);

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var result = await repository.QueryAlarmsPagedAsync(query).ConfigureAwait(false);
                var labels = new AlarmCsvLabels(
                    _localizer.GetString("history_col_time", "时间"),
                    _localizer.GetString("history_col_message", "报警消息"),
                    _localizer.GetString("history_col_priority", "优先级"),
                    _localizer.GetString("history_state_active", "状态"),
                    _localizer.GetString("history_ack_time", "确认时间"),
                    _localizer.GetString("history_col_operator", "操作员"),
                    _localizer.GetString("history_category", "类别"));
                var csv = AlarmCsvFormatter.Format(result.Rows, HistoryStateText, labels);

                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    var dialog = new Microsoft.Win32.SaveFileDialog
                    {
                        Title = _localizer.GetString("history_export", "导出"),
                        Filter = "CSV (*.csv)|*.csv",
                        FileName = $"alarm_history_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
                    };
                    if (dialog.ShowDialog() != true)
                    {
                        state.ToastUntilUtc = default;
                        if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, "AlarmHistoryToast") is { } t)
                            t.Visibility = Visibility.Collapsed;
                        return;
                    }

                    try
                    {
                        // 编码器不带 BOM：BOM 由 CSV 内容自身携带，写两次会让 Excel 第一格出现乱码
                        File.WriteAllText(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                        ShowHistoryToast(fe, state,
                            $"{_localizer.GetString("history_export_ok", "导出成功")}：{Path.GetFileName(dialog.FileName)}",
                            isError: false);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "[AlarmHistory] 导出写盘失败: {Path}", dialog.FileName);
                        ShowHistoryToast(fe, state, $"{_localizer.GetString("history_export_fail", "导出失败")}：{ex.Message}", isError: true);
                    }
                }));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[AlarmHistory] 导出查询失败");
                _ = Dispatcher.BeginInvoke(new Action(() => ShowHistoryToast(fe, state,
                    _localizer.GetString("history_export_fail", "导出失败"), isError: true)));
            }
        });
    }
}
