using Hmi.Controls;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.ViewModels.Commands;

/// <summary>可撤销命令接口（Command 模式）</summary>
public interface IUndoableCommand
{
    string Description { get; }
    void Execute();
    void Undo();
}

/// <summary>新增控件命令</summary>
public sealed class AddWidgetCommand : IUndoableCommand
{
    private readonly Screen _screen;
    private readonly Widget _widget;
    public string Description => $"添加 {_widget.GetType().Name}";

    public AddWidgetCommand(Screen screen, Widget widget)
    {
        _screen = screen;
        _widget = widget;
    }

    public void Execute() => _screen.Widgets.Add(_widget);
    public void Undo() => _screen.Widgets.Remove(_widget);
}

/// <summary>删除控件命令</summary>
public sealed class DeleteWidgetCommand : IUndoableCommand
{
    private readonly Screen _screen;
    private readonly Widget _widget;
    private readonly int _index;
    public string Description => $"删除 {_widget.GetType().Name}";

    public DeleteWidgetCommand(Screen screen, Widget widget)
    {
        _screen = screen;
        _widget = widget;
        _index = screen.Widgets.IndexOf(widget);
    }

    public void Execute() => _screen.Widgets.Remove(_widget);
    public void Undo() => _screen.Widgets.Insert(_index, _widget);
}

/// <summary>移动控件命令</summary>
public sealed class MoveWidgetCommand : IUndoableCommand
{
    private readonly Widget _widget;
    private readonly double _oldX, _oldY, _newX, _newY;
    public string Description => $"移动 {_widget.GetType().Name}";

    public MoveWidgetCommand(Widget widget, double oldX, double oldY, double newX, double newY)
    {
        _widget = widget;
        _oldX = oldX; _oldY = oldY;
        _newX = newX; _newY = newY;
    }

    public void Execute()
    {
        _widget.X = _newX; _widget.Y = _newY;
    }
    public void Undo()
    {
        _widget.X = _oldX; _widget.Y = _oldY;
    }
}

/// <summary>调整尺寸命令</summary>
public sealed class ResizeWidgetCommand : IUndoableCommand
{
    private readonly Widget _widget;
    private readonly double _oldW, _oldH, _newW, _newH;
    public string Description => $"调整尺寸 {_widget.GetType().Name}";

    public ResizeWidgetCommand(Widget widget, double oldW, double oldH, double newW, double newH)
    {
        _widget = widget;
        _oldW = oldW; _oldH = oldH;
        _newW = newW; _newH = newH;
    }

    public void Execute()
    {
        _widget.Width = _newW; _widget.Height = _newH;
    }
    public void Undo()
    {
        _widget.Width = _oldW; _widget.Height = _oldH;
    }
}

/// <summary>属性变更命令</summary>
public sealed class PropertyChangeCommand<T> : IUndoableCommand
{
    private readonly object _target;
    private readonly System.Reflection.PropertyInfo _prop;
    private readonly T _oldValue, _newValue;
    public string Description => $"修改 {_prop.Name}";

    public PropertyChangeCommand(object target, System.Reflection.PropertyInfo prop, T oldValue, T newValue)
    {
        _target = target;
        _prop = prop;
        _oldValue = oldValue;
        _newValue = newValue;
    }

    public void Execute() => _prop.SetValue(_target, _newValue);
    public void Undo() => _prop.SetValue(_target, _oldValue);
}

/// <summary>撤销/重做管理器（Command 模式，无步数限制）</summary>
public sealed class UndoRedoManager
{
    private readonly Stack<IUndoableCommand> _undoStack = new();
    private readonly Stack<IUndoableCommand> _redoStack = new();

    /// <summary>可撤销的命令数</summary>
    public int UndoCount => _undoStack.Count;

    /// <summary>可重做的命令数</summary>
    public int RedoCount => _redoStack.Count;

    /// <summary>任意命令执行后触发（用于脏状态跟踪等）</summary>
    public event Action? CommandExecuted;

    /// <summary>执行命令并将其压入撤销栈</summary>
    public void Execute(IUndoableCommand cmd)
    {
        cmd.Execute();
        _undoStack.Push(cmd);
        _redoStack.Clear();
        CommandExecuted?.Invoke();
    }

    /// <summary>
    /// 登记一个「已经执行过」的命令（调用方已自行修改目标，不希望再执行一次），
    /// 压入撤销栈并清空重做栈。供自动化门面使用——它需要先做类型转换后再登记，
    /// 若走 <see cref="Execute"/> 会绕过类型转换再写一次原始值。
    /// </summary>
    public void PushExecuted(IUndoableCommand cmd)
    {
        _undoStack.Push(cmd);
        _redoStack.Clear();
        CommandExecuted?.Invoke();
    }

