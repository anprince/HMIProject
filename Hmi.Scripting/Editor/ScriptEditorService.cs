using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hmi.Core;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Indentation;
using ICSharpCode.AvalonEdit.Indentation.CSharp;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;
using Microsoft.CodeAnalysis;
using AvalonTextDoc = ICSharpCode.AvalonEdit.Document.TextDocument;
using CompletionTimer = System.Timers.Timer;

namespace Hmi.Scripting.Editor;

/// <summary>
/// 脚本编辑器服务 —— 聚合所有编辑器能力：
/// 语法高亮、括号匹配、代码折叠、搜索面板、实时诊断、代码补全、QuickInfo、参数提示等。
/// </summary>
public sealed class ScriptEditorService : IScriptEditorService
{
    private readonly RoslynLanguageService _roslyn;
    private TextEditor? _editor;
    private TextArea? _textArea;
    private FoldingManager? _foldingManager;
    private bool _ownsFoldingManager;
    private ScriptFoldingStrategy? _foldingStrategy;
    private TextMarkerService? _diagnosticMarkerService;
    private CompletionWindow? _completionWindow;
    private CompletionTimer? _completionTimer;
    private System.Windows.Controls.ToolTip? _quickInfoTooltip;

    private string _currentCode = "";
    private bool _disposed;

    public ScriptEditorService()
    {
        _roslyn = new RoslynLanguageService();
        _roslyn.DiagnosticsUpdated += OnDiagnosticsUpdated;
        EditorThemeManager.EditorHighlightRefreshed += OnHighlightRefreshed;
    }

    public void SetTags(IReadOnlyList<Tag> tags)
    {
        ScriptCompletionProvider.SetTags(tags);
        _roslyn.SetTags(tags);
    }

    public void SubmitCode(string code)
    {
        _currentCode = code;
        _roslyn.SubmitCode(code);
    }

    public IReadOnlyList<Diagnostic> CheckCode(string code)
    {
        return _roslyn.GetDiagnosticsImmediate(code);
    }

    public void SetEditorBackground(Brush background) { }

    /// <summary>设置外部 DLL 引用路径（转发到 RoslynLanguageService）</summary>
    public void SetExternalReferences(IEnumerable<string> paths)
    {
        _roslyn.SetExternalReferences(paths);
    }

    public void Configure(TextEditor editor)
    {
        _editor = editor;
        _textArea = editor.TextArea;

        // ── 1. 语法高亮 ──
        ApplySyntaxHighlighting();

        // ── 2. 括号匹配（使用 AvalonEdit 内置高亮） ──
        _textArea.TextView.LineTransformers.Add(new BracketHighlightTransformer(_textArea));

        // ── 3. 代码折叠 ──
        // 防止 AvalonDock 面板 Unload→Load 周期重复安装：
        // 前一个 ScriptEditorService 实例 Dispose 时调了 Uninstall，
        // 但 ServiceContainer 可能未完全清理，直接用 Install 会抛 ArgumentException。
        var existingFolding = _textArea.TextView.Services.GetService(typeof(FoldingManager)) as FoldingManager;
        if (existingFolding != null)
        {
            _foldingManager = existingFolding;
            _ownsFoldingManager = false;
        }
        else
        {
            _foldingManager = FoldingManager.Install(_textArea);
            _ownsFoldingManager = true;
        }
        _foldingStrategy = new ScriptFoldingStrategy();
        UpdateFoldings();
        _textArea.Document.Changed += (_, _) => UpdateFoldings();

        // ── 4. 搜索面板（Ctrl+F / Ctrl+H） ──
        SearchPanel.Install(editor);

        // ── 5. 实时诊断标记 ──
        // 同 FoldingManager，防御 AvalonDock 面板 Unload→Load 重复 AddService
        var existingMarker = _textArea.TextView.Services.GetService(typeof(TextMarkerService)) as TextMarkerService;
        if (existingMarker != null)
        {
            _diagnosticMarkerService = existingMarker;
        }
        else
        {
            _diagnosticMarkerService = new TextMarkerService(_editor.Document);
            _textArea.TextView.BackgroundRenderers.Add(_diagnosticMarkerService);
            _textArea.TextView.LineTransformers.Add(_diagnosticMarkerService);
            _textArea.TextView.Services.AddService(typeof(TextMarkerService), _diagnosticMarkerService);
        }

        // ── 6. C# 自动缩进 ──
        _textArea.IndentationStrategy = new CSharpIndentationStrategy(editor.Options);

        // ── 7. IntelliSense 触发 ──
        _textArea.TextEntering += OnTextEntering;
        _textArea.TextEntered += OnTextEntered;
        _textArea.KeyDown += OnKeyDown;

        // ── 8. QuickInfo 悬停提示 ──
        _textArea.TextView.MouseHover += OnMouseHover;
        _textArea.TextView.MouseHoverStopped += OnMouseHoverStopped;

        // ── 9. 编辑器颜色（由 XAML DynamicResource 控制，跟随主题切换）──
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.EnableHyperlinks = false;
        editor.Options.ShowTabs = false;
        editor.Options.ShowEndOfLine = false;

        // ── 10. 初始代码 ──
        _textArea.Document.TextChanged += OnDocumentTextChanged;
        _currentCode = editor.Text;
    }

