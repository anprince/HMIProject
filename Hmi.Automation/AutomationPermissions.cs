namespace Hmi.Automation;

/// <summary>自动化工具的权限位。默认只开 Read。</summary>
[Flags]
public enum AutomationPermissions
{
    None = 0,

    /// <summary>读取工程/运行时状态、截图。</summary>
    Read = 1,

    /// <summary>修改工程（增删改控件/画面），全部经 Undo 栈，可被用户撤销。</summary>
    WriteProject = 2,

    /// <summary>写入运行时变量（等价于操作员在画面上按键/输入）。</summary>
    WriteRuntime = 4,
}
