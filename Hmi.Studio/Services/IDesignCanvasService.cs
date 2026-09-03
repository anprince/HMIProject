using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.ViewModels;
using Hmi.Studio.Views.DesignCanvas;

namespace Hmi.Studio.Services;

/// <summary>设计画布交互服务 —— 封装所有画布上的拖拽、框选、手柄缩放、几何变换逻辑</summary>
public interface IDesignCanvasService
{
    /// <summary>附加到画布上下文（在 Loaded 事件中调用）</summary>
    void Attach(Panel designCanvas, Canvas adornerCanvas, MainWindowViewModel viewModel);

    /// <summary>画布鼠标按下处理</summary>
    void HandleMouseDown(Point canvasPos, ModifierKeys modifiers);

    /// <summary>画布鼠标移动处理</summary>
    void HandleMouseMove(Point canvasPos, ModifierKeys modifiers, bool leftPressed);

    /// <summary>画布鼠标弹起处理</summary>
    void HandleMouseUp(Point canvasPos);

    /// <summary>Ctrl+滚轮缩放</summary>
    void HandleMouseWheel(double delta, Point mousePos, ScrollViewer scroller);

    /// <summary>工具箱拖拽到画布——获取拖入的 WidgetSchema</summary>
    WidgetSchema? TryGetDropSchema(DragEventArgs e);

    /// <summary>全量刷新画布（重建所有控件 + 手柄）</summary>
    void RefreshCanvas();

    /// <summary>增量刷新（拖拽过程中只更新手柄）</summary>
    void RefreshCanvasLazy();

    /// <summary>键盘微移选中控件</summary>
    void NudgeSelected(double dx, double dy);

    /// <summary>重置缩放为 100%</summary>
    void ResetZoom();

    /// <summary>分离并清理资源</summary>
    void Detach();
}
