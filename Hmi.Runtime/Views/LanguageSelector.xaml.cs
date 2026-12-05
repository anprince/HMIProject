using System.Windows.Controls;
using Hmi.Engine;

namespace Hmi.Runtime.Views;

public partial class LanguageSelector : UserControl
{
    private readonly ILocalizationService _localizer;

    /// <summary>
    /// 重建列表期间抑制 SelectionChanged。
    /// 不给抑制标志会踩到一个真实现象：ComboBox 会记住旧的 SelectedItem（构造期是 "zh"），
    /// 新 ItemsSource 里重新出现 "zh" 时会补发一次 SelectionChanged，
    /// 把调用方刚 SetLanguage 的语种又切回中文（实测：启动默认 en 被下拉刷新改回 zh）。
    /// </summary>
    private bool _suppressSelection;

    public LanguageSelector()
    {
        InitializeComponent();
        _localizer = null!; // will be set via constructor chaining
    }

    public LanguageSelector(ILocalizationService localizer) : this()
    {
        _localizer = localizer;
        RefreshList();
    }

    /// <summary>重建语言列表并选中当前语种（工程加载后词条才可用，宿主需主动调用一次）。</summary>
    public void RefreshList()
    {
        var current = _localizer.CurrentLanguage;

        _suppressSelection = true;
        try
        {
            LangCombo.ItemsSource = null;
            LangCombo.ItemsSource = _localizer.GetLanguages().ToList();
            LangCombo.SelectedItem = current;
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;

        if (LangCombo.SelectedItem is string lang && lang != _localizer.CurrentLanguage)
        {
            _localizer.SetLanguage(lang);
        }
    }
}
