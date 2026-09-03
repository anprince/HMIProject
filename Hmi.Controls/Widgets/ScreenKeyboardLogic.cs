namespace Hmi.Controls;

/// <summary>
/// 画布软键盘（ScreenKeyboardWidget）的纯逻辑辅助——不依赖 UI/运行时可单测。
/// </summary>
public static class ScreenKeyboardLogic
{
    /// <summary>特殊功能键（不追加文本，由运行时特殊处理）</summary>
    public const string Backspace = "⌫";
    public const string Enter = "↵";
    public const string Shift = "⇧";
    public const string ToggleSign = "±";

    /// <summary>判断某键是否为功能键（退格/回车/大小写/正负号）</summary>
    public static bool IsFunctionKey(string key) =>
        key == Backspace || key == Enter || key == Shift || key == ToggleSign;

    /// <summary>数字键盘是否允许该键（数字/小数点/正负号/功能键）</summary>
    public static bool IsNumericKeyAllowed(string key, bool isNumeric)
    {
        if (!isNumeric) return true;
        if (IsFunctionKey(key)) return true;
        if (key.Length != 1) return false;
        char c = key[0];
        return char.IsDigit(c) || c == '.' || c == '+' || c == '-';
    }

    /// <summary>应用大小写规则：Shift 按下时字母转小写（默认大写键盘）</summary>
    public static string ApplyCase(string key, bool shift)
    {
        if (shift && key.Length == 1 && char.IsLetter(key[0]))
            return key.ToLowerInvariant();
        return key;
    }

    /// <summary>应用正负号切换：以 - 开头则去掉，否则加 -；空串不加</summary>
    public static string ToggleSignText(string text) =>
        text.StartsWith("-") ? text[1..] : text.Length > 0 ? "-" + text : text;

    /// <summary>退格：删除最后一个字符，空串不变</summary>
    public static string BackspaceText(string text) =>
        text.Length > 0 ? text[..^1] : text;
}
