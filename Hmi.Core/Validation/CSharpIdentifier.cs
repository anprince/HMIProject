using System.Collections.Generic;

namespace Hmi.Core.Validation;

/// <summary>
/// C# 标识符校验工具（零依赖，Studio/脚本层均可复用）。
/// 命名规则：非空、首字符为字母或下划线、其余字符为字母/数字/下划线、且不能是 C# 关键字。
/// </summary>
public static class CSharpIdentifier
{
    /// <summary>常见 C# 保留关键字（非完整列表，覆盖绝大多数使用场景）。</summary>
    private static readonly HashSet<string> Keywords = new()
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is",
        "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte",
        "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
        "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe",
        "ushort", "using", "virtual", "void", "volatile", "while",
        // 上下文关键字（部分）
        "var", "async", "await", "dynamic", "record", "init", "global"
    };

    /// <summary>判断字符串是否为合法的 C# 标识符（作为变量名）。</summary>
    public static bool IsValidCSharpIdentifier(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        if (Keywords.Contains(name))
            return false;

        for (int i = 0; i < name.Length; i++)
        {
            if (!IsValidIdentifierChar(name[i], i == 0))
                return false;
        }
        return true;
    }

    /// <summary>字符级规则：首字符为 _ 或字母，后续字符为 _/字母/数字。</summary>
    private static bool IsValidIdentifierChar(char ch, bool isFirst)
    {
        if (ch == '_') return true;
        if (char.IsLetter(ch)) return true;
        if (!isFirst && char.IsDigit(ch)) return true;
        return false;
    }
}
