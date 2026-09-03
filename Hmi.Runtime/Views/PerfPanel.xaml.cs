using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Hmi.Engine;

namespace Hmi.Runtime.Views;

public partial class PerfPanel : Window
{
    private readonly PerformanceMonitor _monitor;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _frameCount;
    private DateTime _lastFrameTime = DateTime.Now;

    public PerfPanel(PerformanceMonitor monitor)
    {
        InitializeComponent();
        _monitor = monitor;

        _timer.Tick += (_, _) => RefreshDisplay();
        _timer.Start();

        // 帧率计数
        CompositionTarget.Rendering += (_, _) => _frameCount++;
    }

    private void RefreshDisplay()
    {
        var snap = _monitor.Snapshot;

        // 每秒帧率
        var elapsed = DateTime.Now - _lastFrameTime;
        if (elapsed.TotalSeconds > 0)
        {
            snap.FrameRate = _frameCount / elapsed.TotalSeconds;
            _frameCount = 0;
            _lastFrameTime = DateTime.Now;
        }

        ScanHzText.Text = $"{snap.ScanRateHz} Hz";
        FpsText.Text = $"{snap.FrameRate:F1} FPS";
        SuccessBar.Value = snap.SuccessRate;
        SuccessBar.Foreground = snap.SuccessRate > 99 ? System.Windows.Media.Brushes.Green : System.Windows.Media.Brushes.OrangeRed;
        LatencyText.Text = $"{snap.AvgLatencyMs:F2} ms";
        TagCountText.Text = $"{snap.TotalTags}";
        UpdateRateText.Text = $"{snap.UpdateCount}/s";
        MemoryText.Text = $"{snap.MemoryMB} MB";
        StatusText.Text = $"性能监控 - {snap.Timestamp:HH:mm:ss}";
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _frameCount = 0;
        _lastFrameTime = DateTime.Now;
    }
}
