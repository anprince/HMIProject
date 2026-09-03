using Hmi.Core;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace Hmi.Scripting.Editor;

/// <summary>
/// 自定义补全提供器 —— 在 Host.ReadTag(" / Host.WriteTag(" / Host.ReadTagValue(" / Host.WriteTagValue(" 
/// 上下文中注入工程 Tag 名列表（含类型信息），同时保留下层 Roslyn 代码补全。
/// </summary>
public static class ScriptCompletionProvider
{
    /// <summary>缓存的 Tag 定义列表（含类型信息）</summary>
    private static readonly Dictionary<string, DataType> _tagTypes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>缓存的 Tag 名称排序列表</summary>
    private static volatile string[] _tagNames = Array.Empty<string>();

    /// <summary>更新 Tag 定义列表（工程加载或变更时调用）</summary>
    public static void SetTags(IReadOnlyList<Tag>? tags)
    {
        lock (_tagTypes)
        {
            _tagTypes.Clear();
            if (tags != null)
            {
                foreach (var tag in tags)
                {
                    if (!string.IsNullOrEmpty(tag.Name))
                        _tagTypes[tag.Name] = tag.DataType;
                }
            }
        }
        _tagNames = _tagTypes.Keys.OrderBy(n => n).ToArray();
    }

    /// <summary>获取 Tag 的 DataType（用于补全描述）</summary>
    private static string? GetTagTypeDescription(string tagName)
    {
        lock (_tagTypes)
        {
            return _tagTypes.TryGetValue(tagName, out var dt) ? dt.ToString() : null;
        }
    }

    /// <summary>
    /// 检测当前光标位置是否在 Host.ReadTag(" / Host.WriteTag(" / ReadTagValue(" / WriteTagValue(" 等
    /// 字符串参数中，如果是则返回 Tag 名称补全项（含类型信息）。
    /// </summary>
    public static IList<ICompletionData>? GetTagCompletions(TextDocument document, int caretOffset)
    {
        if (_tagNames.Length == 0) return null;

        // 获取光标所在行文本
        var line = document.GetLineByOffset(caretOffset);
        string lineText = document.GetText(line.Offset, line.Length);

        // 计算光标在行中的位置
        int colInLine = caretOffset - line.Offset;

        // 检查是否在 ReadTag(" / WriteTag(" / ReadTagValue(" / WriteTagValue(" 的字符串参数中
        var patterns = new[] 
        { 
            "Host.ReadTagValue(\"", "Host.WriteTagValue(\"",
            "Host.ReadTag(\"", "Host.WriteTag(\"" 
        };
        foreach (var pattern in patterns)
        {
            int idx = lineText.IndexOf(pattern, StringComparison.Ordinal);
            if (idx >= 0)
            {
                int stringStart = idx + pattern.Length;
                if (colInLine >= stringStart)
                {
                    int closingQuote = lineText.IndexOf('"', stringStart);
                    bool insideString = (closingQuote < 0) || (colInLine <= closingQuote);
                    if (insideString)
                    {
                        return _tagNames.Select(name =>
                        {
                            var typeDesc = GetTagTypeDescription(name);
                            return (ICompletionData)new TagCompletionData(name, typeDesc);
                        }).ToList();
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Tag 补全项（含 DataType 类型描述）</summary>
    private sealed class TagCompletionData : ICompletionData
    {
        private readonly string _tagName;
        private readonly string? _typeDesc;

        public TagCompletionData(string tagName, string? typeDesc = null)
        {
            _tagName = tagName;
            _typeDesc = typeDesc;

            Text = tagName;
            Content = $"{tagName}  {(typeDesc != null ? $"({typeDesc})" : "")}";
            Description = typeDesc != null
                ? $"HMI Tag: {tagName} ({typeDesc})"
                : $"HMI Tag: {tagName}";
        }

        public System.Windows.Media.ImageSource? Image => null;
        public string Text { get; }
        public object Content { get; }
        public object Description { get; }
        public double Priority => 10.0; // 高于 Roslyn 补全优先级

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            // 替换从字符串开始到光标位置的文本
            var line = textArea.Document.GetLineByOffset(textArea.Caret.Offset);
            string lineText = textArea.Document.GetText(line.Offset, line.Length);
            int colInLine = textArea.Caret.Offset - line.Offset;

            // 找到最近的 " 位置
            int quotePos = colInLine - 1;
            while (quotePos >= 0 && lineText[quotePos] != '"')
                quotePos--;

            if (quotePos >= 0)
            {
                int replaceStart = line.Offset + quotePos + 1;
                int replaceLength = textArea.Caret.Offset - replaceStart;
                textArea.Document.Replace(replaceStart, replaceLength, Text + "\"");
                // 光标移到引号前
                textArea.Caret.Offset = replaceStart + Text.Length + 1;
            }
            else
            {
                textArea.Document.Replace(completionSegment.Offset, completionSegment.Length, Text);
            }
        }
    }
}
