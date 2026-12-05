using System;
using System.Windows;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Runtime.Views.Controls;

/// <summary>
/// 数字小键盘的视图契约：系统键盘（NumericKeypadView）与工程内键盘画面
/// （ScreenKeypadSurface）共同实现。Presenter 只依赖本接口。
/// </summary>
public interface IKeypadSurface
{
    /// <summary>外框根元素（含标题栏），用于 Visibility / Canvas 定位 / 尺寸。</summary>
    FrameworkElement Root { get; }

    /// <summary>渲染出的画面内容根（自定义键盘供 list_widgets 遍历；系统键盘为 null）。</summary>
    FrameworkElement? ContentRoot { get; }

    /// <summary>键盘画面（系统键盘为 null）。</summary>
    Screen? SourceScreen { get; }

    /// <summary>拖动坐标基准。</summary>
    IInputElement DragSpace { get; set; }

    event EventHandler<KeypadCommandEventArgs>? Command;
    event EventHandler<KeypadDragEventArgs>? DragStarted;
    event EventHandler<KeypadDragEventArgs>? DragMoved;
    event EventHandler<KeypadDragEventArgs>? DragCompleted;
    event EventHandler? PreviewSelectionChanged;

    int PreviewSelectionStart { get; }
    int PreviewSelectionLength { get; }

    void SetPreview(string text, int selectionStart, int selectionLength);
    void SetTitle(string title);
    void FocusValueInput();
}

/// <summary>按 NumericWidget 的配置选择键盘视图。</summary>
public interface IKeypadSurfaceFactory
{
    IKeypadSurface Create(NumericWidget widget, out string? fallbackReason);
}

/// <summary>系统小键盘工厂（A 阶段行为的默认实现）。</summary>
public sealed class SystemKeypadSurfaceFactory : IKeypadSurfaceFactory
{
    private readonly NumericKeypadView _view;

    public SystemKeypadSurfaceFactory(NumericKeypadView view) => _view = view;

    public IKeypadSurface Create(NumericWidget widget, out string? fallbackReason)
    {
        fallbackReason = null;
        return _view;
    }
}
