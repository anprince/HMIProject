using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>翻译条目（按 Key 的第一段归入"画面"分组）。</summary>
public class TransEntry : INotifyPropertyChanged
{
    /// <summary>Key 不符合 画面.控件.用途 约定时的分组名。</summary>
    public const string Ungrouped = "（未分组）";

    private string _key = "";
    private string _value = "";

    public string Key
    {
        get => _key;
        set
        {
            if (_key == value) return;
            _key = value;
            OnPropertyChanged(nameof(Key));
            OnPropertyChanged(nameof(Screen));
            OnPropertyChanged(nameof(IsKeyConventionOk));
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            OnPropertyChanged(nameof(Value));
        }
    }

    /// <summary>分组名：Key 的第一个 "." 之前（即画面名）；无 "." 的旧式 Key 归入"（未分组）"。</summary>
    public string Screen
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_key)) return Ungrouped;
            var dot = _key.IndexOf('.');
            return dot > 0 ? _key[..dot] : Ungrouped;
        }
    }

    /// <summary>Key 是否符合 <c>画面名.控件名.用途</c> 约定（至少 3 段且每段非空）。</summary>
    public bool IsKeyConventionOk
    {
        get
        {
            var parts = _key.Split('.');
            return parts.Length >= 3 && parts.All(p => !string.IsNullOrWhiteSpace(p));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>画面筛选下拉项（Screen=null 表示"全部画面"）。</summary>
public sealed class ScreenFilterItem
{
    public string? Screen { get; }
    public string Display { get; }

    public ScreenFilterItem(string? screen, string display)
    {
        Screen = screen;
        Display = display;
    }

    public override string ToString() => Display;
}

/// <summary>翻译管理对话框——按画面分组的 key × 语言网格编辑器。</summary>
public partial class TranslationDialog : Window
{
    private readonly Dictionary<string, ObservableCollection<TransEntry>> _langData
        = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, ICollectionView> _langViews
        = new(StringComparer.OrdinalIgnoreCase);

    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    /// <summary>当前画面筛选；null = 全部。</summary>
    private string? _screenFilter;

    /// <summary>Result：修改后的语言表与默认语言。</summary>
    public TranslationDialogResult Result { get; } = new();

    public TranslationDialog(Dictionary<string, string>? languages, string? defaultLanguage,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        InitializeComponent();
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;

        if (!string.IsNullOrWhiteSpace(defaultLanguage))
            Result.DefaultLanguage = defaultLanguage;

        LoadLanguages(languages);
        BuildTabs();
        BuildScreenFilter();
        BuildDefaultLanguageCombo();
    }

    private void LoadLanguages(Dictionary<string, string>? languages)
    {
        if (languages != null)
        {
            foreach (var (lang, json) in languages)
            {
                var entries = new ObservableCollection<TransEntry>();
                try
                {
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    if (dict != null)
                    {
                        foreach (var kv in dict.OrderBy(x => x.Key, StringComparer.Ordinal))
                            entries.Add(new TransEntry { Key = kv.Key, Value = kv.Value });
                    }
                }
                catch (JsonException)
                {
                    // 损坏的语言表按空表处理，避免整个对话框打不开
                }

                _langData[lang] = entries;
            }
        }

        // 确保至少有一个语言
        if (_langData.Count == 0)
        {
            _langData["zh"] = new ObservableCollection<TransEntry>();
            _langData["en"] = new ObservableCollection<TransEntry>();
        }

        if (!_langData.ContainsKey(Result.DefaultLanguage))
            Result.DefaultLanguage = _langData.Keys.OrderBy(k => k, StringComparer.Ordinal).First();

        // 各语言词条表独立存储，批量生成只写默认语言原文；这里对齐成同一份 Key 清单，
        // 其它语言缺的条目显示为空（= 待翻译），而不是整条不出现。
        NormalizeMissingKeys();
    }

    /// <summary>给缺少条目的语言补空译文，保证每种语言都能看到工程里的全部 Key。</summary>
    private void NormalizeMissingKeys()
    {
        var union = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entries in _langData.Values)
        {
            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key))
                    union.Add(entry.Key.Trim());
            }
        }

        if (union.Count == 0) return;

        foreach (var entries in _langData.Values)
        {
            var existing = new HashSet<string>(
                entries.Where(e => !string.IsNullOrWhiteSpace(e.Key)).Select(e => e.Key.Trim()),
                StringComparer.Ordinal);

            foreach (var key in union)
            {
                if (existing.Add(key))
                    entries.Add(new TransEntry { Key = key, Value = "" });
            }
        }
    }

    private void BuildTabs()
    {
        LangTabs.Items.Clear();
        foreach (var lang in _langData.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            LangTabs.Items.Add(new TabItem
            {
                Header = lang,
                Tag = lang,
            });
        }

        if (LangTabs.Items.Count > 0)
            LangTabs.SelectedIndex = 0;
    }

    private void BuildScreenFilter()
    {
        var screens = _langData.Values
            .SelectMany(entries => entries)
            .Select(entry => entry.Screen)
            .Distinct()
            .OrderBy(screen => screen, StringComparer.Ordinal)
            .ToList();

        ScreenFilterCombo.Items.Clear();
        ScreenFilterCombo.Items.Add(new ScreenFilterItem(null, "全部画面"));
        foreach (var screen in screens)
            ScreenFilterCombo.Items.Add(new ScreenFilterItem(screen, screen));

        ScreenFilterCombo.SelectedIndex = 0;
    }

    private void BuildDefaultLanguageCombo()
    {
        DefaultLangCombo.ItemsSource = _langData.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        DefaultLangCombo.SelectedItem = _langData.ContainsKey(Result.DefaultLanguage)
            ? Result.DefaultLanguage
            : _langData.Keys.FirstOrDefault();
    }

    private string? CurrentLang => (LangTabs.SelectedItem as TabItem)?.Tag as string;

    /// <summary>为某个语言建立"按画面分组 + 按 Key 排序 + 画面筛选"的视图。</summary>
    private ICollectionView BuildView(ObservableCollection<TransEntry> entries)
    {
        var view = new ListCollectionView(entries);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TransEntry.Screen)));
        view.SortDescriptions.Add(new SortDescription(nameof(TransEntry.Screen), ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription(nameof(TransEntry.Key), ListSortDirection.Ascending));
        view.Filter = FilterEntry;

        // 编辑 Key 后分组要跟着动（WPF 需要显式开启实时分组，否则要整表刷新）
        if (view is ICollectionViewLiveShaping live
            && live.CanChangeLiveGrouping && live.CanChangeLiveSorting)
        {
            live.LiveGroupingProperties.Add(nameof(TransEntry.Screen));
            live.LiveSortingProperties.Add(nameof(TransEntry.Key));
            live.IsLiveGrouping = true;
            live.IsLiveSorting = true;
        }

        return view;
    }

    private bool FilterEntry(object item)
    {
        if (_screenFilter == null) return true;
        return item is TransEntry entry && string.Equals(entry.Screen, _screenFilter, StringComparison.Ordinal);
    }

    private void LangTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries)) return;

        // 在别的语言页签新加的 Key，切过来时也要能看到（空译文）
        NormalizeMissingKeys();

        if (!_langViews.TryGetValue(lang, out var view))
        {
            view = BuildView(entries);
            _langViews[lang] = view;
        }

        TransGrid.ItemsSource = view;
        UpdateSummary();
    }

    private void ScreenFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScreenFilterCombo.SelectedItem is not ScreenFilterItem item) return;

        _screenFilter = item.Screen;
        foreach (var view in _langViews.Values) view.Refresh();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (SummaryText == null) return;
        var count = TransGrid.Items.Count;
        SummaryText.Text = _screenFilter == null
            ? $"共 {count} 条"
            : $"画面「{_screenFilter}」共 {count} 条";
    }

    private void TransGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        // Key 改了会换分组：提交后刷新一次（实时分组不可用时兜底）
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (CurrentLang is string lang && _langViews.TryGetValue(lang, out var view))
                view.Refresh();
            UpdateSummary();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void AddEntry_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries)) return;

        var entry = new TransEntry();
        entries.Add(entry);

        if (_langViews.TryGetValue(lang, out var view))
            view.Refresh();

        TransGrid.SelectedItem = entry;
        TransGrid.ScrollIntoView(entry);
    }

    private void AddLang_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog("添加语言", "输入语言代码 (如 ja, ko, vi):")
        {
            Owner = this,
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Result)) return;

        var input = dlg.Result.Trim().ToLowerInvariant();
        if (_langData.ContainsKey(input)) return;

        _langData[input] = new ObservableCollection<TransEntry>();
        NormalizeMissingKeys();
        BuildTabs();
        BuildDefaultLanguageCombo();

        for (var i = 0; i < LangTabs.Items.Count; i++)
        {
            if ((LangTabs.Items[i] as TabItem)?.Tag as string == input)
            {
                LangTabs.SelectedIndex = i;
                break;
            }
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries)) return;

        var path = _fileDialogService.ShowSaveFileDialog("JSON File|*.json|All Files|*.*",
            "导出翻译", $"translations_{lang}.json", ".json");
        if (path == null) return;

        var dict = entries.Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .GroupBy(x => x.Key.Trim())
            .ToDictionary(g => g.Key, g => g.Last().Value);
        File.WriteAllText(path,
            JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLang is not string lang || !_langData.TryGetValue(lang, out var entries)) return;

        var path = _fileDialogService.ShowOpenFileDialog("JSON File|*.json|All Files|*.*", "导入翻译");
        if (path == null) return;

        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (dict == null) return;

            entries.Clear();
            foreach (var kv in dict.OrderBy(x => x.Key, StringComparer.Ordinal))
                entries.Add(new TransEntry { Key = kv.Key, Value = kv.Value });

            if (_langViews.TryGetValue(lang, out var view)) view.Refresh();
            UpdateSummary();
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"导入失败: {ex.Message}", "错误");
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 不管 Key 是在哪个语言页签加的，落盘时各语言表都持有同一份 Key 清单（缺失=空译文）
        NormalizeMissingKeys();
        Result.Languages.Clear();

        foreach (var (lang, entries) in _langData)
        {
            var valid = entries
                .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .GroupBy(x => x.Key.Trim())
                .ToDictionary(g => g.Key, g => g.Last().Value);

            if (valid.Count > 0)
                Result.Languages[lang] = JsonSerializer.Serialize(valid);
        }

        if (DefaultLangCombo.SelectedItem is string defaultLanguage)
            Result.DefaultLanguage = defaultLanguage;

        DialogResult = true;
        Close();
    }
}
