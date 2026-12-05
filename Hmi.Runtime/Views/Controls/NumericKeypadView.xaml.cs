using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Hmi.Runtime.Views.Controls;

public enum KeypadCommand
{
    Digit,
    Dot,
    Sign,
    Backspace,
    Clear,
    CaretLeft,
    CaretRight,
    Commit,
    Cancel,
}

public sealed class KeypadCommandEventArgs : EventArgs
{
    public KeypadCommandEventArgs(KeypadCommand command, string? token = null)
    {
        Command = command;
        Token = token;
    }

    public KeypadCommand Command { get; }

    /// <summary>Digit 时有效（"0"-"9"）。</summary>
    public string? Token { get; }
}

public sealed class KeypadDragEventArgs : EventArgs
{
    public KeypadDragEventArgs(Point position, bool isTouch)
    {
        Position = position;
        IsTouch = isTouch;
    }

    /// <summary>相对 <see cref="NumericKeypadView.DragSpace"/> 的坐标。</summary>
    public Point Position { get; }

    public bool IsTouch { get; }
}

/// <summary>
/// 数字小键盘的纯视图：只抛按键/拖动/选区事件，不持有编辑器状态、不认识控件模型、不写 PLC。
/// </summary>
public partial class NumericKeypadView : UserControl, IKeypadSurface
{
    private IInputElement? _dragSpace;
    private bool _dragging;
    private bool _settingPreview;

    public NumericKeypadView()
    {
        InitializeComponent();
    }

    FrameworkElement IKeypadSurface.Root => this;

    FrameworkElement? IKeypadSurface.ContentRoot => null;

    Hmi.Core.Screen? IKeypadSurface.SourceScreen => null;

    public event EventHandler<KeypadCommandEventArgs>? Command;
    public event EventHandler<KeypadDragEventArgs>? DragStarted;
    public event EventHandler<KeypadDragEventArgs>? DragMoved;
    public event EventHandler<KeypadDragEventArgs>? DragCompleted;
    public event EventHandler? PreviewSelectionChanged;

    /// <summary>拖动坐标基准（presenter 注入宿主 Canvas；默认自身）。</summary>
    public IInputElement DragSpace
    {
        get => _dragSpace ?? this;
        set => _dragSpace = value;
    }

    public int PreviewSelectionStart => ValueBox.SelectionStart;

    public int PreviewSelectionLength => ValueBox.SelectionLength;

    public void SetPreview(string text, int selectionStart, int selectionLength)
    {
        _settingPreview = true;
        try
        {
            if (ValueBox.Text != text) ValueBox.Text = text;
            ValueBox.Select(selectionStart, selectionLength);
        }
        finally
        {
            _settingPreview = false;
        }
    }

    public void SetTitle(string text) => TitleText.Text = text;

    /// <summary>切换界面语种后刷新系统键盘上的固定文案（工程自定义键盘画面不受影响）。</summary>
    public void ApplyLabels(string cancel, string commit, string closeToolTip)
    {
        CancelButton.Content = cancel;
        CommitButton.Content = commit;
        CloseButton.ToolTip = closeToolTip;
    }

    public void FocusValueInput() => ValueBox.Focus();

    private void Raise(KeypadCommand command, string? token = null)
        => Command?.Invoke(this, new KeypadCommandEventArgs(command, token));

    private void Digit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string digit }) Raise(KeypadCommand.Digit, digit);
    }

    private void Dot_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Dot);
    private void Sign_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Sign);
    private void Backspace_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Backspace);
    private void Clear_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Clear);
    private void CaretLeft_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.CaretLeft);
    private void CaretRight_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.CaretRight);
    private void Commit_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Commit);
    private void Cancel_Click(object sender, RoutedEventArgs e) => Raise(KeypadCommand.Cancel);

    private void ValueBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_settingPreview) return;
        PreviewSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TitleBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 标题栏上的 ✕ 是按钮：Preview 阶段就把这一下吞掉并 CaptureMouse，
        // 按钮永远收不到 MouseDown/Up，Click 不触发 —— 表现为"点 ✕ 关不掉键盘"。
        if (IsFromButton(e.OriginalSource as DependencyObject)) return;

        _dragging = true;
        RaiseDrag(DragStarted, e.GetPosition(DragSpace), isTouch: false);
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void TitleBar_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        RaiseDrag(DragMoved, e.GetPosition(DragSpace), isTouch: false);
        e.Handled = true;
    }

    private void TitleBar_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        RaiseDrag(DragCompleted, e.GetPosition(DragSpace), isTouch: false);
        e.Handled = true;
    }

    private void TitleBar_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (IsFromButton(e.OriginalSource as DependencyObject)) return;

        _dragging = true;
        RaiseDrag(DragStarted, e.GetTouchPoint(DragSpace).Position, isTouch: true);
        ((UIElement)sender).CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    private void TitleBar_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_dragging) return;
        RaiseDrag(DragMoved, e.GetTouchPoint(DragSpace).Position, isTouch: true);
        e.Handled = true;
    }

    private void TitleBar_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ((UIElement)sender).ReleaseTouchCapture(e.TouchDevice);
        RaiseDrag(DragCompleted, e.GetTouchPoint(DragSpace).Position, isTouch: true);
        e.Handled = true;
    }

    private void RaiseDrag(EventHandler<KeypadDragEventArgs>? handler, Point position, bool isTouch)
        => handler?.Invoke(this, new KeypadDragEventArgs(position, isTouch));

    /// <summary>事件源是否落在标题栏内的按钮里（✕ 这类要自己吃点击的元素不能当拖动起点）。</summary>
    private static bool IsFromButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is Button) return true;
            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}