    public async Task<DefinitionResult?> GoToDefinitionAsync(int caretOffset)
    {
        return await _roslyn.GoToDefinitionAsync(_currentCode, caretOffset);
    }

    public async Task<string?> GetQuickInfoAsync(int caretOffset)
    {
        return await _roslyn.GetQuickInfoAsync(_currentCode, caretOffset);
    }

    public async Task<SignatureHelpResult?> GetSignatureHelpAsync(int caretOffset)
    {
        return await _roslyn.GetSignatureHelpAsync(_currentCode, caretOffset);
    }

    // ── private helpers ──

    private void ApplySyntaxHighlighting()
    {
        if (_editor == null) return;
        string defName = EditorThemeManager.GetCurrentDefinitionName();
        var definition = HighlightingManager.Instance.GetDefinition(defName);
        _editor.SyntaxHighlighting = definition;
    }

    private void OnHighlightRefreshed(string theme)
    {
        if (_editor != null)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                _editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(
                    EditorThemeManager.GetCurrentDefinitionName());
            });
        }
    }

    private void UpdateFoldings()
    {
        if (_foldingManager == null || _foldingStrategy == null || _editor?.Document == null) return;
        try
        {
            var foldings = _foldingStrategy.CreateNewFoldings(_editor.Document, out _);
            _foldingManager.UpdateFoldings(foldings, -1);
        }
        catch { }
    }

    private void OnDocumentTextChanged(object? sender, EventArgs e)
    {
        if (_editor?.Document == null) return;
        _currentCode = _editor.Text;
        SubmitCode(_currentCode);
    }

    private void OnDiagnosticsUpdated(IReadOnlyList<Diagnostic> diagnostics)
    {
        if (_editor?.Dispatcher == null) return;
        _editor.Dispatcher.InvokeAsync(() =>
        {
            if (_diagnosticMarkerService == null || _editor?.Document == null) return;
            _diagnosticMarkerService.Clear();

            // ★ 行号偏移量 = Tags 编译期前缀行数
            int prefixLines = _roslyn.TagsPrefixLineCount;

            foreach (var diag in diagnostics)
            {
                var lineSpan = diag.Location.GetLineSpan();
                int startLine = lineSpan.StartLinePosition.Line - prefixLines;
                int startCol = lineSpan.StartLinePosition.Character;
                int endLine = lineSpan.EndLinePosition.Line - prefixLines;
                int endCol = lineSpan.EndLinePosition.Character;

                // 跳过调整后仍落在无效区域的诊断
                if (startLine < 0) continue;
                if (endLine < 0) continue;

                // 防止溢出：如果调整后的行号超出编辑器文档行数，限制到最后一行的末尾
                if (startLine + 1 > _editor.Document.LineCount)
                {
                    startLine = _editor.Document.LineCount - 1;
                    if (startLine < 0) continue;
                }
                if (endLine + 1 > _editor.Document.LineCount)
                {
                    endLine = _editor.Document.LineCount - 1;
                    if (endLine < 0) continue;
                }

                var docLine = _editor.Document.GetLineByNumber(startLine + 1);
                int startOffset = docLine.Offset + startCol;
                var endDocLine = _editor.Document.GetLineByNumber(endLine + 1);
                int endOffset = endDocLine.Offset + endCol;

                if (startOffset < 0) startOffset = 0;
                if (endOffset > _editor.Document.TextLength) endOffset = _editor.Document.TextLength;
                if (startOffset >= endOffset) endOffset = Math.Min(startOffset + 1, _editor.Document.TextLength);

                int length = endOffset - startOffset;
                if (length <= 0) continue;

                var marker = _diagnosticMarkerService.Create(startOffset, length, diag.GetMessage());
                marker.MarkerTypes = TextMarkerTypes.SquigglyUnderline;
                marker.MarkerColor = Color.FromRgb(0xF4, 0x47, 0x47);
                _diagnosticMarkerService.Add(marker);
            }
        });
    }

    // ── IntelliSense ──

    private void OnTextEntered(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        if (_textArea == null || _editor?.Document == null) return;

        string text = e.Text;
        if (text.Length == 0) return;
        char ch = text[0];

        if (ch == '.')
        {
            // 成员访问：立即弹出补全（方法/属性列表）
            _ = ShowCompletionWindowAsync();
        }
        else if (char.IsLetter(ch) || ch == '_')
        {
            // 标识符输入：200ms 防抖后弹出补全（MessageBox、Host 等）
            // 检查是否已处于补全窗口中，避免重复弹出
            if (_completionWindow != null) return;

            _completionTimer?.Stop();
            _completionTimer = new CompletionTimer(200) { AutoReset = false };
            _completionTimer.Elapsed += (_, _) =>
            {
                _editor?.Dispatcher.InvokeAsync(async () =>
                {
                    // 再次确认补全窗口未打开且编辑器仍存在
                    if (_completionWindow == null && _editor != null)
                        await ShowCompletionWindowAsync();
                });
            };
            _completionTimer.Start();
        }
    }

    private void OnTextEntering(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        if (_completionWindow != null)
        {
            if (e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0]))
            {
                _completionWindow.CompletionList.RequestInsertion(e);
            }
        }
    }

    private void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_textArea == null) return;

        if (e.Key == System.Windows.Input.Key.Space &&
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = ShowCompletionWindowAsync();
            return;
        }

        if (e.Key == System.Windows.Input.Key.F12)
        {
            e.Handled = true;
            _ = HandleGoToDefinition();
            return;
        }
    }

    private async Task HandleGoToDefinition()
    {
        if (_editor == null) return;
        try
        {
            var result = await GoToDefinitionAsync(_editor.CaretOffset);
            if (result == null) return;

            if (result.IsInCurrentDocument)
            {
                _editor.ScrollTo(result.Line + 1, result.Column + 1);
                _editor.Focus();
            }
            else
            {
                ShowTooltip(result.DisplayText);
            }
        }
        catch { }
    }

    private async Task ShowCompletionWindowAsync()
    {
        if (_textArea == null || _editor?.Document == null) return;

        try
        {
            // ★ 在 await 之前捕获所有同步状态（使用编辑器实时文本，而非 _currentCode）
            int caretOffset = _textArea.Caret.Offset;
            string codeSnapshot = _editor.Document.Text;
            int wordStart = FindWordStartOffset(caretOffset);

            // 1. 先同步收集 Tag 补全
            var tagCompletions = ScriptCompletionProvider.GetTagCompletions(_editor.Document, caretOffset);
            int tagCount = tagCompletions?.Count ?? 0;
            Debug.WriteLine($"[ShowCompletionWindow] caret={caretOffset}, wordStart={wordStart}, tagCompletions={tagCount}");

            // 2. 异步等待 Roslyn 补全结果（传入实时快照）
            var roslynCompletions = await _roslyn.GetCompletionSuggestionsAsync(codeSnapshot, caretOffset);
            Debug.WriteLine($"[ShowCompletionWindow] roslynCompletions={roslynCompletions.Count}");

            // 3. 如果两种补全都没有数据，不弹出窗口
            bool hasTagData = tagCompletions != null && tagCompletions.Count > 0;
            bool hasRoslynData = roslynCompletions.Count > 0;

            if (!hasTagData && !hasRoslynData)
            {
                Debug.WriteLine("[ShowCompletionWindow] Skipped: no completion data (both tag and roslyn empty)");
                return;
            }

            // 4. 创建并填充补全窗口（此时数据已就绪）
            _completionWindow = new CompletionWindow(_textArea);
            _completionWindow.StartOffset = wordStart;
            _completionWindow.EndOffset = caretOffset;

            if (hasTagData)
            {
                foreach (var item in tagCompletions!)
                    _completionWindow.CompletionList.CompletionData.Add(item);
            }

            if (hasRoslynData)
            {
                foreach (var item in roslynCompletions)
                    _completionWindow.CompletionList.CompletionData.Add(
                        new RoslynCompletionData(item.DisplayText, item.Description));
            }

            _completionWindow.Closed += (_, _) => _completionWindow = null;
            _completionWindow.Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShowCompletionWindow] Exception: {ex}");
            _completionWindow = null;
        }
    }

    /// <summary>从 caret 位置向前查找当前标识符的起始位置</summary>
    private int FindWordStartOffset(int caretOffset)
    {
        if (_editor?.Document == null) return caretOffset;

        string text = _editor.Document.Text;
        int pos = caretOffset - 1;

        // 向前跳过标识符字符（字母、数字、下划线）
        while (pos >= 0 && (char.IsLetterOrDigit(text[pos]) || text[pos] == '_'))
            pos--;

        return pos + 1;
    }

    // ── QuickInfo ──

    private void OnMouseHover(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_textArea?.Document == null) return;
        var pos = _textArea.TextView.GetPosition(e.GetPosition(_textArea.TextView));
        if (pos == null) return;
        int offset = _textArea.Document.GetOffset(pos.Value.Location);
        _ = ShowQuickInfoAt(offset);
    }

    private void OnMouseHoverStopped(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HideTooltip();
    }

    private async Task ShowQuickInfoAt(int offset)
    {
        try
        {
            var info = await _roslyn.GetQuickInfoAsync(_currentCode, offset);
            if (!string.IsNullOrWhiteSpace(info))
                ShowTooltip(info);
        }
        catch { }
    }

    private void ShowTooltip(string text)
    {
        if (_editor == null) return;
        HideTooltip();

        _quickInfoTooltip = new System.Windows.Controls.ToolTip
        {
            Content = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 500,
            },
            StaysOpen = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            HorizontalOffset = 10,
            VerticalOffset = 10,
        };
        _quickInfoTooltip.PlacementTarget = _editor;
        _quickInfoTooltip.IsOpen = true;
    }

    private void HideTooltip()
    {
        if (_quickInfoTooltip != null)
        {
            _quickInfoTooltip.IsOpen = false;
            _quickInfoTooltip = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _completionTimer?.Stop();
        _completionTimer?.Dispose();

        EditorThemeManager.EditorHighlightRefreshed -= OnHighlightRefreshed;
        _roslyn.DiagnosticsUpdated -= OnDiagnosticsUpdated;
        _roslyn.Dispose();
        _diagnosticMarkerService?.Clear();

        if (_foldingManager != null && _textArea != null && _ownsFoldingManager)
            FoldingManager.Uninstall(_foldingManager);
    }
}

