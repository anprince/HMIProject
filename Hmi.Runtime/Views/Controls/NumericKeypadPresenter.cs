using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hmi.Controls;
using Hmi.Core;
using NLog;

namespace Hmi.Runtime.Views.Controls;

/// <summary>
/// 数字小键盘会话宿主：编辑器状态、浮动定位/拖动、就地编辑、物理键盘接管。
/// 视图只抛事件；PLC 写入由调用方通过 <c>commit</c> 回调完成。
/// </summary>
public sealed class NumericKeypadPresenter
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly Canvas _host;
    private readonly Canvas _screenHost;
    private readonly IKeypadSurfaceFactory _surfaceFactory;
    private readonly Action<string> _status;
    private readonly FontFamily _defaultFontFamily;
    private readonly NumericKeypadEditor _editor = new();

    private IKeypadSurface? _surface;
    private NumericWidget? _widget;
    private FrameworkElement? _owner;
    private Action<double>? _commit;
    private bool _syncing;
    private bool _userMoved;
    private bool _dragging;
    private Point _dragStart;
    private double _originX;
    private double _originY;

    private NumericWidget? _editingWidget;
    private FrameworkElement? _editingOwner;
    private Border? _inlineHost;
    private TextBox? _inlineEditor;
    private bool _inlineCommitting;

    public NumericKeypadPresenter(Canvas host, Canvas screenHost, IKeypadSurfaceFactory surfaceFactory,
                                  Action<string> status, FontFamily defaultFontFamily)
    {
        _host = host;
        _screenHost = screenHost;
        _surfaceFactory = surfaceFactory;
        _status = status;
        _defaultFontFamily = defaultFontFamily;
    }

    /// <summary>当前活动的键盘视图（自动化枚举用）。</summary>
    internal IKeypadSurface? ActiveSurface => _surface;

    public bool IsOpen => _surface?.Root.Visibility == Visibility.Visible;

    public bool IsInlineEditing => _inlineEditor != null;

    public bool IsEditing(Widget widget)
        => ReferenceEquals(widget, _widget) || ReferenceEquals(widget, _editingWidget);

    public void Show(NumericWidget widget, FrameworkElement owner, double currentValue,
                     string title, Action<double> commit)
    {
        Hide();

        _widget = widget;
        _owner = owner;
        _commit = commit;

        _surface = _surfaceFactory.Create(widget, out var fallbackReason);
        if (!string.IsNullOrWhiteSpace(fallbackReason))
            _status(fallbackReason);

        _surface.DragSpace = _host;
        _surface.Command += OnCommand;
        _surface.DragStarted += OnDragStarted;
        _surface.DragMoved += OnDragMoved;
        _surface.DragCompleted += OnDragCompleted;
        _surface.PreviewSelectionChanged += OnPreviewSelectionChanged;

        _host.Children.Clear();
        _host.Children.Add(_surface.Root);

        _editor.Reset(currentValue.ToString($"F{widget.Decimals}", CultureInfo.InvariantCulture));
        _surface.SetTitle(title);
        SyncPreview();

        _userMoved = false;
        _dragging = false;
        _surface.Root.Visibility = Visibility.Visible;
        PositionNear(owner);

        _surface.Root.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsOpen) _surface.FocusValueInput();
        }), DispatcherPriority.Input);
    }

    /// <summary>取消并收起（含就地编辑），幂等。</summary>
    public void Hide()
    {
        CloseInlineEditor(false);

        if (_surface != null)
        {
            _surface.Command -= OnCommand;
            _surface.DragStarted -= OnDragStarted;
            _surface.DragMoved -= OnDragMoved;
            _surface.DragCompleted -= OnDragCompleted;
            _surface.PreviewSelectionChanged -= OnPreviewSelectionChanged;
            _surface.Root.Visibility = Visibility.Collapsed;
            _host.Children.Clear();
            _surface = null;
        }

        _widget = null;
        _owner = null;
        _commit = null;
        _userMoved = false;
        _dragging = false;
        _editor.Reset("0");
    }

    public void OnHostSizeChanged()
    {
        if (!IsOpen || _surface == null) return;
        if (!_userMoved && _owner != null)
            PositionNear(_owner);
        else
            SetPosition(Canvas.GetLeft(_surface.Root), Canvas.GetTop(_surface.Root));
    }

    public bool ContainsPoint(Point windowPoint)
    {
        if (!IsOpen || _surface == null) return false;
        var left = Canvas.GetLeft(_surface.Root);
        var top = Canvas.GetTop(_surface.Root);
        return windowPoint.X >= left && windowPoint.X <= left + _surface.Root.Width
            && windowPoint.Y >= top && windowPoint.Y <= top + _surface.Root.Height;
    }

    /// <summary>
    /// 窗口级隧道按键：面板态全接管（Enter 提交、Esc 取消、编辑键转就地编辑、其余吞掉）；
    /// 就地编辑态只接管 Enter/Esc。
    /// </summary>
    public bool TryHandlePhysicalKey(Key key)
    {
        if (IsOpen && _widget != null && _owner != null)
            return HandleKeypadPhysicalKey(key);

        if (_inlineEditor != null && _editingWidget != null)
        {
            if (key == Key.Enter)
            {
                CloseInlineEditor(true);
                return true;
            }
            if (key == Key.Escape)
            {
                CloseInlineEditor(false);
                return true;
            }
        }
        return false;
    }

    // ─── 命令 ───

    private void OnCommand(object? sender, KeypadCommandEventArgs e)
    {
        if (_widget == null) return;

        switch (e.Command)
        {
            case KeypadCommand.Digit: _editor.Input(e.Token); break;
            case KeypadCommand.Dot: _editor.Input("."); break;
            case KeypadCommand.Sign: _editor.ToggleSign(); break;
            case KeypadCommand.Backspace: _editor.Backspace(); break;
            case KeypadCommand.Clear: _editor.Clear(); break;
            case KeypadCommand.CaretLeft: _editor.MoveCaret(-1); break;
            case KeypadCommand.CaretRight: _editor.MoveCaret(1); break;
            case KeypadCommand.Cancel: Hide(); return;
            case KeypadCommand.Commit: Commit(); return;
            default: return;
        }

        SyncPreview();
    }

    private void Commit()
    {
        var w = _widget;
        if (w != null)
        {
            if (_editor.TryGetValue(out var value))
                _commit?.Invoke(value);
            else
                _status("数值无效，未写入");
        }
        Hide();
    }

    private void OnPreviewSelectionChanged(object? sender, EventArgs e)
    {
        if (_syncing || _widget == null) return;
        if (_surface!.PreviewSelectionLength > 0)
            _editor.SetSelection(_surface!.PreviewSelectionStart, _surface!.PreviewSelectionLength);
        else
            _editor.SetCaret(_surface!.PreviewSelectionStart);
    }

    private void SyncPreview()
    {
        _syncing = true;
        try
        {
            _surface!.SetPreview(_editor.Text, _editor.SelectionStart, _editor.SelectionLength);
        }
        finally
        {
            _syncing = false;
        }
    }

    // ─── 定位与拖动 ───

    private void PositionNear(FrameworkElement owner)
    {
        try
        {
            // 画面可能被 Viewbox 等比缩放：两个角都要走变换，否则 rect 会是
            // "原点已缩放、宽高还是设计单位" 的混合量，键盘会压进控件或远离控件。
            var width = owner.ActualWidth > 0 ? owner.ActualWidth : owner.Width;
            var height = owner.ActualHeight > 0 ? owner.ActualHeight : owner.Height;
            if (double.IsNaN(width)) width = 0;
            if (double.IsNaN(height)) height = 0;

            var tl = owner.TransformToVisual(_host).Transform(new Point(0, 0));
            var br = owner.TransformToVisual(_host).Transform(new Point(width, height));
            var ownerRect = new RectD(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y);

            var position = KeypadPlacement.Place(ownerRect,
                new SizeD(_surface!.Root.Width, _surface!.Root.Height),
                new SizeD(_host.ActualWidth, _host.ActualHeight));
            SetPosition(position.X, position.Y);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "[Keypad] 定位到触发控件附近失败，回退到窗口中央");
            SetPosition((_host.ActualWidth - _surface!.Root.Width) / 2,
                        (_host.ActualHeight - _surface!.Root.Height) / 2);
        }
    }

    private void SetPosition(double left, double top)
    {
        var maxLeft = Math.Max(KeypadPlacement.EdgeMargin,
            _host.ActualWidth - _surface!.Root.Width - KeypadPlacement.EdgeMargin);
        var maxTop = Math.Max(KeypadPlacement.EdgeMargin,
            _host.ActualHeight - _surface!.Root.Height - KeypadPlacement.EdgeMargin);

        Canvas.SetLeft(_surface!.Root, Math.Clamp(left, KeypadPlacement.EdgeMargin, maxLeft));
        Canvas.SetTop(_surface!.Root, Math.Clamp(top, KeypadPlacement.EdgeMargin, maxTop));
    }

    private void OnDragStarted(object? sender, KeypadDragEventArgs e)
    {
        _dragging = true;
        _dragStart = e.Position;
        _originX = Canvas.GetLeft(_surface!.Root);
        _originY = Canvas.GetTop(_surface!.Root);
    }

    private void OnDragMoved(object? sender, KeypadDragEventArgs e)
    {
        if (!_dragging) return;
        _userMoved = true;
        SetPosition(_originX + (e.Position.X - _dragStart.X),
                    _originY + (e.Position.Y - _dragStart.Y));
    }

    private void OnDragCompleted(object? sender, KeypadDragEventArgs e) => _dragging = false;

    // ─── 物理键盘 ───

    private bool HandleKeypadPhysicalKey(Key key)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            if (key == Key.A)
            {
                _editor.SelectAllRange();
                SyncPreview();
                return true;
            }
            return false;
        }

        switch (key)
        {
            case Key.Enter:
                Commit();
                return true;
            case Key.Escape:
                Hide();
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
                if (token == null) return true;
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

    // ─── 就地编辑 ───

    private void SwitchToInlineEditing(Action<NumericKeypadEditor>? apply)
    {
        var w = _widget;
        var owner = _owner;
        if (w == null || owner == null) return;

        apply?.Invoke(_editor);
        _surface!.Root.Visibility = Visibility.Collapsed;

        var tb = new TextBox
        {
            Text = _editor.Text,
            FontSize = 16,
            FontFamily = string.IsNullOrEmpty(w.FontFamily)
                ? _defaultFontFamily
                : new FontFamily(w.FontFamily),
            FontWeight = w.FontWeight switch
            {
                WidgetFontWeight.Bold => FontWeights.Bold,
                _ => FontWeights.Normal
            },
            FontStyle = w.FontStyle switch
            {
                WidgetFontStyle.Italic => FontStyles.Italic,
                _ => FontStyles.Normal
            },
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
        InputMethod.SetIsInputMethodEnabled(tb, false);
        tb.PreviewTextInput += InlineEditor_PreviewTextInput;
        tb.TextChanged += InlineEditor_TextChanged;
        tb.LostFocus += InlineEditor_LostFocus;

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
        _screenHost.Children.Add(host);

        _inlineHost = host;
        _inlineEditor = tb;
        _editingWidget = w;
        _editingOwner = owner;
        owner.Visibility = Visibility.Hidden;

        // 面板态字段必须清空：就地编辑期间由 _editingWidget 独占该控件。
        // _commit 保留，就地编辑提交仍要用。
        _widget = null;
        _owner = null;

        if (_editor.SelectAll)
            tb.SelectAll();
        else
            tb.CaretIndex = Math.Min(_editor.CaretIndex, tb.Text.Length);

        UpdateInlineValidity();

        _surface!.Root.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_inlineEditor, tb)) tb.Focus();
        }), DispatcherPriority.Input);
    }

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

    private void InlineEditor_TextChanged(object sender, TextChangedEventArgs e)
        => UpdateInlineValidity();

    private void UpdateInlineValidity()
    {
        if (_inlineEditor == null || _editingWidget == null) return;
        var w = _editingWidget;
        var invalid = !TryParseNumericText(_inlineEditor.Text, out var value)
                      || value < w.Min || value > w.Max;
        _inlineEditor.Foreground = new SolidColorBrush(
            invalid ? ResolveDangerColor() : ToMediaColor(w.FontColor));
    }

    private void InlineEditor_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_inlineCommitting) return;
        CloseInlineEditor(true);
    }

    private void CloseInlineEditor(bool commit)
    {
        var w = _editingWidget;
        var tb = _inlineEditor;
        var host = _inlineHost;
        if (w == null || tb == null || host == null) return;

        _inlineCommitting = true;
        try
        {
            if (commit && TryParseNumericText(tb.Text, out var value))
                _commit?.Invoke(value);

            _screenHost.Children.Remove(host);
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
        if (s.EndsWith('.')) s = s[..^1];
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static Color ResolveDangerColor()
    {
        if (Application.Current?.TryFindResource("ThemeDangerColor") is SolidColorBrush brush)
            return brush.Color;
        if (Application.Current?.TryFindResource("ThemeDangerColor") is Color color)
            return color;
        return Colors.Red;
    }

    private static Color ToMediaColor(ColorArgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}
