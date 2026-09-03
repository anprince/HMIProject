using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>翻译条目</summary>
public class TransEntry : INotifyPropertyChanged
{
    private string _key = "";
    private string _value = "";

    public string Key { get => _key; set { _key = value; OnPropertyChanged(nameof(Key)); } }
    public string Value { get => _value; set { _value = value; OnPropertyChanged(nameof(Value)); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>翻译管理对话框——key × 语言 网格编辑器</summary>
public partial class TranslationDialog : Window
{
    private readonly Dictionary<string, ObservableCollection<TransEntry>> _langData
        = new(StringComparer.OrdinalIgnoreCase);
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    /// <summary>Result: 修改后的 Languages (langCode → JSON)</summary>
    public Dictionary<string, string> Result { get; } = new();

    public TranslationDialog(Dictionary<string, string>? languages,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        InitializeComponent();
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;

        LoadLanguages(languages);
        BuildTabs();
    }

    private void LoadLanguages(Dictionary<string, string>? languages)
    {
        if (languages == null) return;

        foreach (var (lang, json) in languages)
        {
            var entries = new ObservableCollection<TransEntry>();
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    foreach (var kv in dict.OrderBy(x => x.Key))
                        entries.Add(new TransEntry { Key = kv.Key, Value = kv.Value });
                }
            }
            catch { }

            _langData[lang] = entries;
        }

        // 确保至少有一个语言
        if (_langData.Count == 0)
        {
            _langData["zh"] = new ObservableCollection<TransEntry>();
            _langData["en"] = new ObservableCollection<TransEntry>();
        }
    }

    private void BuildTabs()
    {
        LangTabs.Items.Clear();
        foreach (var lang in _langData.Keys.OrderBy(k => k))
        {
            LangTabs.Items.Add(new TabItem
            {
                Header = lang,
                Tag = lang
            });
        }

        if (LangTabs.Items.Count > 0)
            LangTabs.SelectedIndex = 0;
    }

    private string? CurrentLang => (LangTabs.SelectedItem as TabItem)?.Tag as string;

    private void LangTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CurrentLang is string lang && _langData.TryGetValue(lang, out var entries))
        {
            TransGrid.ItemsSource = entries;
        }
    }

    private void AddLang_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog("添加语言", "输入语言代码 (如 ja, ko):");
        dlg.Owner = this;
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.Result))
        {
            var input = dlg.Result.Trim().ToLower();
            if (!_langData.ContainsKey(input))
            {
                _langData[input] = new ObservableCollection<TransEntry>();
                BuildTabs();

                for (int i = 0; i < LangTabs.Items.Count; i++)
                {
                    if ((LangTabs.Items[i] as TabItem)?.Tag as string == input)
                    {
                        LangTabs.SelectedIndex = i;
                        break;
                    }
                }
            }
        }
    }

    private void TransGrid_AddingNewItem(object sender, AddingNewItemEventArgs e)
    {
        e.NewItem = new TransEntry();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries))
            return;

        var path = _fileDialogService.ShowSaveFileDialog("JSON File|*.json|All Files|*.*",
            "导出翻译", $"translations_{lang}.json", ".json");
        if (path != null)
        {
            var dict = entries.Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .ToDictionary(x => x.Key, x => x.Value);
            System.IO.File.WriteAllText(path,
                JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries))
            return;

        var path = _fileDialogService.ShowOpenFileDialog("JSON File|*.json|All Files|*.*", "导入翻译");
        if (path != null)
        {
            try
            {
                var json = System.IO.File.ReadAllText(path);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    entries.Clear();
                    foreach (var kv in dict)
                        entries.Add(new TransEntry { Key = kv.Key, Value = kv.Value });
                    TransGrid.ItemsSource = null;
                    TransGrid.ItemsSource = entries;
                }
            }
            catch (System.Exception ex)
            {
                _dialogService.ShowError($"导入失败: {ex.Message}", "错误");
            }
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result.Clear();

        foreach (var (lang, entries) in _langData)
        {
            var valid = entries
                .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .ToDictionary(x => x.Key, x => x.Value);

            if (valid.Count > 0)
            {
                Result[lang] = JsonSerializer.Serialize(valid);
            }
        }

        DialogResult = true;
        Close();
    }
}
