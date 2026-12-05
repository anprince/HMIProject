using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Runtime.Views.Controls;

/// <summary>
/// 工程内自定义数字键盘的宿主视图：把一张普通 Screen 渲染进系统标题栏，
/// 把 FunctionKey 点击映射为 KeypadCommand，把输入缓冲写入 KeypadDisplay。
/// </summary>
public sealed class ScreenKeypadSurface : IKeypadSurface
{
    private const double TitleHeight = 30;
    private const double FrameBorder = 1;

    private readonly Screen _screen;
    private readonly Border _root;
    private readonly FrameworkElement _content;
    private readonly TextBlock _titleText;
    private readonly List<(KeypadDisplayWidget Widget, TextBlock Text)> _displays = new();

    private IInputElement? _dragSpace;
    private bool _dragging;
    private Point _dragStart;
    private string _previewText = "";

    public ScreenKeypadSurface(Screen screen, ScreenRenderer renderer)
    {
        _screen = screen;

        _content = renderer.Render(screen, designMode: false) as FrameworkElement
                   ?? new Canvas { Width = screen.Width, Height = screen.Height };
        _content.Width = screen.Width;
        _content.Height = screen.Height;

        CollectWidgets(_content);
        AttachFunctionKeys(_content);

        _titleText = new TextBlock
        {
            Text = screen.Name,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 36, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _titleText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSecondaryText");

        var titleBar = new Grid { Height = TitleHeight, Cursor = Cursors.Hand };
        titleBar.SetResourceReference(Panel.BackgroundProperty, "ThemeChromeBackground");
        titleBar.Children.Add(_titleText);

        var close = new Button
        {
            Content = "✕",
            Width = 32,
            Height = TitleHeight,
            FontSize = 12,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        close.SetResourceReference(Control.ForegroundProperty, "ThemeSecondaryText");
        close.Click += (_, _) => Raise(new KeypadCommandEventArgs(KeypadCommand.Cancel));
        titleBar.Children.Add(close);

        AttachDrag(titleBar);

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(titleBar);
        stack.Children.Add(new Border
        {
            Width = screen.Width,
            Height = screen.Height,
            ClipToBounds = true,
            Child = _content,
        });

        _root = new Border
        {
            Width = screen.Width + FrameBorder * 2,
            Height = screen.Height + TitleHeight + FrameBorder * 2,
            BorderThickness = new Thickness(FrameBorder),
            CornerRadius = new CornerRadius(6),
            Child = stack,
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 4,
                Opacity = 0.45,
            },
        };
        _root.SetResourceReference(Border.BackgroundProperty, "ThemeSecondaryBackground");
        _root.SetResourceReference(Border.BorderBrushProperty, "ThemeAccentColor");
    }

    public FrameworkElement Root => _root;

    public FrameworkElement? ContentRoot => _content;

    public Screen? SourceScreen => _screen;

    public string DisplayText => _previewText;

    public IInputElement DragSpace
    {
        get => _dragSpace ?? _root;
        set => _dragSpace = value;
    }

    public event EventHandler<KeypadCommandEventArgs>? Command;
    public event EventHandler<KeypadDragEventArgs>? DragStarted;
    public event EventHandler<KeypadDragEventArgs>? DragMoved;
    public event EventHandler<KeypadDragEventArgs>? DragCompleted;
#pragma warning disable CS0067 // 自定义键盘没有可拖选的预览框，接口事件保留为空实现
    public event EventHandler? PreviewSelectionChanged;
#pragma warning restore CS0067

    public int PreviewSelectionStart => 0;

    public int PreviewSelectionLength => 0;

    public void SetPreview(string text, int selectionStart, int selectionLength)
    {
        _previewText = text;
        foreach (var (_, display) in _displays)
            display.Text = text;
    }

    public void SetTitle(string title) => _titleText.Text = title;

    public void FocusValueInput() => _content.Focus();

    private void CollectWidgets(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe)
            {
                if (fe.Tag is FunctionKeyWidget)
                {
                    // 功能键在 AttachFunctionKeys 中统一接线
                }
                else if (fe.Tag is KeypadDisplayWidget display)
                {
                    var text = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "KeypadDisplayText");
                    if (text != null)
                    {
                        text.Text = _previewText;
                        _displays.Add((display, text));
                    }
                }
            }

