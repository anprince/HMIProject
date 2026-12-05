using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using Hmi.Runtime.Services;

namespace Hmi.Runtime.Views;

/// <summary>
/// 运行端窗口形态：标题栏/状态栏显示与无边框全屏的切换，以及 Ctrl+Alt+F12 全局热键。
/// 工程设置 <see cref="Hmi.Core.RuntimeSettings.ShowTitleBar"/> 决定启动形态；
/// 运行时可在系统设置窗口里切换，退出或「立即保存」时写入 .hproj。
/// </summary>
public partial class MainWindow
{
    private bool _showTitleBar = true;
    private GlobalHotkeyService? _hotkey;
    private bool _systemSettingsOpen;

    internal bool AutomationShowTitleBar => _showTitleBar;

    internal string AutomationWindowState => WindowState.ToString();

    /// <summary>
    /// 切换标题栏+状态栏。show=false 时隐藏两者并最大化铺满显示器；
    /// resize=true 时按工程设计分辨率重新定窗口尺寸（窗口模式）。
    /// </summary>
    internal void ApplyTitleBarVisibility(bool show, bool resize)
    {
        _showTitleBar = show;

        TitleBarRow.Height = show ? new GridLength(32) : new GridLength(0);
        TitleBarGrid.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        StatusBarRow.Height = show ? new GridLength(28) : new GridLength(0);
        MainStatusBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

        if (show)
        {
            // 先退出最大化再装回 WindowChrome，避免在最大化状态下重挂 chrome 触发工作区重算
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, CreateWindowChrome());
            ResizeMode = ResizeMode.CanResizeWithGrip;

            if (resize && _project != null
                && _project.BaseResolution.Width > 0 && _project.BaseResolution.Height > 0)
            {
                // 设计尺寸 + chrome 可能超出工作区（小屏或高 DPI 缩放）：夹到工作区，
                // 多出来的部分交给 Viewbox 等比缩小，不再靠滚动条。
                var area = SystemParameters.WorkArea;
                Width = Math.Min(Math.Max(_project.BaseResolution.Width, MinWidth), area.Width);
                Height = Math.Min(_project.BaseResolution.Height + ChromeHeight, area.Height);
                CenterOnWorkArea();
            }
        }
        else
        {
            // WindowChrome 会把最大化限制在「工作区」（任务栏可见）；摘掉后
            // WindowStyle=None + NoResize 的最大化才会覆盖整个显示器。
            WindowChrome.SetWindowChrome(this, null);
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }

        if (_project != null)
            _project.Runtime.ShowTitleBar = show;
    }

    private static WindowChrome CreateWindowChrome() => new()
    {
        GlassFrameThickness = new Thickness(0),
        CaptionHeight = 0,
        ResizeBorderThickness = new Thickness(4),
        CornerRadius = new CornerRadius(0),
    };

    /// <summary>按工作区居中（Show 之后 WindowStartupLocation 不再生效，必须手算）。</summary>
    private void CenterOnWorkArea()
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        var area = SystemParameters.WorkArea;
        Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // 焦点落在 WebBrowser 等 HWND 子控件时窗口级按键收不到，必须装系统级钩子。
        _hotkey = new GlobalHotkeyService(this, ModifierKeys.Control | ModifierKeys.Alt, Key.F12,
            TryOpenSystemSettings);
        if (!_hotkey.TryRegister())
            Logger.Warn("[Window] Ctrl+Alt+F12 全局热键钩子安装失败，仅保留窗口内按键兜底");
    }

    /// <summary>热键入口：已有系统设置或其它模态窗时不叠窗。</summary>
    private void TryOpenSystemSettings()
    {
        if (_systemSettingsOpen) return;
        if (OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
        ShowSystemSettings();
    }

    private void DisposeHotkey()
    {
        try { _hotkey?.Dispose(); } catch { /* 退出路径忽略 */ }
        _hotkey = null;
    }
}
