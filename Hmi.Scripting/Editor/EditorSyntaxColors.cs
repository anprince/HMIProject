using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace Hmi.Scripting.Editor;

/// <summary>
/// 语法高亮主题色定义与动态构建。
/// 从 AvalonEdit 内置 C# 高亮资源加载 XSHD，动态替换颜色后重建定义，
/// 支持 Dark/Light 两套色板，主题切换时重建并重新注册。
/// </summary>
public static class EditorSyntaxColors
{
    public const string HmiDarkCSharpDefName = "C#-HMI-Dark";
    public const string HmiLightCSharpDefName = "C#-HMI-Light";

    /// <summary>C# 高亮资源路径（AvalonEdit 内置）</summary>
    private const string BuiltInCSharpResource = "ICSharpCode.AvalonEdit.Highlighting.Resources.CSharp-Mode.xshd";

    #region Dark Theme Color Map

    private static readonly Dictionary<string, Color> DarkColorMap = new()
    {
        ["Comment"] = Color.FromRgb(0x57, 0xA6, 0x4A),
        ["String"] = Color.FromRgb(0xD6, 0x9D, 0x85),
        ["StringInterpolation"] = Color.FromRgb(0xD6, 0x9D, 0x85),
        ["Char"] = Color.FromRgb(0xD6, 0x9D, 0x85),
        ["NumberLiteral"] = Color.FromRgb(0xB5, 0xCE, 0xA8),
        ["Punctuation"] = Color.FromRgb(0xD4, 0xD4, 0xD4),
        ["ValueTypeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ReferenceTypeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ThisOrBaseReference"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["NullOrValueKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["Keywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["GotoKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ContextKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ExceptionKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["CheckedKeyword"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["UnsafeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["OperatorKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["NamespaceKeyword"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["AccessKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["Modifiers"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["TypeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["SemanticKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["AttributeKeywords"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["ParameterModifiers"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["GetSetAddRemove"] = Color.FromRgb(0x56, 0x9C, 0xD6),
        ["MethodCall"] = Color.FromRgb(0xDC, 0xDC, 0xAA),
        ["NumberTypeKeywords"] = Color.FromRgb(0x4E, 0xC9, 0xB0),
        ["NamespaceDeclaration"] = Color.FromRgb(0x4E, 0xC9, 0xB0),
        ["Preprocessor"] = Color.FromRgb(0x9B, 0x9B, 0x9B),
        ["Documentation"] = Color.FromRgb(0x60, 0x8B, 0x4E),
        ["InterfaceTypeKeywords"] = Color.FromRgb(0x4E, 0xC9, 0xB0),
    };

    #endregion

    #region Light Theme Color Map

    private static readonly Dictionary<string, Color> LightColorMap = new()
    {
        ["Comment"] = Color.FromRgb(0x00, 0x80, 0x00),
        ["String"] = Color.FromRgb(0xA3, 0x15, 0x15),
        ["StringInterpolation"] = Color.FromRgb(0xA3, 0x15, 0x15),
        ["Char"] = Color.FromRgb(0xA3, 0x15, 0x15),
        ["NumberLiteral"] = Color.FromRgb(0x09, 0x86, 0x58),
        ["Punctuation"] = Color.FromRgb(0x1E, 0x1E, 0x1E),
        ["ValueTypeKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["ReferenceTypeKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["ThisOrBaseReference"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["NullOrValueKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["Keywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["GotoKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["ContextKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["ExceptionKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["CheckedKeyword"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["UnsafeKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["OperatorKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["NamespaceKeyword"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["AccessKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["Modifiers"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["TypeKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["SemanticKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["AttributeKeywords"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["ParameterModifiers"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["GetSetAddRemove"] = Color.FromRgb(0x00, 0x00, 0xFF),
        ["MethodCall"] = Color.FromRgb(0x74, 0x53, 0x1F),
        ["NumberTypeKeywords"] = Color.FromRgb(0x2B, 0x91, 0xAF),
        ["NamespaceDeclaration"] = Color.FromRgb(0x2B, 0x91, 0xAF),
        ["Preprocessor"] = Color.FromRgb(0x80, 0x80, 0x80),
        ["Documentation"] = Color.FromRgb(0x00, 0x80, 0x00),
        ["InterfaceTypeKeywords"] = Color.FromRgb(0x2B, 0x91, 0xAF),
    };

    #endregion

    /// <summary>构建指定主题的 C# 高亮定义</summary>
    public static IHighlightingDefinition BuildDefinition(string theme)
    {
        var colorMap = theme == "Light" ? LightColorMap : DarkColorMap;
        string defName = theme == "Light" ? HmiLightCSharpDefName : HmiDarkCSharpDefName;

        // 加载 AvalonEdit 内置 C# XSHD 资源
        var asm = typeof(ICSharpCode.AvalonEdit.TextEditor).Assembly;
        using var stream = asm.GetManifestResourceStream(BuiltInCSharpResource);
        if (stream == null)
        {
            throw new InvalidOperationException($"无法加载内置 C# 高亮资源: {BuiltInCSharpResource}");
        }

        // 使用 XDocument 修改颜色
        var xdoc = XDocument.Load(stream);
        XNamespace ns = xdoc.Root!.Name.Namespace;

        foreach (var colorElem in xdoc.Descendants(ns + "Color"))
        {
            var nameAttr = colorElem.Attribute("name");
            if (nameAttr == null) continue;

            string colorName = nameAttr.Value;
            if (colorMap.TryGetValue(colorName, out var newColor))
            {
                var fgAttr = colorElem.Attribute("foreground");
                string hex = $"#{newColor.R:X2}{newColor.G:X2}{newColor.B:X2}";
                if (fgAttr != null)
                {
                    fgAttr.Value = hex;
                }
                else
                {
                    colorElem.Add(new XAttribute("foreground", hex));
                }
            }
        }

        // 从内存重新加载
        using var ms = new MemoryStream();
        xdoc.Save(ms);
        ms.Position = 0;
        using var reader = new XmlTextReader(ms);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    /// <summary>获取当前主题名称（从已注册定义推导）</summary>
    public static string GetCurrentThemeName()
    {
        var mgr = HighlightingManager.Instance;
        if (mgr.GetDefinition(HmiLightCSharpDefName) != null) return "Light";
        return "Dark";
    }
}