    /// <summary>
    /// 把最近 <paramref name="count"/> 个**已执行**的命令合并成一步。
    /// </summary>
    /// <remarks>
    /// 一次自动化（MCP）工具调用内部常做多步修改——例如"新增控件"再加逐个设置属性——
    /// 若不合并，用户要按 N 次 Ctrl+Z 才能撤掉 agent 的一次操作，与内置 AI 面板
    /// （走 <see cref="GroupUndoCommand"/>）的行为不一致。这些子命令都已生效，
    /// 因此这里只重新组织撤销栈、不再执行一次（区别于此处的 <see cref="Execute"/>）。
    /// </remarks>
    public void CollapseRecent(string description, int count)
    {
        if (count < 2) return;

        var taken = new List<IUndoableCommand>();
        for (var i = 0; i < count && _undoStack.Count > 0; i++)
            taken.Add(_undoStack.Pop());

        if (taken.Count < 2)
        {
            // 栈里没有足够的命令（例如中途被清空）：原样放回，不要凭空造出一个组命令
            for (var i = taken.Count - 1; i >= 0; i--) _undoStack.Push(taken[i]);
            return;
        }

        taken.Reverse();   // 栈是后进先出，反转回执行顺序，组命令才能按逆序正确撤销
        _undoStack.Push(new GroupUndoCommand(description, taken.ToArray()));
    }

    /// <summary>撤销最近一个命令</summary>
    public bool Undo()
    {
        if (!_undoStack.TryPop(out var cmd)) return false;
        cmd.Undo();
        _redoStack.Push(cmd);
        return true;
    }

    /// <summary>重做最近一个撤销的命令</summary>
    public bool Redo()
    {
        if (!_redoStack.TryPop(out var cmd)) return false;
        cmd.Execute();
        _undoStack.Push(cmd);
        return true;
    }

    /// <summary>清空所有历史</summary>
    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
    }
}

// ─── 新增复合命令与层级变更命令 ───

/// <summary>群组命令——将多个子命令封装为一个原子操作，逆序撤销</summary>
public sealed class GroupUndoCommand : IUndoableCommand
{
    private readonly List<IUndoableCommand> _commands;
    public string Description { get; }

    public GroupUndoCommand(string description, params IUndoableCommand[] commands)
    {
        Description = description;
        _commands = commands.ToList();
    }

    public void Execute()
    {
        foreach (var cmd in _commands) cmd.Execute();
    }

    public void Undo()
    {
        // 逆序撤销以保证状态一致性
        for (int i = _commands.Count - 1; i >= 0; i--)
            _commands[i].Undo();
    }
}

/// <summary>ZIndex 变更命令</summary>
public sealed class ZIndexChangeCommand : IUndoableCommand
{
    private readonly Widget _widget;
    private readonly int _oldZ, _newZ;
    public string Description => $"层级变更 {_widget.GetType().Name}";

    public ZIndexChangeCommand(Widget widget, int oldZ, int newZ)
    {
        _widget = widget;
        _oldZ = oldZ;
        _newZ = newZ;
    }

    public void Execute() => _widget.ZIndex = _newZ;
    public void Undo() => _widget.ZIndex = _oldZ;
}

/// <summary>旋转命令</summary>
public sealed class RotateWidgetCommand : IUndoableCommand
{
    private readonly Widget _widget;
    private readonly double _oldRotation, _newRotation;
    public string Description => $"旋转 {_widget.GetType().Name}";

    public RotateWidgetCommand(Widget widget, double oldRotation, double newRotation)
    {
        _widget = widget;
        _oldRotation = oldRotation;
        _newRotation = newRotation;
    }

    public void Execute() => _widget.Rotation = _newRotation;
    public void Undo() => _widget.Rotation = _oldRotation;
}

/// <summary>顶点移动命令（折线/多边形/线段/圆弧）</summary>
public sealed class MoveVertexCommand : IUndoableCommand
{
    private readonly Widget _widget;
    private readonly int _vertexIndex;
    private readonly PointD _oldPos, _newPos;
    private readonly double _oldStartAngle, _oldSweepAngle; // Arc 额外快照
    private readonly double _oldX, _oldY, _oldW, _oldH;     // Line 端点0 额外快照

    public string Description => $"移动顶点 {_widget.GetType().Name}";

    public MoveVertexCommand(Widget widget, int vertexIndex, PointD oldPos, PointD newPos)
    {
        _widget = widget;
        _vertexIndex = vertexIndex;
        _oldPos = oldPos;
        _newPos = newPos;

        // Arc 角度手柄需要额外快照以保证 Undo 精确还原
        if (widget is ArcWidget arc && vertexIndex <= 1)
        {
            _oldStartAngle = arc.StartAngle;
            _oldSweepAngle = arc.SweepAngle;
        }

        // Line 端点0 的 Undo 需要完整还原 X/Y/Width/Height
        if (widget is LineWidget line && vertexIndex == 0)
        {
            _oldX = line.X; _oldY = line.Y;
            _oldW = line.Width; _oldH = line.Height;
        }
    }

    public void Execute()
    {
        ApplyPosition(_newPos);
    }

    public void Undo()
    {
        // Line 端点0 需要完整还原位置
        if (_widget is LineWidget line && _vertexIndex == 0)
        {
            line.X = _oldX; line.Y = _oldY;
            line.Width = _oldW; line.Height = _oldH;
            return;
        }

        // Arc 角度手柄需要先还原两个角度再调用 SetVertexPoint
        if (_widget is ArcWidget arc && _vertexIndex <= 1)
        {
            arc.StartAngle = _oldStartAngle;
            arc.SweepAngle = _oldSweepAngle;
            return;
        }

        ApplyPosition(_oldPos);
    }

    private void ApplyPosition(PointD pos)
    {
        if (_vertexIndex >= 0)
            DesignCanvasService.SetVertexPoint(_widget, _vertexIndex, pos);
    }
}
