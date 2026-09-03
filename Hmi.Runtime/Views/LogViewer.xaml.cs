using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Hmi.Runtime.Views;

/// <summary>日志查看器——实时查看 NLog 日志文件</summary>
public partial class LogViewer : Window
{
    private readonly ObservableCollection<string> _allLines = new();
    private readonly string _logDir;

    public LogViewer()
    {
        InitializeComponent();

        // NLog 默认日志目录
        _logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        RefreshLogs();
    }

    private void RefreshLogs()
    {
        _allLines.Clear();
        LogList.ItemsSource = _allLines;

        try
        {
            if (!Directory.Exists(_logDir)) return;

            // 读取今天的日志文件（只读 Runtime 自己的日志，避免误读同目录下的 Studio 日志）
            var todayFile = Directory.GetFiles(_logDir, $"Runtime-{DateTime.Now:yyyy-MM-dd}.log")
                .OrderByDescending(f => f).FirstOrDefault();
            if (todayFile == null)
                todayFile = Directory.GetFiles(_logDir, "Runtime-*.log").OrderByDescending(f => f).FirstOrDefault();
            // 兼容历史旧版无前缀日志文件
            if (todayFile == null)
                todayFile = Directory.GetFiles(_logDir, "*.log")
                    .Where(f => !Path.GetFileName(f).StartsWith("Studio-", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f).FirstOrDefault();

            if (todayFile != null)
            {
                var lines = File.ReadAllLines(todayFile).Reverse().Take(500).Reverse();
                foreach (var line in lines)
                    _allLines.Add(line);
            }
            else
            {
                _allLines.Add("[Info] 未找到日志文件");
            }
        }
        catch (System.Exception ex)
        {
            _allLines.Add($"[Error] 读取日志失败: {ex.Message}");
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        // 防止 XAML 初始化时控件尚未加载完成就触发事件
        if (LevelFilter == null || SearchBox == null || LogList == null) return;

        var filter = (LevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
        var search = SearchBox.Text?.Trim() ?? "";

        var filtered = _allLines.AsEnumerable();

        if (filter != "All")
            filtered = filtered.Where(l => l.Contains($"[{filter}]") || l.Contains(filter));

        if (!string.IsNullOrEmpty(search))
            filtered = filtered.Where(l => l.Contains(search, System.StringComparison.OrdinalIgnoreCase));

        LogList.ItemsSource = new ObservableCollection<string>(filtered);
    }

    private void LevelFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshLogs();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _allLines.Clear();
        LogList.ItemsSource = _allLines;
    }
}
