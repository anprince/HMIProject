using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Hmi.Automation;
using Hmi.Core;
using Hmi.Studio.ViewModels.Commands;

namespace Hmi.Studio.ViewModels;

/// <summary>
/// 自动化（MCP）门面：为外部 agent 提供**可撤销**的工程编辑入口。
/// </summary>
/// <remarks>
/// <para>
/// 本文件只**新增**成员，不修改任何既有逻辑。每个写操作都经 <see cref="UndoRedoManager"/>
/// 落入撤销栈，因此用户随时可以 Ctrl+Z 回退 agent 的改动，且脏状态/标题栏会同步更新。
/// </para>
/// <para>
/// 这是整个联机写通道的核心约束：agent 必须走与 UI 完全相同的入口，而不是直接改控件集合——
/// 否则界面不刷新、撤销栈不同步，用户会看到"屏幕上的东西自己变了，还退不回去"。
/// </para>
/// </remarks>
public partial class MainWindowViewModel
{
    /// <summary>按 Id 查找控件（含 GroupContainer 子控件）。</summary>
    public Widget? FindWidget(string widgetId)
        => CurrentScreen == null ? null : WidgetFinder.FindById(CurrentScreen, widgetId);

    /// <summary>删除控件（可撤销）。</summary>
    public bool DeleteWidgetById(string widgetId)
    {
        var widget = FindWidget(widgetId);
        if (widget == null) return false;

        UndoRedo.Execute(new DeleteWidgetCommand(CurrentScreen, widget));
        ProjectTree.RemoveWidgetNode(CurrentScreen, widget);
        SelectedWidgets.Remove(widget);
        UpdatePropertyPanel();
        RefreshCanvas();
        Log($"自动化：删除控件 {widget.Name}");
        return true;
    }

    /// <summary>修改控件属性（可撤销）。</summary>
    public bool SetWidgetProperty(string widgetId, string propertyName, object? value, out string? error)
    {
        error = null;

        var widget = FindWidget(widgetId);
        if (widget == null)
        {
            error = $"未找到控件: {widgetId}";
            return false;
        }

        var prop = widget.GetType().GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (prop == null || !prop.CanWrite)
        {
            error = $"控件 {widget.GetType().Name} 上不存在可写属性 '{propertyName}'";
            return false;
        }

        var oldValue = prop.GetValue(widget);
        if (!WidgetPropertySetter.TrySet(widget, propertyName, value, out error)) return false;
        var newValue = prop.GetValue(widget);

        // 属性已由 TrySet 直接写入，这里只登记命令（Execute 会再写一次，但那会绕过类型转换）
        var commandType = typeof(PropertyChangeCommand<>).MakeGenericType(prop.PropertyType);
        var command = (IUndoableCommand)Activator.CreateInstance(
            commandType, widget, prop, oldValue, newValue)!;
        UndoRedo.PushExecuted(command);

        RefreshCanvas();
        UpdatePropertyPanel();
        MarkDirty();
        Log($"自动化：{widget.Name}.{prop.Name} = {newValue}");
        return true;
    }

    /// <summary>移动控件（可撤销）。</summary>
    public bool MoveWidgetById(string widgetId, double x, double y)
    {
        var widget = FindWidget(widgetId);
        if (widget == null) return false;

        UndoRedo.Execute(new MoveWidgetCommand(widget, widget.X, widget.Y, x, y));
        ProjectTree.RefreshWidgetBounds(CurrentScreen);
        RefreshCanvas();
        MarkDirty();
        return true;
    }

    /// <summary>选中控件（让人在画布上立刻看到 agent 指向了谁）。</summary>
    public void SelectWidgetById(string widgetId)
    {
        var widget = FindWidget(widgetId);
        if (widget != null) SelectWidget(widget);
    }

    /// <summary>
    /// 开始一次自动化编辑，返回当前撤销栈深度。
    /// </summary>
    /// <remarks>
    /// 配合 <see cref="EndAutomationEdit"/> 使用：一次工具调用内部的每一步都会照常落栈，
    /// 收尾时再合并成一步，从而让用户按一次 Ctrl+Z 就撤掉 agent 的一次操作。
    /// </remarks>
    public int BeginAutomationEdit() => UndoRedo.UndoCount;

