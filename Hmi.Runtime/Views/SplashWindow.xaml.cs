using System.Reflection;
using System.Windows;

namespace Hmi.Runtime.Views;

/// <summary>
/// 启动窗口：确定加载工程后立即显示，替代主窗口加载期间的空白期。
/// 主窗口加载完成并渲染首帧后由 App 关闭本窗口（Splash → 主界面无缝切换）。
/// </summary>
public partial class SplashWindow : Window
{
    private readonly TaskCompletionSource<bool> _firstRenderedTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SplashWindow()
    {
        InitializeComponent();

        // 首帧渲染完成信号：App 在进入阻塞加载前等待它，
        // 确保 UI 线程被同步工作占住时启动画面已完整上屏
        ContentRendered += (_, _) => _firstRenderedTcs.TrySetResult(true);

        // 显示版本号（与 StartupWindow 一致）
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version != null
            ? $"v{version.Major}.{version.Minor}.{version.Build}"
            : "v1.0.0";
    }

    /// <summary>更新加载步骤文字（UI 线程安全）。</summary>
    public void Report(string message)
    {
        if (Dispatcher.CheckAccess())
            StatusText.Text = message;
        else
            Dispatcher.BeginInvoke(() => StatusText.Text = message);
    }

    /// <summary>等待启动窗口首帧渲染完成。</summary>
    public Task WaitForFirstRenderAsync() => _firstRenderedTcs.Task;
}
