using Hmi.Controls;

namespace Hmi.Tests;

/// <summary>
/// 数字小键盘编辑状态机测试：验证"打开即全选 → 首次输入覆盖 → 手动定位后插入追加"的两段式语义，
/// 以及小数点唯一、负号切换、退格、光标移动、鼠标拖选覆盖、超限判定等规则。
/// 全部为纯逻辑（无 WPF 元素），不需要 STA 线程。
/// </summary>
public class NumericKeypadEditorTests
{
    // ─── 覆盖态（打开即全选）───

    [Fact]
    public void Reset_EntersSelectAll_WithFormattedValue()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12.5");

        Assert.Equal("12.5", ed.Text);
        Assert.True(ed.SelectAll);
        Assert.True(ed.HasSelection);
        Assert.Equal(0, ed.SelectionStart);
        Assert.Equal(4, ed.SelectionLength);
        Assert.Equal(4, ed.CaretIndex);
    }

    [Fact]
    public void FirstInput_InSelectAll_ReplacesWholeText()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12.5");

        ed.Input("7");

        Assert.Equal("7", ed.Text);
        Assert.False(ed.SelectAll);
        Assert.Equal(1, ed.CaretIndex);
    }

    [Fact]
    public void SubsequentInput_AppendsAfterFirstReplace()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12.5");

        ed.Input("7");
        ed.Input("8");
        ed.Input("9");

        Assert.Equal("789", ed.Text);
    }

    [Fact]
    public void Dot_InSelectAll_ReplacesWithZeroDot()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("88.0");

        ed.Input(".");

        // 行首输入小数点自动补 0，保证文本始终可解析
        Assert.Equal("0.", ed.Text);
        Assert.True(ed.TryGetValue(out var v));
        Assert.Equal(0d, v);
    }

    // ─── 插入/追加模式 ───

    [Fact]
    public void SetCaret_ExitsSelectAll_AndInsertsAtCaret()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("1234");
        ed.SetCaret(2);

        Assert.False(ed.SelectAll);
        Assert.False(ed.HasSelection);

        ed.Input("9");

        Assert.Equal("12934", ed.Text);
        Assert.Equal(3, ed.CaretIndex);
    }

    [Fact]
    public void MoveCaret_LeftThenRight_InsertsAtExpectedPlace()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.SetCaret(3);
        ed.MoveCaret(-1); // 光标到 '2' 与 '3' 之间
        ed.Input("0");

        Assert.Equal("1203", ed.Text);
    }

    [Fact]
    public void MoveCaret_ClampedToTextBounds()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12");
        ed.SetCaret(0);

        ed.MoveCaret(-5);
        Assert.Equal(0, ed.CaretIndex);

        ed.MoveCaret(99);
        Assert.Equal(2, ed.CaretIndex);
    }

    // ─── 鼠标拖选覆盖 ───

    [Fact]
    public void Selection_InputReplacesSelectedRange()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12345");
        ed.SetSelection(1, 3); // 选中 "234"

        Assert.True(ed.HasSelection);
        Assert.Equal(1, ed.SelectionStart);
        Assert.Equal(3, ed.SelectionLength);

        ed.Input("88");

        Assert.Equal("1885", ed.Text);
        Assert.False(ed.HasSelection);
    }

    [Fact]
    public void SelectAllRange_RestoresFullSelection()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.SetCaret(1);
        ed.SelectAllRange();

        Assert.True(ed.SelectAll);
        Assert.Equal(3, ed.SelectionLength);
    }

    // ─── 删除 ───

    [Fact]
    public void Backspace_InSelectAll_ClearsText()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.Backspace();

        Assert.Equal("", ed.Text);
        Assert.Equal(0, ed.CaretIndex);
    }

    [Fact]
    public void Backspace_DeletesCharBeforeCaret()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.SetCaret(2);
        ed.Backspace();

        Assert.Equal("13", ed.Text);
        Assert.Equal(1, ed.CaretIndex);
    }

    [Fact]
    public void Backspace_AtStart_DoesNothing()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.SetCaret(0);
        ed.Backspace();

        Assert.Equal("123", ed.Text);
    }

    [Fact]
    public void Delete_RemovesCharAfterCaret()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.SetCaret(1);
        ed.Delete();

        Assert.Equal("13", ed.Text);
    }

    [Fact]
    public void Clear_EmptiesTextAndSelection()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("123");
        ed.Clear();

        Assert.Equal("", ed.Text);
        Assert.False(ed.HasSelection);
    }

    // ─── 小数点与负号 ───

    [Fact]
    public void Dot_OnlyOneAllowed()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("1.2");
        ed.SetCaret(3);
        ed.Input(".");
        ed.Input(".");

        Assert.Equal("1.2", ed.Text); // 第二个小数点被忽略
    }

    [Fact]
    public void Dot_AutoPrefixZero_WhenTypedAtStart()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("");
        ed.SetCaret(0);
        ed.Input(".");

        Assert.Equal("0.", ed.Text);
    }

    [Fact]
    public void Dot_AutoPrefixZero_AfterMinusSign()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("");
        ed.SetCaret(0);
        ed.Input("-");
        ed.Input(".");

        Assert.Equal("-0.", ed.Text);
    }

    [Fact]
    public void ToggleSign_AddsAndRemovesMinus()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("25");
        ed.ToggleSign();
        Assert.Equal("-25", ed.Text);

        ed.ToggleSign();
        Assert.Equal("25", ed.Text);
    }

    [Fact]
    public void ToggleSign_ExitsSelectAll()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("25");
        ed.ToggleSign();

        Assert.False(ed.SelectAll);
    }

    // ─── 解析与范围 ───

    [Fact]
    public void TryGetValue_ParsesNormalAndTrailingDot()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("12.");
        Assert.True(ed.TryGetValue(out var a));
        Assert.Equal(12d, a);

        ed.Reset("-3.5");
        Assert.True(ed.TryGetValue(out var b));
        Assert.Equal(-3.5d, b);
    }

    [Fact]
    public void TryGetValue_FailsForEmptyAndPartialText()
    {
        var ed = new NumericKeypadEditor();
        foreach (var s in new[] { "", "-", ".", "-." })
        {
            ed.Reset(s);
            Assert.False(ed.TryGetValue(out _));
        }
    }

    [Fact]
    public void IsOutOfRange_DetectsBoundaries()
    {
        var ed = new NumericKeypadEditor();

        ed.Reset("5");
        Assert.False(ed.IsOutOfRange(0, 100));

        ed.Reset("500");
        Assert.True(ed.IsOutOfRange(0, 100));

        ed.Reset("-1");
        Assert.True(ed.IsOutOfRange(0, 100));

        ed.Reset(""); // 非法文本不算越界，交由"非法"分支处理
        Assert.False(ed.IsOutOfRange(0, 100));
    }

    [Fact]
    public void Input_RespectsMaxLength()
    {
        var ed = new NumericKeypadEditor();
        ed.Reset("");
        for (var i = 0; i < NumericKeypadEditor.MaxLength + 5; i++)
            ed.Input("1");

        Assert.Equal(NumericKeypadEditor.MaxLength, ed.Text.Length);
    }
}