    /// <summary>结束一次自动化编辑：把期间产生的多步撤销合并为一步。</summary>
    /// <remarks>注意方向：栈深是**增加**的，所以要合并的是「现在 - 开始前」的步数。</remarks>
    public void EndAutomationEdit(int undoDepthBefore, string description)
        => UndoRedo.CollapseRecent(description, UndoRedo.UndoCount - undoDepthBefore);

    /// <summary>
    /// 按文本测量结果撑开控件尺寸（可撤销）。
    /// </summary>
    /// <remarks>
    /// 只增不减——文本比控件窄时刻意不缩小，避免覆盖用户有意设置的尺寸；
    /// 未实现 <see cref="Hmi.Core.IHasMeasurableText"/> 的控件直接跳过。
    /// </remarks>
    /// <returns>发生调整时返回调整后的尺寸，否则返回 null。</returns>
    public (double Width, double Height)? AutoFitWidgetToText(string widgetId)
    {
        var widget = FindWidget(widgetId);
        if (widget == null) return null;

        var measured = Hmi.Controls.WidgetTextSizer.MeasureRequired(widget);
        if (measured == null) return null;

        // 向上取整 + 留一个字宽的余量。
        // 余量的来历（真机实测）：离屏 TextBlock 的测量结果比渲染端的实际排版略小，
        // 13pt 的中英混排文本会小到让最后一个字被裁掉。标签是透明背景，多出来的宽度看不出来，
        // 但少一像素就缺字，所以宁可宽一个字。
        var fontSize = (widget as IHasMeasurableText)?.FontSize ?? 12;
        var requiredWidth = Math.Ceiling(measured.Value.Width) + Math.Ceiling(fontSize);
        var requiredHeight = Math.Ceiling(measured.Value.Height);

        var changed = false;
        if (requiredWidth > widget.Width)
        {
            SetWidgetProperty(widgetId, nameof(Widget.Width), requiredWidth, out _);
            changed = true;
        }

        if (requiredHeight > widget.Height)
        {
            SetWidgetProperty(widgetId, nameof(Widget.Height), requiredHeight, out _);
            changed = true;
        }

        return changed ? (widget.Width, widget.Height) : null;
    }

    /// <summary>
    /// 切换当前编辑画面（等价于在工程树里双击该画面）。
    /// </summary>
    /// <param name="screenKey">画面 Id / 名称 / 编号，任一即可。</param>
    /// <returns>切换后的画面摘要。</returns>
    /// <remarks>
    /// 直接赋 <see cref="EditingScreen"/> 即可：它的 setter 自带清空选中、刷新属性面板、
    /// 通知 <c>CurrentScreen</c> 与重绘画布——这正是"切换画面"的全部语义。
    /// 画面键解析复用 <see cref="ProjectProjection.ResolveScreen"/>，找不到时抛出的
    /// 异常里带可用画面清单。
    /// </remarks>
    public (string Id, string Name, int Number) OpenScreenById(string screenKey)
    {
        if (Project == null) throw new InvalidOperationException("Studio 当前没有打开工程");

        var target = ProjectProjection.ResolveScreen(Project, screenKey);
        EditingScreen = target;
        Log($"自动化：切换到画面 {target.Name}");
        return (target.Id, target.Name, target.ScreenNumber);
    }

    /// <summary>
    /// 新建画面（走与菜单「新建窗口」相同的命令），可指定名称。
    /// </summary>
    /// <remarks>
    /// 依赖 <c>AddNewScreenCommand</c> 的既有行为：编号自增、按基础分辨率定尺寸、建树节点，
    /// 并把新画面设为当前编辑画面——因此这里用 <see cref="EditingScreen"/> 取回它，
    /// 而不是假定它在 <c>Project.Screens</c> 末尾。
    /// 注意：**画面增删不进撤销栈**（与菜单行为一致，画面级操作本就没有命令对象）。
    /// </remarks>
    /// <returns>新画面摘要。</returns>
    public (string Id, string Name, int Number) AddScreen(string? name)
    {
        if (Project == null) throw new InvalidOperationException("Studio 当前没有打开工程");

        AddNewScreenCommand.Execute(null);
        var screen = EditingScreen;

        if (!string.IsNullOrWhiteSpace(name) && name != screen.Name)
        {
            screen.Name = name;
            // 与「画面属性」对话框同一套刷新：重建树以便显示新名字
            ProjectTree.LoadProject(Project);
            OnPropertyChanged(nameof(ScreenDisplayItems));
            RefreshCanvas();
            MarkDirty();
        }

        Log($"自动化：新建画面 {screen.Name}（编号 {screen.ScreenNumber}）");
        return (screen.Id, screen.Name, screen.ScreenNumber);
    }

