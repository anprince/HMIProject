using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Runtime.Views;

public partial class MainWindow
{
    /// <summary>
    /// 未绑定变量的数值控件的本地值（控件 Id → 已确认的数值）。
    /// 这类控件（演示/验证工程、画面原型常见）没有可写的 PLC 目标，值只留存在内存里，
    /// 否则"输入后确认"什么都不会发生：写不出去、缓存里也没有 Key 可读，画面永远是空框。
    /// </summary>
    private readonly Dictionary<string, double> _localNumericValues = new();

    /// <summary>点击可输入数值控件：取缓存值（或本地值）→ 解析标题 → 交给小键盘宿主。</summary>
    private void ShowNumericKeypad(NumericWidget w, FrameworkElement owner)
    {
        var bindingKey = w.GetBindingKey();
        var current = string.IsNullOrEmpty(bindingKey)
            ? (_localNumericValues.TryGetValue(w.Id, out var local) ? local : w.DefaultValue)
            : RawValue.ToDouble(_cache.Get(bindingKey).Raw);

        // 标题不拼接单位：单位由控件自身在画面上显示，键盘标题带「（mm）」既冗余又会随单位配置漂移
        var title = _localizer.GetString("numeric_input_title", "数值输入");

        ApplyKeypadLabels();
        _keypad.Show(w, owner, current, title, value => CommitNumericValue(w, owner, value));
    }

    /// <summary>确认数值：有绑定就写 PLC；没绑定就存本地并回填控件，保证确认后画面上看得到输入值。</summary>
    private void CommitNumericValue(NumericWidget w, FrameworkElement owner, double value)
    {
        if (string.IsNullOrEmpty(w.GetBindingKey()))
        {
            // 未绑定控件没有量程之外的语义约束问题（Min/Max 已由小键盘提交前 clamp），直接留存
            _localNumericValues[w.Id] = value;
            ApplyNumericText(owner, FormatNumericText(w, value));
            return;
        }

        WriteNumericValue(w, value);
    }

    private string FormatNumericText(NumericWidget w, double value)
        => ScreenRenderer.FormatNumericText(value, w.Decimals,
            _renderer.ResolveWidgetText(w.Unit, w.UnitKey), " ");

    /// <summary>把数值文本写进已渲染的数值控件：只读=Border+TextBlock，可输入=Button+TextBlock。</summary>
    private static void ApplyNumericText(FrameworkElement fe, string text)
    {
        switch (fe)
        {
            case TextBlock tb:
                tb.Text = text;
                break;
            case Border { Child: TextBlock inBorder }:
                inBorder.Text = text;
                break;
            case Button { Content: TextBlock inButton }:
                inButton.Text = text;
                break;
        }
    }

    /// <summary>系统小键盘的固定文案跟随界面语种（工程自定义键盘画面的文案由画面控件自身解析）。</summary>
    private void ApplyKeypadLabels()
        => NumericKeypad.ApplyLabels(
            _localizer.GetString("numeric_input_cancel", "取消"),
            _localizer.GetString("numeric_input_commit", "确认"),
            _localizer.GetString("numeric_input_close", "关闭（放弃修改）"));

    /// <summary>收起小键盘与就地编辑框（不提交）。画面重建/导航/弹窗关闭前调用。</summary>
    private void CloseNumericInput() => _keypad.Hide();

    /// <summary>
    /// 窗口级隧道按键：小键盘打开时接管外接键盘；就地编辑时只接管 Enter/Esc。
    /// 另外兜底 Ctrl+Alt+F12（全局热键注册失败时仍可用）。
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Alt 按下时 e.Key 是 Key.System，真实键在 e.SystemKey，两处都要判
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F12
            && (Keyboard.Modifiers & ModifierKeys.Control) != 0
            && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            e.Handled = true;
            TryOpenSystemSettings();
            return;
        }

        if (_keypad.TryHandlePhysicalKey(e.Key))
            e.Handled = true;
    }
}
