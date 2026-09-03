using System.Windows.Controls;
using Hmi.Engine;

namespace Hmi.Runtime.Views;

public partial class LanguageSelector : UserControl
{
    private readonly ILocalizationService _localizer;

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

    private void RefreshList()
    {
        LangCombo.ItemsSource = null;
        var langs = _localizer.GetLanguages().ToList();
        LangCombo.ItemsSource = langs;
        LangCombo.SelectedItem = _localizer.CurrentLanguage;
    }

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LangCombo.SelectedItem is string lang && lang != _localizer.CurrentLanguage)
        {
            _localizer.SetLanguage(lang);
        }
    }
}
