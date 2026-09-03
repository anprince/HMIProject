using Hmi.Core;
using ICSharpCode.AvalonEdit;

namespace Hmi.Scripting.Editor;

/// <summary>脚本编辑器服务接口 —— 聚合所有编辑能力</summary>
public interface IScriptEditorService : IDisposable
{
    /// <summary>配置 AvalonEdit 编辑器，应用语法高亮、括号匹配、折叠、诊断、补全等能力</summary>
    void Configure(TextEditor editor);

    /// <summary>设置当前工程的 Tag 定义列表（用于补全和类型感知 IntelliSense）</summary>
    void SetTags(IReadOnlyList<Tag> tags);

    /// <summary>提交代码变更（触发实时诊断）</summary>
    void SubmitCode(string code);

    /// <summary>立即编译检查（不 debounce）</summary>
    System.Collections.Generic.IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> CheckCode(string code);

    /// <summary>设置编辑器背景色（用于错误标记颜色适配）</summary>
    void SetEditorBackground(System.Windows.Media.Brush background);

    /// <summary>Go to Definition</summary>
    System.Threading.Tasks.Task<DefinitionResult?> GoToDefinitionAsync(int caretOffset);

    /// <summary>获取光标位置 QuickInfo</summary>
    System.Threading.Tasks.Task<string?> GetQuickInfoAsync(int caretOffset);

    /// <summary>获取光标位置参数提示</summary>
    System.Threading.Tasks.Task<SignatureHelpResult?> GetSignatureHelpAsync(int caretOffset);

    /// <summary>设置外部 DLL 引用路径（第三方库智能感知支持）</summary>
    void SetExternalReferences(System.Collections.Generic.IEnumerable<string> paths);
}
