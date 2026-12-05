using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;

namespace Hmi.Runtime.Views;

public partial class MainWindow
{
    /// <summary>处理画布软键盘按键点击：追加字符 / 退格 / 回车 / 大小写切换 / 正负号</summary>
    private void HandleScreenKeyboardKey(string key, ScreenKeyboardWidget skw)
    {
        if (_activeInput == null || !skw.IsEnabled) return;

        switch (key)
        {
            case ScreenKeyboardLogic.Backspace: // 退格
                _activeInput.Text = ScreenKeyboardLogic.BackspaceText(_activeInput.Text);
                break;

            case ScreenKeyboardLogic.Enter: // 回车确认：触发当前输入框失焦写回
                _activeInput.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                break;

            case ScreenKeyboardLogic.Shift: // 大小写切换
                _keyboardShift = !_keyboardShift;
                break;

            case ScreenKeyboardLogic.ToggleSign: // 正负号切换（数字键盘）
                _activeInput.Text = ScreenKeyboardLogic.ToggleSignText(_activeInput.Text);
                break;

            default: // 普通字符追加
                if (!ScreenKeyboardLogic.IsNumericKeyAllowed(key, skw.IsNumeric))
                    return; // 数字键盘仅允许数字/小数点/符号
                var text = ScreenKeyboardLogic.ApplyCase(key, !skw.IsNumeric && _keyboardShift);
                _activeInput.Text += text;
                _activeInput.CaretIndex = _activeInput.Text.Length;
                break;
        }
    }

    private void NumKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            _keyboardBuffer += btn.Content.ToString();
            KeyboardInput.Text = _keyboardBuffer;
            if (_activeInput != null)
                _activeInput.Text = _keyboardBuffer;
        }
    }

    private void DelKey_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboardBuffer.Length > 0)
            _keyboardBuffer = _keyboardBuffer[..^1];
        KeyboardInput.Text = _keyboardBuffer;
        if (_activeInput != null)
            _activeInput.Text = _keyboardBuffer;
    }

    private void ClrKey_Click(object sender, RoutedEventArgs e)
    {
        _keyboardBuffer = "";
        KeyboardInput.Text = "";
        if (_activeInput != null) _activeInput.Text = "";
    }

    private void EnterKey_Click(object sender, RoutedEventArgs e)
    {
        KeyboardOverlay.Visibility = Visibility.Collapsed;
        _activeInput = null;
    }

    private void ShowKeyboard(TextBox input)
    {
        _activeInput = input;
        _keyboardBuffer = input.Text;
        KeyboardInput.Text = _keyboardBuffer;
        KeyboardOverlay.Visibility = Visibility.Visible;
    }

    // 软键盘状态
    private TextBox? _activeInput;

    private string _keyboardBuffer = "";

    private bool _keyboardShift; // ScreenKeyboard 大小写状态（true=小写）
}
