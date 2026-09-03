using System.Globalization;

namespace Hmi.Controls;

/// <summary>
/// 数字小键盘的文本编辑状态机（纯 C#，不依赖 WPF，可在 Hmi.Tests 中直接单测）。
/// <para>
/// 两段式输入语义（对齐威纶通 EBPro）：
/// 1. 打开键盘时进入 <see cref="SelectAll"/> 覆盖态 —— 整段高亮，按任意数字/小数点/± 都直接替换整段内容，
///    用户不必先按 CLR 清零；
/// 2. 手动点击预览框定位光标、拖选文本或按 ←/→ 后退出覆盖态，此后的输入在当前光标处插入、在末尾追加，
///    有选区时输入覆盖选区。
/// </para>
/// </summary>
public sealed class NumericKeypadEditor
{
    /// <summary>文本最大长度（含负号与小数点），超出后忽略输入，防止溢出预览框。</summary>
    public const int MaxLength = 16;

    private string _text = "0";
    private int _caret;
    private bool _selectAll = true;
    private int _selStart;
    private int _selLength;

    /// <summary>当前缓冲文本（可能为空串、"-"、".5" 等中间态）。</summary>
    public string Text => _text;

    /// <summary>插入符位置，取值范围 [0, Text.Length]。</summary>
    public int CaretIndex => _caret;

    /// <summary>true=覆盖态（整段高亮，下次输入直接替换整段）。</summary>
    public bool SelectAll => _selectAll;

    /// <summary>是否存在选区（覆盖态算作全选区）。</summary>
    public bool HasSelection => _selectAll || _selLength > 0;

    /// <summary>预览框选中起点：覆盖态为 0，否则为拖选起点（无选区时为光标位置）。</summary>
    public int SelectionStart => _selectAll ? 0 : (_selLength > 0 ? _selStart : _caret);

    /// <summary>预览框选中长度：覆盖态为整段长度，否则为拖选长度（无选区为 0）。</summary>
    public int SelectionLength => _selectAll ? _text.Length : _selLength;

    /// <summary>打开键盘：载入当前值并进入覆盖态。</summary>
    public void Reset(string initial)
    {
        _text = TrimToMaxLength(initial ?? "");
        _caret = _text.Length;
        _selectAll = true;
        _selStart = 0;
        _selLength = 0;
    }

    /// <summary>键入文本（数字 / 小数点 / 负号）。覆盖态下首次输入先清空再插入并退出覆盖态。</summary>
    public void Input(string? token)
    {
        if (string.IsNullOrEmpty(token)) return;
        foreach (var ch in token)
        {
            if (ch >= '0' && ch <= '9') InputChar(ch);
            else if (ch == '.' || ch == '。') InputChar('.');
            else if (ch == '-') ToggleSign();
        }
    }

    /// <summary>DEL：有选区删选区，否则删除光标前一位。</summary>
    public void Backspace()
    {
        if (HasSelection)
        {
            DeleteSelection();
            return;
        }
        if (_caret <= 0) return;
        _text = _text.Remove(_caret - 1, 1);
        _caret--;
    }

    /// <summary>Delete 键（物理键盘）：有选区删选区，否则删除光标后一位。</summary>
    public void Delete()
    {
        if (HasSelection)
        {
            DeleteSelection();
            return;
        }
        if (_caret >= _text.Length) return;
        _text = _text.Remove(_caret, 1);
    }

    /// <summary>±：切换正负号，负号仅允许出现在首位。会退出覆盖态。</summary>
    public void ToggleSign()
    {
        if (_text.StartsWith('-'))
        {
            _text = _text[1..];
            _caret = Math.Max(0, _caret - 1);
        }
        else
        {
            if (_text.Length >= MaxLength) return;
            _text = "-" + _text;
            _caret++;
        }
        ClearSelectionState();
    }

    /// <summary>CLR：清空全部内容并退出覆盖态。</summary>
    public void Clear()
    {
        _text = "";
        _caret = 0;
        ClearSelectionState();
    }

    /// <summary>←/→：移动插入符，自动退出覆盖态与选区。</summary>
    public void MoveCaret(int delta)
    {
        ClearSelectionState();
        _caret = Math.Clamp(_caret + delta, 0, _text.Length);
    }

    /// <summary>点击预览框定位插入符（退出覆盖态与选区）。</summary>
    public void SetCaret(int index)
    {
        ClearSelectionState();
        _caret = Math.Clamp(index, 0, _text.Length);
    }

    /// <summary>鼠标拖选一段文本（退出覆盖态）。选区存在时，输入覆盖选区。</summary>
    public void SetSelection(int start, int length)
    {
        _selectAll = false;
        var s = Math.Clamp(start, 0, _text.Length);
        var l = Math.Clamp(length, 0, _text.Length - s);
        _selStart = s;
        _selLength = l;
        _caret = s + l;
    }

    /// <summary>恢复整段选中（双击预览框 / Ctrl+A）。</summary>
    public void SelectAllRange()
    {
        _selectAll = true;
        _selStart = 0;
        _selLength = 0;
        _caret = _text.Length;
    }

    /// <summary>解析当前文本为数值。空串、"-"、"." 等中间态返回 false。</summary>
    public bool TryGetValue(out double value)
    {
        var s = _text.Trim();
        if (s.Length == 0 || s is "-" or "." or "-.")
        {
            value = 0;
            return false;
        }
        if (s.EndsWith('.')) s = s[..^1]; // "12." 视为 12
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>解析成功且超出 [min,max] 时为 true（用于超限标红）。</summary>
    public bool IsOutOfRange(double min, double max)
        => TryGetValue(out var v) && (v < min || v > max);

    // ─── 内部实现 ───

    private void InputChar(char ch)
    {
        if (HasSelection) DeleteSelection();

        if (ch == '.')
        {
            if (_text.Contains('.')) return;
            // 行首/负号后直接输入小数点时自动补 0，避免出现 ".5" 这种无法解析的文本
            var insert = (_caret == 0 || (_caret == 1 && _text.StartsWith('-'))) ? "0." : ".";
            InsertRaw(insert);
            return;
        }

        InsertRaw(ch.ToString());
    }

    private void InsertRaw(string s)
    {
        if (_text.Length + s.Length > MaxLength) return;
        _text = _text[.._caret] + s + _text[_caret..];
        _caret += s.Length;
    }

    private void DeleteSelection()
    {
        var start = _selectAll ? 0 : _selStart;
        var len = _selectAll ? _text.Length : _selLength;
        _text = _text.Remove(start, len);
        _caret = Math.Min(start, _text.Length);
        _selectAll = false;
        _selStart = 0;
        _selLength = 0;
    }

    private void ClearSelectionState()
    {
        _selectAll = false;
        _selStart = 0;
        _selLength = 0;
    }

    private static string TrimToMaxLength(string s)
        => s.Length <= MaxLength ? s : s[..MaxLength];
}
