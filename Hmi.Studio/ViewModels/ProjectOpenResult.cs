namespace Hmi.Studio.ViewModels;

/// <summary>打开工程的结果。区分"路径问题"与"格式不兼容"——后者已经弹过诊断，调用方不必再补提示。</summary>
public enum ProjectOpenResult
{
    /// <summary>已成功打开。</summary>
    Opened,

    /// <summary>路径不存在（文件与目录都没有）。</summary>
    PathNotFound,

    /// <summary>工程存在但与当前程序格式不兼容；诊断窗口已由打开方弹出。</summary>
    FormatIncompatible,
}