    /// <summary>
    /// 修改画面属性（可撤销）：名称 / 分辨率 / 底层与上层引用 / 遮罩。
    /// </summary>
    /// <param name="screenKey">画面 Id / 名称 / 编号，任一即可。</param>
    /// <param name="update">要改的字段（null = 不动；引用字段用哨兵值清除）。</param>
    /// <returns>成功时带回修改后的画面与不阻断的提醒（成环、缩小后越界）。</returns>
    /// <remarks>
    /// 校验与落值都在 <see cref="ScreenPropertySetter"/>（纯函数，已被单测覆盖），这里只做三件事：
    /// 解析画面、按"值真的变了"的属性登记撤销命令（多个字段合并为一步，见
    /// <see cref="BeginAutomationEdit"/>）、走与「画面管理」对话框同一套刷新。
    /// 撤销快照按 <see cref="ScreenPropertySetter.EditableProperties"/> 逐个比对——只登记真正变化的属性，
    /// 多登记会让用户按一次 Ctrl+Z 只退回半个字段，少登记则改不回去。
    /// </remarks>
    public (bool Ok, string? Error, Screen? Screen, IReadOnlyList<string> Warnings) UpdateScreenById(
        string screenKey, ScreenUpdate update)
    {
        if (Project == null) return (false, "Studio 当前没有打开工程", null, Array.Empty<string>());

        Screen target;
        try
        {
            target = ProjectProjection.ResolveScreen(Project, screenKey);
        }
        catch (InvalidOperationException ex)
        {
            return (false, ex.Message, null, Array.Empty<string>());
        }

        var snapshot = ScreenPropertySetter.EditableProperties
            .Select(name => typeof(Screen).GetProperty(name)!)
            .Select(prop => (Prop: prop, Old: prop.GetValue(target)))
            .ToList();

        if (!ScreenPropertySetter.TryApply(Project, target, update, out var error, out var warnings))
            return (false, error, null, Array.Empty<string>());

        // 一次调用 = 一步撤销（与 add_widget / update_widget 同一约定）：
        // 改了 N 个字段就落 N 个属性命令，再合并成一步，用户按一次 Ctrl+Z 整体回退。
        var undoDepth = BeginAutomationEdit();
        foreach (var (prop, old) in snapshot)
        {
            var updated = prop.GetValue(target);
            if (Equals(old, updated)) continue;

            var commandType = typeof(PropertyChangeCommand<>).MakeGenericType(prop.PropertyType);
            var command = (IUndoableCommand)Activator.CreateInstance(commandType, target, prop, old, updated)!;
            UndoRedo.PushExecuted(command);
        }
        EndAutomationEdit(undoDepth, $"自动化：修改画面 {target.Name}");

        // 与「画面管理」对话框同一套刷新：名称可能变了 → 重建工程树；尺寸/引用变了 → 重绘画布
        ProjectTree.LoadProject(Project);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        RefreshCanvas();
        MarkDirty();
        Log($"自动化：修改画面 {target.Name}");

        return (true, null, target, warnings);
    }

    /// <summary>撤销最近一次操作（含人工与自动化的全部操作）。</summary>
    public void UndoLast() => Undo();

    /// <summary>重做。</summary>
    public void RedoLast() => Redo();

    /// <summary>打开自动化（MCP）服务设置对话框（「参数配置」菜单命令）。</summary>
    [RelayCommand]
    private void OpenAutomationSettings()
    {
        _studioDialogService.ShowAutomationSettingsDialog();
        Log("自动化服务设置已更新（重启 Studio 后生效）");
    }
}
