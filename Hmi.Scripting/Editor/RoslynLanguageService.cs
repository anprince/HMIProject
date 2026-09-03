using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Hmi.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.CodeAnalysis.Text;

namespace Hmi.Scripting.Editor;

/// <summary>
/// Roslyn 语言服务 —— 管理 AdhocWorkspace 虚拟项目，
/// 提供实时诊断、QuickInfo、SignatureHelp、GoToDefinition 等能力。
/// 通过 SetExternalReferences 支持第三方 DLL 的智能感知。
/// 通过 SetTags 注入 Tags 静态包装类，提供变量级 IntelliSense。
/// </summary>
public class RoslynLanguageService : IDisposable
{
    private readonly AdhocWorkspace _workspace;
    private Microsoft.CodeAnalysis.Project? _project;
    private Microsoft.CodeAnalysis.Document? _document;

    /// <summary>缓存的 Tags 包装类源码（不含尾部换行），用于 prepend 到 Script.csx 中</summary>
    private string _tagsSource = "";

    /// <summary>Tags 源码在合并文档中的占用长度（用于位置偏移）</summary>
    private int _tagsPrefixLength;

    /// <summary>Tags 编译期完整源码（类定义 + Tags.__host = Host;），与 CSharpScriptEngine 一致</summary>
    private string _tagsCompileCode = "";

    /// <summary>Tags 编译期源码的行数（用于诊断行号偏移）</summary>
    private int _tagsPrefixLineCount;

    // ── 响应式诊断 ──
    private readonly Subject<string> _codeSubject = new();
    private IDisposable? _diagnosticSubscription;

    /// <summary>诊断结果变化事件（debounce 后触发）</summary>
    public event Action<IReadOnlyList<Diagnostic>>? DiagnosticsUpdated;

    /// <summary>当前源文本快照</summary>
    private SourceText? _currentSourceText;

    /// <summary>外部 DLL 引用路径（由 Studio ViewModel 设置）</summary>
    private List<string> _externalReferences = new();

    /// <summary>缓存的 Tags 列表（用于重建项目时重新注入）</summary>
    private IReadOnlyList<Tag>? _tags;

    public RoslynLanguageService()
    {
        // MEF host 必须包含 Features 程序集，否则 CompletionService 无法初始化
        var host = MefHostServices.Create(
            MefHostServices.DefaultAssemblies
                .Concat(new[]
                {
                    typeof(Hmi.Core.IScriptHost).Assembly,
                    typeof(Microsoft.CodeAnalysis.Completion.CompletionService).Assembly, // Features
                    Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features"),              // CSharp completion providers
                }));

        _workspace = new AdhocWorkspace(host);

        BuildProject();

        // 设置 debounce 500ms 的诊断管道
        _diagnosticSubscription = _codeSubject
            .DistinctUntilChanged()
            .Throttle(TimeSpan.FromMilliseconds(500))
            .ObserveOn(SynchronizationContext.Current ?? new SynchronizationContext())
            .Subscribe(code => TriggerDiagnostics(code));
    }

    /// <summary>
    /// 设置外部 DLL 引用路径，并重建虚拟项目以启用新引用的智能感知。
    /// </summary>
    public void SetExternalReferences(IEnumerable<string> paths)
    {
        _externalReferences = paths.ToList();
        BuildProject();
    }

    /// <summary>
    /// 设置工程 Tag 定义列表，生成 Tags.g.cs 静态包装类源码并作为额外文档注入 AdhocWorkspace。
    /// 传入 null 或空列表将移除 Tags 文档。
    /// </summary>
    public void SetTags(IReadOnlyList<Tag>? tags)
    {
        _tags = tags;
        // 重建项目以注入 Tags 文档（保留用户文档的 SourceText）
        var pendingCode = _currentSourceText?.ToString() ?? "";
        BuildProject();
        if (!string.IsNullOrEmpty(pendingCode))
        {
            EnsureDocument(pendingCode);
        }
    }

