using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;

namespace Hmi.Scripting.Editor;

/// <summary>
/// 脚本编辑器代码折叠策略 —— 只支持 #region/#endregion 和 {} 块折叠。
/// 基于括号扫描（O(n)），不依赖 Roslyn 语义分析。
/// </summary>
public class ScriptFoldingStrategy
{
    /// <summary>
    /// 生成折叠区域列表
    /// </summary>
    public IEnumerable<NewFolding> CreateNewFoldings(TextDocument document, out int firstErrorOffset)
    {
        firstErrorOffset = -1;
        var foldings = new List<NewFolding>();

        string text = document.Text;
        int length = text.Length;

        // Stack: item1 = startOffset, item2 = isRegion (true for #region, false for {)
        var stack = new Stack<(int StartOffset, bool IsRegion, int Line)>();

        for (int i = 0; i < length; i++)
        {
            char ch = text[i];

            if (ch == '{')
            {
                int line = document.GetLineByOffset(i).LineNumber;
                stack.Push((i + 1, false, line));
            }
            else if (ch == '}')
            {
                if (stack.Count > 0 && !stack.Peek().IsRegion)
                {
                    var (start, _, startLine) = stack.Pop();
                    int endLine = document.GetLineByOffset(i).LineNumber;

                    // Only fold if spans at least 2 lines
                    if (endLine > startLine)
                    {
                        foldings.Add(new NewFolding(start, i + 1)
                        {
                            Name = "{...}",
                            DefaultClosed = false,
                        });
                    }
                }
            }
            else if (ch == '#' && i + 1 < length)
            {
                // Check for #region and #endregion
                int lineStart = i;
                var line = document.GetLineByOffset(i);
                string lineText = document.GetText(line.Offset, line.Length).Trim();

                if (lineText.StartsWith("#region", StringComparison.Ordinal))
                {
                    string? name = lineText.Length > 7 ? lineText[7..].Trim() : null;
                    int lineNum = line.LineNumber;
                    stack.Push((line.EndOffset, true, lineNum));
                    i = line.EndOffset - 1; // skip to end of line
                }
                else if (lineText.StartsWith("#endregion", StringComparison.Ordinal))
                {
                    // Pop all non-region items until we find a region
                    (int StartOffset, bool IsRegion, int StartLine) regionStart = default;
                    bool foundRegion = false;

                    while (stack.Count > 0)
                    {
                        var item = stack.Pop();
                        if (item.IsRegion)
                        {
                            regionStart = item;
                            foundRegion = true;
                            break;
                        }
                    }

                    if (foundRegion)
                    {
                        int endLineNum = line.LineNumber;
                        if (endLineNum > regionStart.StartLine)
                        {
                            foldings.Add(new NewFolding(regionStart.StartOffset, line.EndOffset)
                            {
                                Name = "#region",
                                DefaultClosed = false,
                            });
                        }
                    }
                    i = line.EndOffset - 1;
                }
            }
        }

        return foldings.OrderBy(f => f.StartOffset);
    }
}