// ── 辅助类型 ──

/// <summary>简单字符串补全数据</summary>
internal sealed class SimpleCompletionData : ICompletionData
{
    public SimpleCompletionData(string text)
    {
        Text = text;
        Content = text;
        Description = text;
        Priority = 1.0;
    }

    public ImageSource? Image => null;
    public string Text { get; }
    public object Content { get; }
    public object Description { get; }
    public double Priority { get; }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        textArea.Document.Replace(completionSegment.Offset, completionSegment.Length, Text);
    }
}

/// <summary>Roslyn 补全数据（带类型描述）</summary>
internal sealed class RoslynCompletionData : ICompletionData
{
    public RoslynCompletionData(string text, string description)
    {
        Text = text;
        Content = text;
        Description = description;
        Priority = 2.0; // 高于简单补全
    }

    public ImageSource? Image => null;
    public string Text { get; }
    public object Content { get; }
    public object Description { get; }
    public double Priority { get; }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        textArea.Document.Replace(completionSegment.Offset, completionSegment.Length, Text);
    }
}

/// <summary>BracketHighlightBgRenderer — 括号匹配背景高亮</summary>
internal sealed class BracketHighlightBgRenderer : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        // 括号匹配背景高亮通过 BracketHighlightTransformer 实现
    }
}