    /// <summary>（重新）构建 AdhocWorkspace 中的虚拟项目，包含 Tags.g.cs 和 Script.csx 两个文档</summary>
    private void BuildProject()
    {
        // 移除旧项目（如果存在）
        if (_project != null)
        {
            var oldSolution = _workspace.CurrentSolution;
            var newSolution = oldSolution.RemoveProject(_project.Id);
            bool removed = _workspace.TryApplyChanges(newSolution);
            if (!removed)
                Debug.WriteLine("[BuildProject] TryApplyChanges failed for old project removal");

            // 验证移除结果
            var checkProject = _workspace.CurrentSolution.GetProject(_project.Id);
            if (checkProject != null)
                Debug.WriteLine($"[BuildProject] WARNING: Old project still exists! Project count: {_workspace.CurrentSolution.ProjectIds.Count}");

            _document = null;
        }

        // 创建虚拟项目 —— isSubmission=true 表示脚本/REPL 模式，支持顶层语句
        // ⚠️ Submission 项目最多只能有 1 个文档！Tags 源码将在 EnsureDocument 中 prepend 到 Script.csx
        var projectInfo = ProjectInfo.Create(
            ProjectId.CreateNewId(),
            VersionStamp.Create(),
            "HmiScript",
            "HmiScript",
            LanguageNames.CSharp,
            isSubmission: true)
            .WithMetadataReferences(ScriptReferenceResolver.GetMetadataReferences(_externalReferences))
            .WithCompilationOptions(new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                usings: ScriptReferenceResolver.DefaultImports));

        _project = _workspace.AddProject(projectInfo);
        Debug.WriteLine($"[BuildProject] Created project, workspace project count: {_workspace.CurrentSolution.ProjectIds.Count}");

        // 缓存 Tags 源码（不在 workspace 中创建独立文档，将在 EnsureDocument 中 prepend）
        _tagsSource = (_tags != null && _tags.Count > 0)
            ? TagWrapperGenerator.Generate(_tags)
            : "";
        _tagsPrefixLength = string.IsNullOrEmpty(_tagsSource) ? 0 : _tagsSource.Length + 1; // +1 for newline separator

        // 编译期完整代码（类定义 + __host 赋值），与 CSharpScriptEngine.SetTags() 保持一致
        _tagsCompileCode = string.IsNullOrEmpty(_tagsSource)
            ? ""
            : _tagsSource + "\nTags.__host = Host;\n";
        _tagsPrefixLineCount = string.IsNullOrEmpty(_tagsCompileCode)
            ? 0
            : _tagsCompileCode.Count(c => c == '\n');

