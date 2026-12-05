namespace Hmi.Core;

/// <summary>
/// 脚本 Host API —— 脚本内通过全局变量 <c>Host</c> 访问以下能力。
/// 此接口放在 Core 层以保持零依赖，Hmi.Scripting 中提供具体实现。
/// </summary>
public interface IScriptHost
{
    // ─── Tag 读写 ───

    /// <summary>读取变量当前值（已应用 Scale/Offset 工程量变换为 double），不存在返回 null</summary>
    double? ReadTag(string tagName);

    /// <summary>写入变量值（double 类型，经 TagCache 乐观更新 + 异步下发 PLC）</summary>
    void WriteTag(string tagName, double value);

    /// <summary>读取变量原始类型值（Bool→bool, Int32→int, String→string 等），不存在或质量非 Good 返回 null</summary>
    object? ReadTagValue(string tagName);

    /// <summary>写入任意类型变量值（经 TagCache 乐观更新 + 异步下发 PLC），类型自动匹配变量定义</summary>
    void WriteTagValue(string tagName, object? value);

    // ─── 画面导航 ───

    /// <summary>切换到指定画面（通过 ScreenId）</summary>
    void NavigateTo(string screenId);

    // ─── 弹窗 ───

    /// <summary>
    /// 把画面以浮动弹窗弹出（居中、带遮罩、可关闭），与画面上的「弹出窗口」元件走同一条路径。
    /// </summary>
    /// <remarks>
    /// 默认空实现：只有运行端注入了弹窗委托的宿主才会真正开窗，
    /// 这样插件/测试里的自定义宿主实现不会因为接口新增成员而编译失败。
    /// </remarks>
    void OpenPopup(string screenId) { }

    /// <summary>关闭弹窗（按画面 Id）；<paramref name="screenId"/> 为 null 时关闭全部。默认空实现，同 <see cref="OpenPopup"/>。</summary>
    void ClosePopup(string? screenId = null) { }

    // ─── 日志 ───

    /// <summary>输出日志消息（脚本调试用，写入 NLog Info 级别）</summary>
    void Log(string message);

    // ─── 当前上下文 ───

    /// <summary>当前显示的主画面 ID（可能为 null）</summary>
    string? CurrentScreenId { get; }
}