/// <summary>BracketHighlightTransformer — 高亮匹配的括号对 {}(), []</summary>
internal sealed class BracketHighlightTransformer : DocumentColorizingTransformer
{
    private readonly TextArea _textArea;

    public BracketHighlightTransformer(TextArea textArea)
    {
        _textArea = textArea;
    }

    protected override void ColorizeLine(DocumentLine line)
    {
        int caretOffset = _textArea.Caret.Offset;
        if (caretOffset < 0 || caretOffset >= CurrentContext.Document.TextLength) return;

        char caretChar = CurrentContext.Document.GetCharAt(caretOffset);
        char? matchingBracket = caretChar switch
        {
            '(' => ')', ')' => '(',
            '[' => ']', ']' => '[',
            '{' => '}', '}' => '{',
            _ => null
        };

        if (matchingBracket == null) return;

        // 在行中找到匹配括号并高亮
        string lineText = CurrentContext.Document.GetText(line.Offset, line.Length);
        for (int i = 0; i < lineText.Length; i++)
        {
            if (lineText[i] == caretChar || lineText[i] == matchingBracket.Value)
            {
                ChangeLinePart(
                    line.Offset + i,
                    line.Offset + i + 1,
                    element => element.TextRunProperties.SetBackgroundBrush(
                        new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50))));
            }
        }
    }
}