            CollectWidgets(child);
        }
    }

    private void AttachFunctionKeys(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Tag: FunctionKeyWidget key } fe && fe is Button button)
            {
                button.Click += (_, _) => RaiseFrom(key);
            }

            AttachFunctionKeys(child);
        }
    }

    private void RaiseFrom(FunctionKeyWidget key)
    {
        if (!key.IsEnabled) return;

        var command = key.Action switch
        {
            FunctionKeyAction.Digit => KeypadCommand.Digit,
            FunctionKeyAction.Dot => KeypadCommand.Dot,
            FunctionKeyAction.Sign => KeypadCommand.Sign,
            FunctionKeyAction.Backspace => KeypadCommand.Backspace,
            FunctionKeyAction.Clear => KeypadCommand.Clear,
            FunctionKeyAction.CaretLeft => KeypadCommand.CaretLeft,
            FunctionKeyAction.CaretRight => KeypadCommand.CaretRight,
            FunctionKeyAction.Commit => KeypadCommand.Commit,
            FunctionKeyAction.Cancel => KeypadCommand.Cancel,
            _ => KeypadCommand.Digit,
        };

        var token = key.Action == FunctionKeyAction.Digit ? key.Value : null;
        Raise(new KeypadCommandEventArgs(command, token));
    }

    private void Raise(KeypadCommandEventArgs args)
        => Command?.Invoke(this, args);

    private void AttachDrag(FrameworkElement titleBar)
    {
        titleBar.MouseLeftButtonDown += (sender, e) =>
        {
            _dragging = true;
            _dragStart = e.GetPosition(DragSpace);
            ((UIElement)sender).CaptureMouse();
            DragStarted?.Invoke(this, new KeypadDragEventArgs(_dragStart, false));
            e.Handled = true;
        };
        titleBar.MouseMove += (sender, e) =>
        {
            if (!_dragging) return;
            DragMoved?.Invoke(this, new KeypadDragEventArgs(e.GetPosition(DragSpace), false));
            e.Handled = true;
        };
        titleBar.MouseLeftButtonUp += (sender, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ((UIElement)sender).ReleaseMouseCapture();
            DragCompleted?.Invoke(this, new KeypadDragEventArgs(e.GetPosition(DragSpace), false));
            e.Handled = true;
        };

        titleBar.TouchDown += (sender, e) =>
        {
            if (sender is not UIElement element) return;
            _dragging = true;
            _dragStart = e.GetTouchPoint(DragSpace).Position;
            element.CaptureTouch(e.TouchDevice);
            DragStarted?.Invoke(this, new KeypadDragEventArgs(_dragStart, true));
            e.Handled = true;
        };
        titleBar.TouchMove += (sender, e) =>
        {
            if (!_dragging) return;
            DragMoved?.Invoke(this, new KeypadDragEventArgs(e.GetTouchPoint(DragSpace).Position, true));
            e.Handled = true;
        };
        titleBar.TouchUp += (sender, e) =>
        {
            if (!_dragging || sender is not UIElement element) return;
            _dragging = false;
            element.ReleaseTouchCapture(e.TouchDevice);
            DragCompleted?.Invoke(this, new KeypadDragEventArgs(e.GetTouchPoint(DragSpace).Position, true));
            e.Handled = true;
        };
    }
}

/// <summary>按“控件覆盖 → 工程默认 → 系统键盘”解析键盘画面。</summary>
public sealed class ProjectKeypadSurfaceFactory : IKeypadSurfaceFactory
{
    private readonly NumericKeypadView _systemView;
    private readonly Func<Project?> _project;
    private readonly ScreenRenderer _renderer;

    public ProjectKeypadSurfaceFactory(NumericKeypadView systemView, Func<Project?> project,
                                       ScreenRenderer renderer)
    {
        _systemView = systemView;
        _project = project;
        _renderer = renderer;
    }

    public IKeypadSurface Create(NumericWidget widget, out string? fallbackReason)
    {
        fallbackReason = null;
        var project = _project();

        if (!string.IsNullOrWhiteSpace(widget.KeypadScreenId))
        {
            var screen = project?.FindScreen(widget.KeypadScreenId);
            if (screen != null) return new ScreenKeypadSurface(screen, _renderer);
            fallbackReason = $"键盘画面不存在：{widget.KeypadScreenId}，已回退";
        }

        var defaultId = project?.Runtime.DefaultKeypadScreenId;
        if (!string.IsNullOrWhiteSpace(defaultId))
        {
            var screen = project!.FindScreen(defaultId);
            if (screen != null) return new ScreenKeypadSurface(screen, _renderer);
            fallbackReason = string.IsNullOrEmpty(fallbackReason)
                ? $"工程默认键盘画面不存在：{defaultId}，已回退系统小键盘"
                : fallbackReason + "系统小键盘";
        }

        return _systemView;
    }
}
