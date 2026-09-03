using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>Kiosk 锁定服务——热键拦截/屏保/退出验证/开机自启</summary>
public sealed class KioskLockService : IDisposable
{
    // ─── Win32 P/Invoke ───
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_F4 = 0x73;
    private const int VK_MENU = 0x12;      // Alt 键
    private const int VK_CONTROL = 0x11;   // Ctrl 键
    private const int KEY_PRESSED = 0x8000; // GetAsyncKeyState 返回值中的"当前按下"标志位

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn,
        IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private IntPtr _hookId = IntPtr.Zero;
    private LowLevelKeyboardProc? _proc;
    private bool _isLocked;

    private readonly IAuthService _auth;
    private readonly RuntimeSettings? _settings;
    private Timer? _screenSaverTimer;
    private DateTime _lastActivity = DateTime.UtcNow;

    /// <summary>退出或被解锁时触发</summary>
    public event Action? OnUnlock;

    public bool IsLocked => _isLocked;

    public KioskLockService(IAuthService auth, RuntimeSettings? settings = null)
    {
        _auth = auth;
        _settings = settings;
    }

    /// <summary>安装键盘钩子拦截系统热键</summary>
    public void InstallHook()
    {
        if (_isLocked) return;

        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc,
            GetModuleHandle(curModule?.ModuleName ?? ""), 0);
        _isLocked = _hookId != IntPtr.Zero;  // B19: 仅 hook 成功才标记锁定

        // 启动屏保定时器
        var idleMinutes = _settings?.ScreenSaverMinutes ?? 10;
        if (idleMinutes > 0)
        {
            _screenSaverTimer = new Timer(_ => CheckScreenSaver(), null,
                TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }
    }

    /// <summary>卸载键盘钩子</summary>
    public void UninstallHook()
    {
        if (!_isLocked) return;

        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }

        _screenSaverTimer?.Dispose();
        _screenSaverTimer = null;
        _isLocked = false;

        OnUnlock?.Invoke();
    }

    /// <summary>更新最后活动时间（触摸/键鼠事件调用）</summary>
    public void Touch() => _lastActivity = DateTime.UtcNow;

    /// <summary>检查是否需要触发屏保</summary>
    private void CheckScreenSaver()
    {
        var idleMinutes = _settings?.ScreenSaverMinutes ?? 10;
        if (idleMinutes <= 0) return;

        var idle = DateTime.UtcNow - _lastActivity;
        if (idle.TotalMinutes >= idleMinutes)
        {
            // 锁定 Auth
            _auth.Lock();
            // 不实际触发 Windows 屏保，而是锁定用户会话
        }
    }

    /// <summary>键盘钩子回调——拦截系统组合键</summary>
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            int vkCode = Marshal.ReadInt32(lParam);

            // 拦截 Win 键（单独按下）
            if (vkCode == VK_LWIN || vkCode == VK_RWIN)
                return (IntPtr)1;

            // 拦截 Alt+F4
            if (vkCode == VK_F4 && (GetAsyncKeyState(VK_MENU) & KEY_PRESSED) != 0)
                return (IntPtr)1;

            // 拦截 Alt+Tab
            if (vkCode == VK_TAB && (GetAsyncKeyState(VK_MENU) & KEY_PRESSED) != 0)
                return (IntPtr)1;

            // 拦截 Ctrl+Esc
            if (vkCode == VK_ESCAPE && (GetAsyncKeyState(VK_CONTROL) & KEY_PRESSED) != 0)
                return (IntPtr)1;
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode,
        IntPtr wParam, IntPtr lParam);

    // ─── 开机自启 ───

    /// <summary>设置开机自启</summary>
    public static void SetAutoStart(bool enable)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return;

        var startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        var shortcutPath = System.IO.Path.Combine(startupPath, "HmiRuntime.lnk");

        if (enable)
        {
            if (!System.IO.File.Exists(shortcutPath))
            {
                // 创建快捷方式（简单方式：复制 .url 文件）
                try
                {
                    System.IO.File.WriteAllText(shortcutPath,
                        $"[InternetShortcut]\r\nURL=file:///{exePath}\r\n");
                }
                catch { /* 权限不足 */ }
            }
        }
        else
        {
            if (System.IO.File.Exists(shortcutPath))
            {
                try { System.IO.File.Delete(shortcutPath); } catch { }
            }
        }
    }

    /// <summary>检查是否已设置开机自启</summary>
    public static bool IsAutoStartEnabled()
    {
        var startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        return System.IO.File.Exists(System.IO.Path.Combine(startupPath, "HmiRuntime.lnk"));
    }

    public void Dispose()
    {
        UninstallHook();
    }
}