/// <summary>TextMarkerService — 在文本上绘制诊断波浪线</summary>
internal sealed class TextMarkerService : DocumentColorizingTransformer, IBackgroundRenderer
{
    private readonly List<TextMarker> _markers = new();
    private readonly AvalonTextDoc _document;

    public TextMarkerService(AvalonTextDoc document)
    {
        _document = document;
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public TextMarker Create(int startOffset, int length, string message)
        => new(startOffset, length, message);

    public void Add(TextMarker marker) => _markers.Add(marker);
    public void Clear() => _markers.Clear();

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_markers.Count == 0) return;

        foreach (var marker in _markers)
        {
            try
            {
                var startLoc = _document.GetLocation(marker.StartOffset);
                var endLoc = _document.GetLocation(marker.EndOffset);
                var startTvp = new TextViewPosition(startLoc.Line, startLoc.Column);
                var endTvp = new TextViewPosition(endLoc.Line, endLoc.Column);
                var startPos = textView.GetVisualPosition(startTvp, VisualYPosition.LineTop);
                var endPos = textView.GetVisualPosition(endTvp, VisualYPosition.LineBottom);

                double y = endPos.Y - 2;
                double x1 = startPos.X;
                double x2 = endPos.X + textView.WideSpaceWidth;

                var pen = new Pen(new SolidColorBrush(marker.MarkerColor), 1.0);
                pen.Freeze();

                double waveWidth = 4;
                double waveHeight = 3;
                for (double x = x1; x < x2; x += waveWidth)
                {
                    double nextX = Math.Min(x + waveWidth, x2);
                    drawingContext.DrawLine(pen, new Point(x, y), new Point(x + waveWidth / 2, y - waveHeight));
                    drawingContext.DrawLine(pen, new Point(x + waveWidth / 2, y - waveHeight), new Point(nextX, y));
                }
            }
            catch { }
        }
    }

    protected override void ColorizeLine(DocumentLine line) { }
}

internal sealed class TextMarker
{
    public int StartOffset { get; }
    public int EndOffset { get; }
    public string Message { get; }
    public TextMarkerTypes MarkerTypes { get; set; } = TextMarkerTypes.SquigglyUnderline;
    public Color MarkerColor { get; set; } = Color.FromRgb(0xF4, 0x47, 0x47);

    public TextMarker(int startOffset, int length, string message)
    {
        StartOffset = startOffset;
        EndOffset = startOffset + Math.Max(length, 0);
        Message = message;
    }
}

[Flags]
internal enum TextMarkerTypes
{
    None = 0,
    SquigglyUnderline = 1,
    Underline = 2,
    Box = 4,
}
