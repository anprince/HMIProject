using Hmi.Core;

namespace Hmi.Studio.Services;

/// <summary>
/// 工程格式错误的统一呈现入口。
/// ViewModel 只依赖这个抽象，具体是弹诊断窗口还是降级成 MessageBox 由实现决定
/// （与 <see cref="IMessageDialogService"/> 同一思路：ViewModel 不直接碰 WPF）。
/// </summary>
public interface IProjectFormatErrorPresenter
{
    /// <summary>展示一次格式诊断（阻断时调用）。</summary>
    void Show(ProjectFormatReport report, string projectPath);

    /// <summary>展示一个格式异常（内部取 <see cref="ProjectFormatException.Report"/>）。</summary>
    void Show(ProjectFormatException exception);

    /// <summary>
    /// 展示"能打开但有警告"的提示（如格式版本号不一致）。
    /// 不阻断流程，只让用户知道保存时会升级版本号。
    /// </summary>
    void ShowVersionWarning(ProjectFormatReport report, string projectPath);
}
