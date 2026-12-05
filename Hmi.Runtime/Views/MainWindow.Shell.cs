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

    private void Window_TouchDown(object? sender, TouchEventArgs e)
    {
        _auth.Touch(); // 重置会话超时
        _kiosk?.Touch(); // 重置屏保计时
        var pt = e.GetTouchPoint(this).Position;

        // 浮动小键盘/就地编辑区域内的触摸必须原样放行：在此设 Handled=true 会取消 WPF 的
        // touch→mouse 提升，导致键盘按钮的 Click 永远不触发（键盘改成浮动后会盖在画面上，
        // 触点落在画面控件矩形内，HitTestWidget 会误命中并吞掉事件）。
        if (_keypad.ContainsPoint(pt) || _keypad.IsInlineEditing) return;

        // 弹窗（含遮罩）上的触摸原样放行：遮罩要能触发"点窗外关闭"、弹窗内控件要能正常点击；
        // 交给 HitTestWidget 会被判成画面控件而 Handled=true。
        if (IsPointOverPopup(pt)) return;

        // 画面控件按「设计坐标」命中：Viewbox 会把视觉等比缩放，窗口坐标 ≠ 设计坐标，
        // 必须让 WPF 做逆向变换（同时吸收标题栏行高与留边偏移）。键盘/弹窗的命中仍用窗口坐标。
        var hit = HitTestWidget(e.GetTouchPoint(ScreenHost).Position);
        if (hit != null)
        {
            e.Handled = true;
        }
    }

    private void Window_TouchMove(object? sender, TouchEventArgs e)
    {
        _auth.Touch();
        _kiosk?.Touch();
        // Touch drag for sliders, etc.
        e.Handled = true;
    }

    private void Window_ManipulationStarting(object? sender, ManipulationStartingEventArgs e)
    {
        _auth.Touch();
        _kiosk?.Touch();
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.All;
        e.Handled = true;
    }

    /// <summary>触摸命中检测：顶层 → 主画面 → 中层 → 底层（各层均可交互）</summary>
    private Widget? HitTestWidget(Point pt)
    {
        // 顶层优先
        if (_currentTopScreen != null)
        {
            for (int i = _currentTopScreen.Widgets.Count - 1; i >= 0; i--)
            {
                var w = _currentTopScreen.Widgets[i];
                if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                    pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                    return w;
            }
        }

        // 主画面次之
        for (int i = _currentMainScreen.Widgets.Count - 1; i >= 0; i--)
        {
            var w = _currentMainScreen.Widgets[i];
            if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                return w;
        }

        // 中层再次之
        if (_currentMiddleScreen != null)
        {
            for (int i = _currentMiddleScreen.Widgets.Count - 1; i >= 0; i--)
            {
                var w = _currentMiddleScreen.Widgets[i];
                if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                    pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                    return w;
            }
        }

        // 底层最后
        if (_currentBottomScreen != null)
        {
            for (int i = _currentBottomScreen.Widgets.Count - 1; i >= 0; i--)
            {
                var w = _currentBottomScreen.Widgets[i];
                if (pt.X >= w.X && pt.X <= w.X + w.Width &&
                    pt.Y >= w.Y && pt.Y <= w.Y + w.Height)
                    return w;
            }
        }

        return null;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_servicesStopped)
        {
            e.Cancel = false; // 退出流程已确认且服务已清理，允许窗口关闭（兜底 Dispose 在 Closed 后执行）
            return;
        }
        e.Cancel = true; // Kiosk mode: prevent Alt+F4
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.SwitchTheme();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        // 退出权限检查（此前是 TODO 挂着，PasswordExit 死设置）：工程开启「退出时验证管理员密码」时，
        // 当前账号须持有系统配置权限；不足时弹一次性管理员凭证验证，取消则不退出。
        if (_project?.Runtime.PasswordExit == true && !_auth.HasPermission(Permission.SystemConfig))
        {
            var verify = new Dialogs.CredentialDialog(_auth, Permission.SystemConfig,
                "退出运行系统需要管理员验证\n请选择拥有系统配置权限的账号")
                { Owner = this };
            if (verify.ShowDialog() != true)
            {
                Audit("ExitDenied", "Exit cancelled: admin verification failed");
                return;
            }
        }

        var confirm = new Dialogs.ConfirmDialog("退出运行系统", "确认退出运行系统?", "退出", "取消")
        {
            Owner = this
        };
        if (confirm.ShowDialog() == true)
        {
            Audit("Exit", $"Runtime shutdown, user={_auth.CurrentUser?.Username ?? "(未登录)"}");

            // 触发 OnProjectUnload 全局脚本
            _ = _scriptExecutor.ExecuteGlobalTriggerAsync(ScriptTriggerType.OnProjectUnload);

            ShutdownServices();
            // 退出时只保存方案文件（.hproj），不再把运行时数据（modbuspro.dat/delta / runtime.db）
            // 回写打包进 .hproj 单文件。数据按方案隔离存放在 Data\RuntimeData\<方案名>\，
            // 替换方案文件不丢数据；迁移整目录即迁移全部。
            // 保存方案走 SaveAsync（内部临时文件 + 原子替换，不会出现"界面卡死"假象）。
            KickOffRepackageAndShutdown();
        }
    }

    /// <summary>
    /// 退出最后一步：后台保存方案文件（仅写 .hproj，不含运行时数据），
    /// 等待在途落库写入收尾（限时 2 秒），然后关闭窗口。
    /// 保存经 SaveAsync 在独立线程执行且不被等待（保持"立即退出"体感）；
    /// 极端情况（关机/杀进程）会留下 .tmp，下次启动可识别提示。
    /// </summary>
    private void KickOffRepackageAndShutdown()
    {
        // 1) 方案保存：仅单文件 .hproj 需要回写
        if (_project != null
            && !string.IsNullOrEmpty(_projectSourcePath)
            && _projectSourcePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
        {
            // 捕获快照，避免后台任务持有 UI 引用
            var project = _project;
            var targetPath = _projectSourcePath;

            _ = Task.Run(async () =>
            {
                try
                {
                    await _projectService.SaveAsync(project, targetPath)
                        .ConfigureAwait(false);
                    System.Diagnostics.Debug.WriteLine($"[ProjectSave] 方案已保存: {targetPath}");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ProjectSave] 方案保存失败: {ex.Message}");
                    System.IO.File.WriteAllText(
                        targetPath + ".writefail.log",
                        $"[{DateTime.Now}] SaveAsync 失败: {ex.Message}\n{ex.StackTrace}");
                }
            });
        }

        // 2) 收尾：审计/报警/采样落库都是 fire-and-forget，直接 Shutdown 会把最后几条记录掐断，
        //    因此限时等待在途写入完成（正常为空，立即返回；最坏 2 秒兜底）。
        _ = Task.Run(async () =>
        {
            try
            {
                if (!await _auditRepo.DrainAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
                    Logger.Warn("[Exit] 仍有在途写入未落库（等待 2s 超时）");
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[Exit] 等待在途写入落库失败");
            }

            _ = Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));
        });
    }

    /// <summary>
    /// 集中停止所有由本窗口管理的服务与定时器（幂等，可安全重复调用）。
    /// 主路径：Exit_Click；兜底：OnClosed 后的 IDisposable.Dispose()。
    /// </summary>
    private void ShutdownServices()
    {
        if (_servicesStopped) return;
        _servicesStopped = true;

        try { _auth.Logout(); } catch { /* 未登录等场景忽略 */ }
        try { _scriptScheduler.StopAll(); } catch { }
        try { _scriptExecutor.Stop(); } catch { }
        try { _uiTimer.Stop(); } catch { }
        try { _idleTimer.Stop(); } catch { }          // 旧退出流程遗漏
        try { _animTimer.Stop(); } catch { }
        try { _sliderDebounceTimer?.Stop(); } catch { }
        try { _engine.Stop(); } catch { }
        try { _alarmService.Stop(); } catch { }       // 旧退出流程遗漏
        try { _trendBuffer.Stop(); } catch { }        // 旧退出流程遗漏
        try { _perf.Stop(); } catch { }               // 旧退出流程遗漏
        _modbus.Stop(); // 自身幂等：停 Server → 全量落盘 → 释放池

        try { _kiosk?.Dispose(); } catch { }          // 旧退出流程遗漏
        _kiosk = null;

        DisposeHotkey();

        // 优雅断开全部 PLC 连接并停止重连循环（限时等待，不卡退出流程）。
        // 工业设备连接数有限，非优雅断开（TCP RST）会占用对端连接资源直到对端超时。
        try { _dm.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)); }
        catch (Exception ex) { Logger.Warn(ex, "[Exit] DeviceManager dispose failed or timed out"); }
    }

    /// <summary>窗口关闭兜底清理：无论从哪条路径关闭，都保证服务被停止。</summary>
    public void Dispose() => ShutdownServices();

    /// <summary>安装 Kiosk 锁定（如果工程设置启用）</summary>
    private void InstallKioskIfNeeded()
    {
        if (_project?.Runtime.KioskMode == true)
        {
            _kiosk = new KioskLockService(_auth, _project.Runtime);
            _kiosk.InstallHook();
        }
    }

    /// <summary>
    /// 用户管理是否启用：工程里配置了至少一个用户。
    /// 对标威纶通「权限是选配的」（对象没设类别谁都能操作）：空用户表 = 未启用用户管理，
    /// 写值/确认报警沿用旧行为不设闸（运行端自动带内置 admin 兜底）；配了用户才启用完整权限体系。
    /// </summary>
    private bool UserManagementEnabled => (_project?.Users.Count ?? 0) > 0;

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        // 已登录 → 弹出账号菜单（修改密码 / 登出）；未登录 → 直接弹登录框。
        // 画面上的「用户登录」元件（UserLoginWidget）点击走 ToggleLogin：已登录直接登出，对标威纶通。
        if (_auth.IsLoggedIn)
        {
            var menu = new System.Windows.Controls.ContextMenu();

            var changePwd = new System.Windows.Controls.MenuItem { Header = "修改密码…" };
            changePwd.Click += (_, _) => ShowChangePasswordDialog();
            menu.Items.Add(changePwd);

            var logout = new System.Windows.Controls.MenuItem { Header = "登出" };
            logout.Click += (_, _) => _auth.Logout();
            menu.Items.Add(logout);

            menu.PlacementTarget = LoginBtn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
            return;
        }

        ToggleLogin();
    }

    /// <summary>登录/登出切换：未登录弹登录框；已登录直接登出（供状态栏与画面登录元件共用）。</summary>
    private void ToggleLogin()
    {
        if (_auth.IsLoggedIn)
        {
            _auth.Logout();
            return;
        }

        var loginDlg = new Dialogs.CredentialDialog(_auth) { Owner = this };
        loginDlg.ShowDialog();
        RefreshUserDisplays();
    }

    /// <summary>修改密码对话框：验证旧密码后在内存会话中生效（不回写工程文件，Studio 端才是持久修改）。</summary>
    private void ShowChangePasswordDialog()
    {
        var user = _auth.CurrentUser;
        if (user == null)
        {
            MessageBox.Show("尚未登录，无法修改密码。", "HMI Runtime", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Dialogs.ChangePasswordDialog(_auth, user.Username) { Owner = this };
        dlg.ShowDialog();
    }

    /// <summary>
    /// 回填画面上的用户元件（UserLoginWidget）——「当前用户」显示文本 与 登录/登出按钮标签。
    /// 登录/登出/超时后与画面重建后各调一次。
    /// </summary>
    private void RefreshUserDisplays()
    {
        var loggedIn = _auth.IsLoggedIn;

        var text = _auth.CurrentUser is { } cu
            ? $"{(string.IsNullOrEmpty(cu.DisplayName) ? cu.Username : cu.DisplayName)}（级别 {cu.SecurityLevel}）"
            : _localizer.GetString("not_logged_in", "未登录");

        var loginLabel = loggedIn
            ? _localizer.GetString("logout", "登出")
            : _localizer.GetString("login", "登录");

        // 画面宿主 + 打开中的弹窗内容都要回填（弹窗里的"当前用户"元件也会跟着登录状态变）
        foreach (var root in VisibleRenderRoots())
        {
            foreach (var fe in CollectDescendants(root))
            {
                if (fe is System.Windows.Controls.TextBlock tb && tb.Tag as string == "UserDisplayText")
                    tb.Text = text;
                else if (fe is System.Windows.Controls.Button btn && btn.Tag is UserLoginWidget ulw
                         && ulw.DisplayMode == UserLoginDisplayMode.Login)
                    btn.Content = loginLabel;
            }
        }
    }

    /// <summary>深度遍历可视树（不含重复进入同一对象的场景，ScreenHost 子树规模有限）。</summary>
    private static IEnumerable<System.Windows.DependencyObject> CollectDescendants(System.Windows.DependencyObject root)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var desc in CollectDescendants(child))
                yield return desc;
        }
    }

    private void SimBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_simPanel == null || !_simPanel.IsVisible)
        {
            _simPanel = new SimValuePanel { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            _simPanel.Closed += (_, _) => _simPanel = null;
            _simPanel.Show();
        }
        else
        {
            _simPanel.Close();
        }
    }

    private void LogBtn_Click(object sender, RoutedEventArgs e)
    {
        var logViewer = new LogViewer { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        logViewer.ShowDialog();
    }

    private void SystemConsole_Click(object sender, RoutedEventArgs e) => ShowSystemSettings();

    /// <summary>
    /// 打开系统设置（状态栏齿轮与 Ctrl+Alt+F12 共用入口）。
    /// 窗口本身不再整窗要求 SystemConfig：设备连接页自己上锁，退出仍按 PasswordExit 验证。
    /// </summary>
    private void ShowSystemSettings()
    {
        if (_systemSettingsOpen) return;

        if (_project == null)
        {
            MessageBox.Show("当前未加载工程。", "系统设置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _systemSettingsOpen = true;
        try
        {
            var dlg = new SystemConsoleWindow(
                _project, _dm, _driverFactory, _projectService, _projectSourcePath,
                _auth, _localizer,
                getTitleBarVisible: () => _showTitleBar,
                setTitleBarVisible: show =>
                {
                    ApplyTitleBarVisibility(show, resize: true);
                    Audit("TitleBarToggled", show
                        ? "标题栏/状态栏已显示"
                        : "标题栏/状态栏已隐藏（无边框全屏）");
                })
            {
                Owner = this,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            dlg.ShowDialog();

            // 退出流程放在窗口关闭之后：现有 Exit_Click 会再弹管理员验证/确认框
            if (dlg.ExitRequested)
                Exit_Click(this, new RoutedEventArgs());
        }
        finally
        {
            _systemSettingsOpen = false;
        }
    }

    private void PerfBtn_Click(object sender, RoutedEventArgs e)
    {
        var panel = new PerfPanel(_perf) { Owner = this, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        panel.ShowDialog();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        _kiosk?.Touch();
        if (e.Key == Key.Escape)
            Exit_Click(sender, e);
    }

    private bool _servicesStopped;

    private KioskLockService? _kiosk;

    private SimValuePanel? _simPanel;
}
