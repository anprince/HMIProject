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

    /// <summary>把小键盘浮动到触发控件附近：下方优先 → 上方翻转 → 边界夹取。</summary>
    private void PositionKeypadNear(FrameworkElement owner)
    {
        try
        {
            // TransformToVisual 自动处理画面缩放与 ScrollViewer 滚动，无需关心 ScreenHost 变换
            var origin = owner.TransformToVisual(this).Transform(new Point(0, 0));
            var kh = NumericKeypadOverlay.Height;
            var hostH = FloatingKeypadHost.ActualHeight;

            var left = origin.X;
            var top = origin.Y + owner.ActualHeight + 4;   // 默认：控件正下方
            if (top + kh > hostH - 8)                       // 下方空间不足 → 翻到控件上方
                top = origin.Y - kh - 4;
            if (top < 8)                                    // 上下都放不下 → 贴底，再由夹取修正
                top = hostH - kh - 8;

            SetKeypadPosition(left, top);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "[Keypad] 定位到触发控件附近失败，回退到窗口中央");
            CenterKeypad();
        }
    }

    private void CenterKeypad() => SetKeypadPosition(
        (FloatingKeypadHost.ActualWidth - NumericKeypadOverlay.Width) / 2,
        (FloatingKeypadHost.ActualHeight - NumericKeypadOverlay.Height) / 2);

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

    /// <summary>
    /// 弹出数字小键盘：以当前缓存值初始化并进入"全选覆盖"态，面板浮动到触发控件附近。
    /// 弹出即整段选中，用户无需先按 CLR 清零；手动点击预览框或按 ←/→ 后转入插入/追加模式。
    /// </summary>
    private void ShowNumericKeypad(NumericWidget w, FrameworkElement owner)
    {
        CloseNumericInput(); // 收掉上一次的键盘/就地编辑（未提交的内容随之丢弃）

        _numericWidget = w;
        _numericOwner = owner;

        // 初始值按控件小数位格式化，与画面显示保持一致
        var initVal = RawValue.ToDouble(_cache.Get(w.GetBindingKey() ?? "").Raw);
        _numEditor.Reset(initVal.ToString($"F{w.Decimals}", CultureInfo.InvariantCulture));
        SyncNumericInput();

        KeypadTitleText.Text = string.IsNullOrEmpty(w.Unit)
            ? "数值输入"
            : $"数值输入（{w.Unit}）";

        _keypadUserMoved = false;
        _keypadDragging = false;
        NumericKeypadOverlay.Visibility = Visibility.Visible;
        PositionKeypadNear(owner);

        // 预览框抢焦点，便于外接键盘直接输入；窗口层 PreviewKeyDown 兜底捕获其余按键
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (NumericKeypadOverlay.Visibility == Visibility.Visible)
                NumericInput.Focus();
        }), DispatcherPriority.Input);
    }

    private void NumPadKey_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        if (sender is Button b && b.Content is string s)
        {
            _numEditor.Input(s);
            SyncNumericInput();
        }
    }

    private void NumPadDot_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Input("."); // 小数点唯一性由编辑器保证
        SyncNumericInput();
    }

    private void NumPadSign_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.ToggleSign();
        SyncNumericInput();
    }

    private void NumPadDel_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Backspace();
        SyncNumericInput();
    }

    private void NumPadClr_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.Clear();
        SyncNumericInput();
    }

    private void NumPadLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.MoveCaret(-1);
        SyncNumericInput();
    }

    private void NumPadRight_Click(object sender, RoutedEventArgs e)
    {
        if (_numericWidget == null) return;
        _numEditor.MoveCaret(1);
        SyncNumericInput();
    }

    private void NumPadCancel_Click(object sender, RoutedEventArgs e) => CloseNumericKeypad();

    private void NumPadOk_Click(object sender, RoutedEventArgs e)
    {
        var w = _numericWidget;
        if (w != null)
        {
            if (_numEditor.TryGetValue(out var val))
                WriteNumericValue(w, val);
            else
                StatusMessageText.Text = "数值无效，未写入";
        }
        CloseNumericKeypad();
    }

    /// <summary>收起小键盘并复位状态（不写入）。</summary>
    private void CloseNumericKeypad()
    {
        NumericKeypadOverlay.Visibility = Visibility.Collapsed;
        _numericWidget = null;
        _numericOwner = null;
        _keypadUserMoved = false;
        _keypadDragging = false;
        _numEditor.Reset("0");
    }

    /// <summary>收起小键盘与就地编辑框（不提交）。画面重建/导航前调用，避免状态残留。</summary>
    private void CloseNumericInput()
    {
        CloseInlineEditor(false);
        CloseNumericKeypad();
    }

    /// <summary>把编辑器状态刷到预览框（文本 + 选区/插入符）。</summary>
    private void SyncNumericInput()
    {
        _syncingNumericInput = true;
        try
        {
            if (NumericInput.Text != _numEditor.Text)
                NumericInput.Text = _numEditor.Text;
            NumericInput.Select(_numEditor.SelectionStart, _numEditor.SelectionLength);
        }
        finally
        {
            _syncingNumericInput = false;
        }
    }

    /// <summary>
    /// 用户在预览框点击/拖选：把选区或插入符位置同步回编辑器，从覆盖态转入插入模式。
    /// 程序同步（SyncNumericInput）触发的该事件被抑制，避免回写死循环。
    /// </summary>
    private void NumericInput_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingNumericInput || _numericWidget == null) return;
        if (NumericInput.SelectionLength > 0)
            _numEditor.SetSelection(NumericInput.SelectionStart, NumericInput.SelectionLength);
        else
            _numEditor.SetCaret(NumericInput.SelectionStart);
    }

    private void KeypadTitleBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _keypadDragging = true;
        _keypadDragStart = e.GetPosition(FloatingKeypadHost);
        _keypadOriginX = Canvas.GetLeft(NumericKeypadOverlay);
        _keypadOriginY = Canvas.GetTop(NumericKeypadOverlay);
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_keypadDragging) return;
        var p = e.GetPosition(FloatingKeypadHost);
        _keypadUserMoved = true; // 手动拖动后本次不再自动重定位
        SetKeypadPosition(_keypadOriginX + (p.X - _keypadDragStart.X),
                          _keypadOriginY + (p.Y - _keypadDragStart.Y));
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_keypadDragging) return;
        _keypadDragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        _keypadDragging = true;
        _keypadDragStart = e.GetTouchPoint(FloatingKeypadHost).Position;
        _keypadOriginX = Canvas.GetLeft(NumericKeypadOverlay);
        _keypadOriginY = Canvas.GetTop(NumericKeypadOverlay);
        ((UIElement)sender).CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_keypadDragging) return;
        var p = e.GetTouchPoint(FloatingKeypadHost).Position;
        _keypadUserMoved = true;
        SetKeypadPosition(_keypadOriginX + (p.X - _keypadDragStart.X),
                          _keypadOriginY + (p.Y - _keypadDragStart.Y));
        e.Handled = true;
    }

    private void KeypadTitleBar_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_keypadDragging) return;
        _keypadDragging = false;
        ((UIElement)sender).ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    /// <summary>
    /// 收起浮动小键盘，转为在数值控件上就地编辑（外接键鼠直通）。
    /// 编辑器状态（含全选/光标）原样迁移到就地编辑框，因此首次物理按键仍是"覆盖整段"。
    /// </summary>
    private void SwitchToInlineEditing(Action<NumericKeypadEditor>? apply)
    {
        var w = _numericWidget;
        var owner = _numericOwner;
        if (w == null || owner == null) return;

        apply?.Invoke(_numEditor);
        NumericKeypadOverlay.Visibility = Visibility.Collapsed;

        var tb = new TextBox
        {
            Text = _numEditor.Text,
            FontSize = 16, // 与 ScreenRenderer.RenderNumeric 保持一致
            FontFamily = string.IsNullOrEmpty(w.FontFamily)
                ? FontFamily
                : new System.Windows.Media.FontFamily(w.FontFamily),
            FontWeight = w.FontWeight switch { WidgetFontWeight.Bold => FontWeights.Bold, _ => FontWeights.Normal },
            FontStyle = w.FontStyle switch { WidgetFontStyle.Italic => FontStyles.Italic, _ => FontStyles.Normal },
            Foreground = new SolidColorBrush(ToMediaColor(w.FontColor)),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            MaxLength = NumericKeypadEditor.MaxLength,
            TextAlignment = w.TextAlignment switch
            {
                WidgetTextAlignment.Left => TextAlignment.Left,
                WidgetTextAlignment.Right => TextAlignment.Right,
                WidgetTextAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Center
            },
            VerticalContentAlignment = w.VerticalAlignment switch
            {
                WidgetVerticalAlignment.Top => VerticalAlignment.Top,
                WidgetVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                WidgetVerticalAlignment.Stretch => VerticalAlignment.Stretch,
                _ => VerticalAlignment.Center
            }
        };
        InputMethod.SetIsInputMethodEnabled(tb, false); // 禁用 IME，避免中文输入法干扰数字输入
        tb.PreviewTextInput += InlineEditor_PreviewTextInput;
        tb.TextChanged += InlineEditor_TextChanged;
        tb.LostFocus += InlineEditor_LostFocus;

        // 就地编辑框挂在 ScreenHost（Canvas，坐标=控件坐标）上，随画面滚动自动跟随
        var host = new Border
        {
            Width = w.Width,
            Height = w.Height,
            Background = new SolidColorBrush(ToMediaColor(w.BackgroundColor ?? new ColorArgb(255, 255, 255, 255))),
            BorderBrush = new SolidColorBrush(ToMediaColor(w.BorderBrush ?? new ColorArgb(255, 200, 200, 200))),
            BorderThickness = new Thickness(w.BorderThickness),
            CornerRadius = new CornerRadius(w.BorderRadius),
            Child = tb
        };
        Canvas.SetLeft(host, w.X);
        Canvas.SetTop(host, w.Y);
        Panel.SetZIndex(host, 9999);
        ScreenHost.Children.Add(host);

        _inlineHost = host;
        _inlineEditor = tb;
        _editingWidget = w;
        _editingOwner = owner;
        owner.Visibility = Visibility.Hidden; // 隐藏原控件，视觉上就是"控件本身在编辑"

        // 面板态字段必须清空：就地编辑期间由 _editingWidget 独占该控件，
        // 否则 _numericWidget 残留会让 UpdateDisplayValues 长期跳过这个控件的刷新。
        _numericWidget = null;
        _numericOwner = null;

        if (_numEditor.SelectAll)
            tb.SelectAll();
        else
            tb.CaretIndex = Math.Min(_numEditor.CaretIndex, tb.Text.Length);

        UpdateInlineValidity();

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_inlineEditor, tb)) tb.Focus();
        }), DispatcherPriority.Input);
    }

    /// <summary>就地编辑只允许数字、小数点、负号，其余字符直接拦截。</summary>
    private void InlineEditor_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var ch in e.Text)
        {
            if (!char.IsDigit(ch) && ch != '.' && ch != '-')
            {
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>实时校验：非法文本或超出 Min/Max 时标红。</summary>
    private void InlineEditor_TextChanged(object sender, TextChangedEventArgs e)
        => UpdateInlineValidity();

    private void UpdateInlineValidity()
    {
        if (_inlineEditor == null || _editingWidget == null) return;
        var w = _editingWidget;
        var invalid = !TryParseNumericText(_inlineEditor.Text, out var val) || val < w.Min || val > w.Max;
        _inlineEditor.Foreground = new SolidColorBrush(invalid ? ResolveDangerColor() : ToMediaColor(w.FontColor));
    }

    private void InlineEditor_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_inlineCommitting) return;
        CloseInlineEditor(true); // 失焦视为确认（Enter 或点到别处）
    }

    /// <summary>结束就地编辑：commit=true 时写 PLC；随后恢复原控件显示。</summary>
    private void CloseInlineEditor(bool commit)
    {
        var w = _editingWidget;
        var tb = _inlineEditor;
        var host = _inlineHost;
        if (w == null || tb == null || host == null) return;

        _inlineCommitting = true;
        try
        {
            if (commit && TryParseNumericText(tb.Text, out var val))
                WriteNumericValue(w, val);

            ScreenHost.Children.Remove(host);
            tb.PreviewTextInput -= InlineEditor_PreviewTextInput;
            tb.TextChanged -= InlineEditor_TextChanged;
            tb.LostFocus -= InlineEditor_LostFocus;
        }
        finally
        {
            _inlineCommitting = false;
            if (_editingOwner != null)
                _editingOwner.Visibility = Visibility.Visible;
            _editingWidget = null;
            _editingOwner = null;
            _inlineEditor = null;
            _inlineHost = null;
        }
    }

    private static bool TryParseNumericText(string? text, out double value)
    {
        value = 0;
        var s = (text ?? "").Trim();
        if (s.Length == 0 || s is "-" or "." or "-.") return false;
        if (s.EndsWith('.')) s = s[..^1]; // "12." 视为 12
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private Color ResolveDangerColor()
    {
        if (TryFindResource("ThemeDangerColor") is SolidColorBrush brush) return brush.Color;
        if (TryFindResource("ThemeDangerColor") is Color c) return c;
        return Colors.Red;
    }

    /// <returns>true 表示该按键已被消费（阻止继续路由）。</returns>
    private bool HandleKeypadPhysicalKey(Key key)
    {
        // 系统级组合键（Ctrl/Alt/Win + X）不拦截
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            if (key == Key.A) // Ctrl+A 全选
            {
                _numEditor.SelectAllRange();
                SyncNumericInput();
                return true;
            }
            return false;
        }

        switch (key)
        {
            case Key.Enter:
                NumPadOk_Click(this, new RoutedEventArgs());
                return true;
            case Key.Escape:
                CloseNumericKeypad();
                return true;
            case Key.Back:
                SwitchToInlineEditing(ed => ed.Backspace());
                return true;
            case Key.Delete:
                SwitchToInlineEditing(ed => ed.Delete());
                return true;
            case Key.Left:
                SwitchToInlineEditing(ed => ed.MoveCaret(-1));
                return true;
            case Key.Right:
                SwitchToInlineEditing(ed => ed.MoveCaret(1));
                return true;
            case Key.Home:
                SwitchToInlineEditing(ed => ed.SetCaret(0));
                return true;
            case Key.End:
                SwitchToInlineEditing(ed => ed.SetCaret(ed.Text.Length));
                return true;
            default:
                var token = KeyToNumericToken(key);
                if (token == null) return true; // 其余按键一律吞掉，避免焦点漂移
                SwitchToInlineEditing(ed => ed.Input(token));
                return true;
        }
    }

    private static string? KeyToNumericToken(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(CultureInfo.InvariantCulture),
        >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(CultureInfo.InvariantCulture),
        Key.OemPeriod or Key.Decimal => ".",
        Key.OemMinus or Key.Subtract => "-",
        _ => null
    };

    /// <summary>触点是否落在浮动小键盘矩形内（用于窗口级触摸事件的短路守卫）。</summary>
    private bool IsPointOverKeypad(Point ptWindow)
    {
        if (NumericKeypadOverlay.Visibility != Visibility.Visible) return false;
        var left = Canvas.GetLeft(NumericKeypadOverlay);
        var top = Canvas.GetTop(NumericKeypadOverlay);
        return ptWindow.X >= left && ptWindow.X <= left + NumericKeypadOverlay.Width
            && ptWindow.Y >= top && ptWindow.Y <= top + NumericKeypadOverlay.Height;
    }

    /// <summary>
    /// 窗口级隧道按键：小键盘打开时接管外接键盘 —— Enter 提交、Esc 放弃、
    /// 其余可编辑键（数字/小数点/负号/退格/方向键）收起面板并转为控件内就地编辑。
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (NumericKeypadOverlay.Visibility == Visibility.Visible && _numericWidget != null && _numericOwner != null)
        {
            e.Handled = HandleKeypadPhysicalKey(e.Key);
            return;
        }

        // 就地编辑中：Enter 提交、Esc 放弃，其余按键放行给编辑框
        if (_inlineEditor != null && _editingWidget != null)
        {
            if (e.Key == Key.Enter)
            {
                CloseInlineEditor(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseInlineEditor(false);
                e.Handled = true;
            }
        }
    }

    // 软键盘状态
    private TextBox? _activeInput;

    private string _keyboardBuffer = "";

    private bool _keyboardShift; // ScreenKeyboard 大小写状态（true=小写）

    // ─── 数字小键盘状态（威纶通 EBPro 风格：浮动跟随 + 全选覆盖/插入编辑）───
    private NumericWidget? _numericWidget;

    private FrameworkElement? _numericOwner;   // 触发控件（浮动定位与就地编辑的宿主）

    private readonly NumericKeypadEditor _numEditor = new();

    private bool _syncingNumericInput;         // 程序同步预览框时抑制 SelectionChanged 回写

    private bool _keypadUserMoved;             // 用户拖过键盘后本次不再自动重定位

    private bool _keypadDragging;

    private Point _keypadDragStart;

    private double _keypadOriginX;

    private double _keypadOriginY;

    // ─── 就地编辑状态（外接键鼠在控件上直接输入）───
    private NumericWidget? _editingWidget;

    private FrameworkElement? _editingOwner;

    private Border? _inlineHost;

    private TextBox? _inlineEditor;

    private bool _inlineCommitting;            // 提交/取消过程中抑制 LostFocus 递归
}
