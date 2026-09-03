using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Controls;

namespace Hmi.Tests;

/// <summary>
/// 画布软键盘（ScreenKeyboardWidget）测试：验证纯按键逻辑（数字过滤/大小写/正负号/退格）、
/// 控件属性契约、渲染器按键打 Tag+CommandParameter、JSON 往返。
/// </summary>
public class ScreenKeyboardTests
{
    /// <summary>在 STA 线程执行创建 WPF 元素的断言</summary>
    private static void StaRun(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new System.Reflection.TargetInvocationException(error);
    }

    // ─── ScreenKeyboardLogic 纯逻辑 ───

    [Fact]
    public void IsFunctionKey_RecognizesSpecialKeys()
    {
        Assert.True(ScreenKeyboardLogic.IsFunctionKey(ScreenKeyboardLogic.Backspace));
        Assert.True(ScreenKeyboardLogic.IsFunctionKey(ScreenKeyboardLogic.Enter));
        Assert.True(ScreenKeyboardLogic.IsFunctionKey(ScreenKeyboardLogic.Shift));
        Assert.True(ScreenKeyboardLogic.IsFunctionKey(ScreenKeyboardLogic.ToggleSign));
        Assert.False(ScreenKeyboardLogic.IsFunctionKey("A"));
        Assert.False(ScreenKeyboardLogic.IsFunctionKey("7"));
    }

    [Theory]
    [InlineData("7", true)]
    [InlineData(".", true)]
    [InlineData("+", true)]
    [InlineData("A", false)]
    [InlineData("x", false)]
    [InlineData(ScreenKeyboardLogic.Backspace, true)]
    [InlineData(ScreenKeyboardLogic.ToggleSign, true)]
    public void IsNumericKeyAllowed_OnNumericKeyboard(string key, bool allowed)
    {
        Assert.Equal(allowed, ScreenKeyboardLogic.IsNumericKeyAllowed(key, isNumeric: true));
    }

    [Fact]
    public void IsNumericKeyAllowed_OnFullKeyboard_AllowsAll()
    {
        Assert.True(ScreenKeyboardLogic.IsNumericKeyAllowed("A", isNumeric: false));
        Assert.True(ScreenKeyboardLogic.IsNumericKeyAllowed(",", isNumeric: false));
    }

    [Theory]
    [InlineData("Q", false, "Q")]   // 默认大写，非 Shift 保持大写
    [InlineData("Q", true, "q")]    // Shift 后小写
    [InlineData("1", true, "1")]    // 数字不受 Shift 影响
    [InlineData(".", true, ".")]    // 标点不受 Shift 影响
    public void ApplyCase_ShiftTogglesLowercase(string key, bool shift, string expected)
    {
        Assert.Equal(expected, ScreenKeyboardLogic.ApplyCase(key, shift));
    }

    [Theory]
    [InlineData("12", "1")]        // 退格删尾
    [InlineData("", "")]           // 空串不变
    [InlineData("A", "")]
    public void BackspaceText_RemovesLastChar(string input, string expected)
    {
        Assert.Equal(expected, ScreenKeyboardLogic.BackspaceText(input));
    }

    [Theory]
    [InlineData("12", "-12")]       // 加负号
    [InlineData("-12", "12")]       // 去负号
    [InlineData("", "")]            // 空串不变
    public void ToggleSignText_TogglesSign(string input, string expected)
    {
        Assert.Equal(expected, ScreenKeyboardLogic.ToggleSignText(input));
    }

    // ─── 控件属性契约 ───

    [Fact]
    public void ScreenKeyboardWidget_Defaults()
    {
        var w = new ScreenKeyboardWidget();
        Assert.True(w.IsEnabled);
        Assert.True(w.IsNumeric);          // 默认数字键盘
        Assert.True(w.UpperCaseDefault);   // 默认大写
        Assert.IsAssignableFrom<IHasInteraction>(w);
    }

    // ─── 渲染器按键打 Tag + CommandParameter（STA）───

    [Fact]
    public void RenderScreenKeyboard_KeysHaveTagAndCommandParameter()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ScreenKeyboardWidget { IsNumeric = true };
            var fe = renderer.Render(w, designMode: false);

            // ScreenKeyboard 渲染为 Border → Grid → 按键 Button
            var grid = (fe as Border)?.Child as Grid;
            Assert.NotNull(grid);
            var keyButtons = grid!.Children.OfType<Button>().ToList();
            Assert.True(keyButtons.Count > 0);
            // 每个按键都有 KeyboardKey Tag 和键值 CommandParameter
            foreach (var btn in keyButtons)
            {
                Assert.Equal("KeyboardKey", btn.Tag);
                Assert.NotNull(btn.CommandParameter);
                Assert.Equal(btn.Content, btn.CommandParameter);
            }
        });
    }

    [Fact]
    public void RenderScreenKeyboard_Numeric_KeyCount()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ScreenKeyboardWidget { IsNumeric = true };
            var fe = renderer.Render(w, designMode: false);
            var grid = (fe as Border)?.Child as Grid;
            // 数字键盘 16 键，含空格跳过
            var keyButtons = grid!.Children.OfType<Button>().Where(b => b.Content?.ToString() != " ").ToList();
            Assert.Equal(14, keyButtons.Count); // 7,8,9,⌫,4,5,6,.,1,2,3,0,±,↵
        });
    }

    // ─── 序列化注册与往返 ───

    [Fact]
    public void ScreenKeyboardWidget_IsRegisteredInJsonConverter()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey("ScreenKeyboard"));
        Assert.Equal(typeof(ScreenKeyboardWidget), WidgetJsonConverter.KnownTypes["ScreenKeyboard"]);
    }

    [Fact]
    public void ScreenKeyboardWidget_Json_RoundTrip_AsWidget()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var options = new JsonSerializerOptions
        {
            Converters = { new WidgetJsonConverter() }
        };

        var original = new ScreenKeyboardWidget
        {
            Name = "kbd",
            X = 100, Y = 500, Width = 400, Height = 150,
            IsNumeric = false,
            UpperCaseDefault = false
        };

        var json = JsonSerializer.Serialize((Widget)original, options);
        Assert.Contains("\"$type\":\"ScreenKeyboard\"", json);

        var restored = (ScreenKeyboardWidget?)JsonSerializer.Deserialize<Widget>(json, options);
        Assert.NotNull(restored);
        Assert.Equal(original.Name, restored!.Name);
        Assert.Equal(original.IsNumeric, restored.IsNumeric);
        Assert.Equal(original.UpperCaseDefault, restored.UpperCaseDefault);
    }
}