        Debug.WriteLine($"[BuildProject] Tags prefix length: {_tagsPrefixLength}, compile prefix lines: {_tagsPrefixLineCount}");
    }

    /// <summary>提交代码变更（触发 debounce 诊断）</summary>
    public void SubmitCode(string code)
    {
        _currentSourceText = SourceText.From(code);
        _codeSubject.OnNext(code);
    }

    /// <summary>立即触发诊断（不 debounce，编译检查按钮用）</summary>
    public IReadOnlyList<Diagnostic> GetDiagnosticsImmediate(string code)
    {
        return ComputeDiagnostics(code);
    }

    /// <summary>获取 QuickInfo（悬停提示）—— 基于 SemanticModel.GetSymbolInfo</summary>
    public async Task<string?> GetQuickInfoAsync(string code, int position)
    {
        EnsureDocument(code);
        if (_document == null) return null;
        int internalPos = position + _tagsPrefixLength;

        try
        {
            var semanticModel = await _document.GetSemanticModelAsync();
            if (semanticModel == null) return null;

            var syntaxTree = await _document.GetSyntaxTreeAsync();
            if (syntaxTree == null) return null;

            var root = await syntaxTree.GetRootAsync();
            var token = root.FindToken(internalPos);
            var node = token.Parent;
            if (node == null) return null;

            var symbolInfo = semanticModel.GetSymbolInfo(node);
            var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();

            if (symbol != null)
            {
                return symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            }

            // 如果没有符号信息，尝试显示类型信息
            var typeInfo = semanticModel.GetTypeInfo(node);
            if (typeInfo.Type != null)
            {
                return typeInfo.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>获取参数提示（SignatureHelp）</summary>
    public async Task<SignatureHelpResult?> GetSignatureHelpAsync(string code, int position)
    {
        EnsureDocument(code);
        if (_document == null) return null;
        int internalPos = position + _tagsPrefixLength;

        try
        {
            var semanticModel = await _document.GetSemanticModelAsync();
            if (semanticModel == null) return null;

            var syntaxTree = await _document.GetSyntaxTreeAsync();
            if (syntaxTree == null) return null;

            var root = await syntaxTree.GetRootAsync();
            var token = root.FindToken(internalPos);
            var node = token.Parent;

            while (node != null && !node.IsKind(SyntaxKind.InvocationExpression) && !node.IsKind(SyntaxKind.ArgumentList))
                node = node.Parent;

            if (node == null) return null;

            var symbolInfo = semanticModel.GetSymbolInfo(node);
            var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
            if (symbol is not IMethodSymbol method) return null;

            int argIndex = 0;
            if (node is Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax invocation)
            {
                var args = invocation.ArgumentList.Arguments;
                argIndex = args.Count(a => a.Span.End <= position);
            }

            return new SignatureHelpResult
            {
                MethodName = method.Name,
                Signature = method.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                Parameters = method.Parameters.Select(p => p.Name).ToArray(),
                ActiveParameter = Math.Min(argIndex, method.Parameters.Length - 1),
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Go to Definition</summary>
    public async Task<DefinitionResult?> GoToDefinitionAsync(string code, int position)
    {
        EnsureDocument(code);
        if (_document == null) return null;
        int internalPos = position + _tagsPrefixLength;

        try
        {
            var semanticModel = await _document.GetSemanticModelAsync();
            if (semanticModel == null) return null;

            var syntaxTree = await _document.GetSyntaxTreeAsync();
            if (syntaxTree == null) return null;

            var root = await syntaxTree.GetRootAsync();
            var token = root.FindToken(internalPos);
            var node = token.Parent;
            if (node == null) return null;

            var symbolInfo = semanticModel.GetSymbolInfo(node);
            var symbol = symbolInfo.Symbol;

            if (symbol == null && token.IsKind(SyntaxKind.IdentifierToken))
            {
                symbolInfo = semanticModel.GetSymbolInfo(token.Parent!);
                symbol = symbolInfo.Symbol;
            }

            if (symbol == null) return null;

            var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
            if (location != null && location.SourceTree != null)
            {
                var lineSpan = location.GetLineSpan();
                return new DefinitionResult
                {
                    IsInCurrentDocument = true,
                    Line = lineSpan.StartLinePosition.Line,
                    Column = lineSpan.StartLinePosition.Character,
                    DisplayText = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                };
            }

            return new DefinitionResult
            {
                IsInCurrentDocument = false,
                DisplayText = $"定义在: {symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}\n程序集: {symbol.ContainingAssembly?.Name ?? "未知"}",
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>获取 Roslyn 自动补全建议（使用 CompletionService，支持成员补全）</summary>
    public async Task<IReadOnlyList<CompletionItemData>> GetCompletionSuggestionsAsync(string code, int position)
    {
        EnsureDocument(code);
        if (_document == null)
        {
            Debug.WriteLine("[GetCompletionSuggestions] _document is null after EnsureDocument");
            return Array.Empty<CompletionItemData>();
        }
        int internalPos = position + _tagsPrefixLength;

        try
        {
            var completionService = CompletionService.GetService(_document);
            if (completionService == null)
            {
                Debug.WriteLine("[GetCompletionSuggestions] CompletionService.GetService returned null — MEF Features missing?");
                return Array.Empty<CompletionItemData>();
            }

            var completionList = await completionService.GetCompletionsAsync(_document, internalPos);
            if (completionList == null)
            {
                Debug.WriteLine("[GetCompletionSuggestions] GetCompletionsAsync returned null");
                return Array.Empty<CompletionItemData>();
            }

            Debug.WriteLine($"[GetCompletionSuggestions] Got {completionList.ItemsList.Count} completion items");

            var result = new List<CompletionItemData>();
            foreach (var item in completionList.ItemsList)
            {
                if (string.IsNullOrWhiteSpace(item.DisplayText)) continue;
                result.Add(new CompletionItemData
                {
                    DisplayText = item.DisplayText,
                    InsertText = item.DisplayText,
                    Description = item.InlineDescription ?? "",
                    SortText = item.SortText ?? item.DisplayText,
                });
            }

            return result
                .DistinctBy(c => c.DisplayText)
                .OrderBy(c => c.SortText)
                .ToArray();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GetCompletionSuggestions] Exception: {ex}");
            return Array.Empty<CompletionItemData>();
        }
    }

    // ── private helpers ──

    private IReadOnlyList<Diagnostic> ComputeDiagnostics(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return Array.Empty<Diagnostic>();

        try
        {
            // 使用与 CSharpScriptEngine.Compile() 完全一致的编译方式，
            // 确保 return 语句、Host 全局变量等脚本特性被正确识别
            var options = ScriptOptions.Default
                .WithImports(ScriptReferenceResolver.DefaultImports)
                .WithReferences(ScriptReferenceResolver.GetAssemblies(_externalReferences));

            // ★ 拼接 Tags 编译期前缀（类定义 + Tags.__host = Host;），与 CSharpScriptEngine 一致
            string mergedCode = _tagsCompileCode + code;

            var script = CSharpScript.Create<object>(mergedCode, options, typeof(ScriptGlobals));
            var diagnostics = script.Compile();

            // 过滤掉落在 Tags 前缀区域的诊断，只保留用户代码区域的
            int prefixLines = _tagsPrefixLineCount;
            return diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Where(d =>
                {
                    int rawLine = d.Location.GetLineSpan().StartLinePosition.Line;
                    return rawLine >= prefixLines; // 只保留用户代码区域
                })
                .ToArray();
        }
        catch
        {
            return Array.Empty<Diagnostic>();
        }
    }

    private void TriggerDiagnostics(string code)
    {
        var diagnostics = ComputeDiagnostics(code);
        DiagnosticsUpdated?.Invoke(diagnostics);
    }

    /// <summary>
    /// 确保文档已创建且文本与当前代码同步。
    /// 将 Tags 包装类源码 prepend 到用户代码前（submission 项目只能有 1 个文档）。
    /// </summary>
    private void EnsureDocument(string code)
    {
        if (_project == null)
        {
            Debug.WriteLine("[EnsureDocument] _project is null, skipping");
            return;
        }

        // 合并 Tags 源码 + 用户代码
        string mergedCode = _tagsPrefixLength > 0
            ? _tagsSource + "\n" + code
            : code;
        var sourceText = SourceText.From(mergedCode);

        // 如果已有文档，尝试更新文本
        if (_document != null)
        {
            var existingDoc = _workspace.CurrentSolution.GetDocument(_document.Id);
            if (existingDoc != null)
            {
                var solution = _workspace.CurrentSolution.WithDocumentText(_document.Id, sourceText);
                bool applied = _workspace.TryApplyChanges(solution);
                if (applied)
                {
                    _document = _workspace.CurrentSolution.GetDocument(_document.Id);
                    return;
                }
                Debug.WriteLine("[EnsureDocument] TryApplyChanges failed, falling through to rebuild");
            }
            else
            {
                Debug.WriteLine("[EnsureDocument] Existing document not found in workspace, rebuilding");
            }
        }

        // Clean rebuild：移除旧文档 + 创建新文档（项目中始终只有 1 个文档）
        var oldDocId = _document?.Id;
        _document = null;

        if (oldDocId != null)
        {
            var solutionWithoutOld = _workspace.CurrentSolution.RemoveDocument(oldDocId);
            _workspace.TryApplyChanges(solutionWithoutOld);
        }

        var docInfo = DocumentInfo.Create(
            DocumentId.CreateNewId(_project.Id),
            "Script.csx",
            sourceCodeKind: SourceCodeKind.Script,
            loader: TextLoader.From(TextAndVersion.Create(sourceText, VersionStamp.Create())));
        _document = _workspace.AddDocument(docInfo);
        _project = _workspace.CurrentSolution.GetProject(_project.Id);
        Debug.WriteLine($"[EnsureDocument] Created document, mergedCode={mergedCode.Length} chars, prefix={_tagsPrefixLength}, docs in project={_project?.DocumentIds.Count}");
    }

    /// <summary>Tags 编译期前缀行数，供 ScriptEditorService 做诊断行号偏移</summary>
    public int TagsPrefixLineCount => _tagsPrefixLineCount;

    public void Dispose()
    {
        _diagnosticSubscription?.Dispose();
        _workspace.Dispose();
    }
}

/// <summary>Signature Help 结果</summary>
public sealed class SignatureHelpResult
{
    public string MethodName { get; init; } = "";
    public string Signature { get; init; } = "";
    public string[] Parameters { get; init; } = Array.Empty<string>();
    public int ActiveParameter { get; init; }
}

/// <summary>Go to Definition 结果</summary>
public sealed class DefinitionResult
{
    public bool IsInCurrentDocument { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public string DisplayText { get; init; } = "";
}

/// <summary>Roslyn 补全项数据</summary>
public sealed class CompletionItemData
{
    public string DisplayText { get; init; } = "";
    public string InsertText { get; init; } = "";
    public string Description { get; init; } = "";
    public string SortText { get; init; } = "";
}
