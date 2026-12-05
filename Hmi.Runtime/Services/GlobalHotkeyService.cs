using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hmi.Runtime.Services;

/// <summary>
/// 系统级热键（WH_KEYBOARD_LL 低级键盘钩子）。窗口失焦、或焦点落在 WebBrowser 等 HWND
/// 子控件时依然可触发，用于「无标题栏全屏」场景下稳定呼出系统设置窗口。
///
/// 不用 RegisterHotKey：Windows 把 F12 保留给调试器，RegisterHotKey 会拒绝
/// Ctrl/Alt/Shift + F12 组合（实测返回 false），所以这里改用与 KioskLockService 同款的钩子。
/// 钩子只观察、不吞键（始终 CallNextHookEx），不影响画面内的正常按键。
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int KEY_PRESSED = 0x8000;

    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn,
        IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly Dispatcher _dispatcher;
    private readonly uint _modifiers;
    private readonly int _virtualKey;
    private readonly Action _callback;
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hook;
    private bool _keyDown;

    public GlobalHotkeyService(Window window, ModifierKeys modifiers, Key key, Action callback)
    {
        _dispatcher = window.Dispatcher;
        _modifiers = ToWin32Modifiers(modifiers);
        _virtualKey = KeyInterop.VirtualKeyFromKey(key);
        _callback = callback;
        _proc = HookCallback;
    }

    public bool TryRegister()
    {
        if (_hook != IntPtr.Zero) return true;

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
        return _hook != IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var msg = wParam.ToInt32();
                var vkCode = Marshal.ReadInt32(lParam);

                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    if (!_keyDown && vkCode == _virtualKey && MatchesModifiers())
                    {
                        _keyDown = true;
                        // 钩子回调不能直接开窗（消息泵重入），编组回 UI 线程
                        _dispatcher.BeginInvoke(new Action(_callback));
                    }
                }
                else if ((msg is WM_KEYUP or WM_SYSKEYUP) && vkCode == _virtualKey)
                {
                    _keyDown = false;
                }
            }
            catch
            {
                // 全局钩子回调里绝不能抛异常（否则可能被系统断开钩子）
            }
        }

        // 只观察不拦截：画面/网页里的 F12 等按键行为保持不变
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private bool MatchesModifiers()
    {
        if ((_modifiers & ModControl) != 0 && (GetAsyncKeyState(VK_CONTROL) & KEY_PRESSED) == 0)
            return false;
        if ((_modifiers & ModAlt) != 0 && (GetAsyncKeyState(VK_MENU) & KEY_PRESSED) == 0)
            return false;
        if ((_modifiers & ModShift) != 0 && (GetAsyncKeyState(VK_SHIFT) & KEY_PRESSED) == 0)
            return false;
        if ((_modifiers & ModWin) != 0
            && ((GetAsyncKeyState(VK_LWIN) | GetAsyncKeyState(VK_RWIN)) & KEY_PRESSED) == 0)
            return false;
        return true;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        _keyDown = false;
    }

    private static uint ToWin32Modifiers(ModifierKeys modifiers)
    {
        var result = 0u;
        if ((modifiers & ModifierKeys.Alt) != 0) result |= ModAlt;
        if ((modifiers & ModifierKeys.Control) != 0) result |= ModControl;
        if ((modifiers & ModifierKeys.Shift) != 0) result |= ModShift;
        if ((modifiers & ModifierKeys.Windows) != 0) result |= ModWin;
        return result;
    }
}
