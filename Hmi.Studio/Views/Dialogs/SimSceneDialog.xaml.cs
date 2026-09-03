using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using Hmi.Engine;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>模拟场景条目 ViewModel（用于 DataGrid 绑定）</summary>
public class SimEntryRow : INotifyPropertyChanged
{
    public string TagName { get; set; } = "";
    public string DataType { get; set; } = "Double";
    public string BehaviorType { get; set; } = "Fixed";
    public object? InitialValue { get; set; }

    // 显示用的参数字符串
    public string ParamsDisplay
    {
        get => JsonSerializer.Serialize(BehaviorParams);
        set
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(value))
                    BehaviorParams = JsonSerializer.Deserialize<Dictionary<string, double>>(value)
                                     ?? new Dictionary<string, double>();
                else
                    BehaviorParams = new Dictionary<string, double>();
            }
            catch { BehaviorParams = new Dictionary<string, double>(); }
            OnPropertyChanged(nameof(ParamsDisplay));
        }
    }

    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, double> BehaviorParams { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>联动规则 Row</summary>
public class SimLinkRow : INotifyPropertyChanged
{
    public string SourceTag { get; set; } = "";

    public string TargetsDisplay
    {
        get => JsonSerializer.Serialize(Targets);
        set
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(value))
                    Targets = JsonSerializer.Deserialize<Dictionary<string, object>>(value)
                              ?? new Dictionary<string, object>();
                else
                    Targets = new Dictionary<string, object>();
            }
            catch { Targets = new Dictionary<string, object>(); }
            OnPropertyChanged(nameof(TargetsDisplay));
        }
    }

    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, object> Targets { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>模拟场景管理对话框</summary>
public partial class SimSceneDialog : Window
{
    private readonly ObservableCollection<SimEntryRow> _entries = new();
    private readonly ObservableCollection<SimLinkRow> _links = new();
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    public SimSceneData? Result { get; private set; }

    public SimSceneDialog(SimSceneData? existing = null, IEnumerable<string>? tagNames = null,
        IMessageDialogService? dialogService = null, IFileDialogService? fileDialogService = null)
    {
        InitializeComponent();
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));

        if (existing != null)
        {
            SceneNameBox.Text = existing.Name;
            DeviceIdBox.Text = existing.DeviceId;

            foreach (var e in existing.Entries)
                _entries.Add(new SimEntryRow
                {
                    TagName = e.TagName,
                    DataType = e.DataType,
                    BehaviorType = e.BehaviorType,
                    InitialValue = e.InitialValue,
                    BehaviorParams = e.BehaviorParams ?? new()
                });

            foreach (var l in existing.Links)
                _links.Add(new SimLinkRow
                {
                    SourceTag = l.SourceTag,
                    Targets = l.Targets ?? new()
                });
        }
        else if (tagNames != null)
        {
            foreach (var name in tagNames)
                _entries.Add(new SimEntryRow { TagName = name });
        }
        else
        {
            // 默认样本数据
            _entries.Add(new SimEntryRow { TagName = "Temperature", DataType = "Double", BehaviorType = "RandomWalk",
                InitialValue = 25.0, BehaviorParams = new() { ["min"] = 0, ["max"] = 80, ["step"] = 1.5 } });
            _entries.Add(new SimEntryRow { TagName = "Motor_Run", DataType = "Boolean", BehaviorType = "Fixed",
                InitialValue = 0 });
            _entries.Add(new SimEntryRow { TagName = "Motor_Speed", DataType = "Double", BehaviorType = "Fixed",
                InitialValue = 0.0 });
        }

        EntriesGrid.ItemsSource = _entries;
        LinksGrid.ItemsSource = _links;
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowOpenFileDialog("SimScene File|*.simscene|All Files|*.*", "加载模拟场景");
        if (path != null)
        {
            try
            {
                var data = SimSceneManager.Load(path);

                SceneNameBox.Text = data.Name;
                DeviceIdBox.Text = data.DeviceId;

                _entries.Clear();
                foreach (var entry in data.Entries)
                    _entries.Add(new SimEntryRow
                    {
                        TagName = entry.TagName,
                        DataType = entry.DataType,
                        BehaviorType = entry.BehaviorType,
                        InitialValue = entry.InitialValue,
                        BehaviorParams = entry.BehaviorParams ?? new()
                    });

                _links.Clear();
                foreach (var link in data.Links)
                    _links.Add(new SimLinkRow
                    {
                        SourceTag = link.SourceTag,
                        Targets = link.Targets ?? new()
                    });
            }
            catch (System.Exception ex)
            {
                _dialogService.ShowError($"加载失败: {ex.Message}", "错误");
            }
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowSaveFileDialog("SimScene File|*.simscene|All Files|*.*",
            "保存模拟场景", SceneNameBox.Text + ".simscene", ".simscene");
        if (path != null)
        {
            try
            {
                var data = BuildScene();
                SimSceneManager.Save(path, data);
                _dialogService.ShowInfo("场景已保存", "成功");
            }
            catch (System.Exception ex)
            {
                _dialogService.ShowError($"保存失败: {ex.Message}", "错误");
            }
        }
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        // 清空当前并生成默认的示例场景
        _entries.Clear();
        _entries.Add(new SimEntryRow { TagName = "Var1", DataType = "Double", BehaviorType = "Sine",
            InitialValue = 0.0, BehaviorParams = new() { ["amplitude"] = 50, ["period"] = 100, ["offset"] = 50 } });
        _entries.Add(new SimEntryRow { TagName = "Var2", DataType = "Double", BehaviorType = "RandomWalk",
            InitialValue = 30.0, BehaviorParams = new() { ["min"] = 0, ["max"] = 100, ["step"] = 2 } });
        _entries.Add(new SimEntryRow { TagName = "Switch1", DataType = "Boolean", BehaviorType = "Toggle",
            InitialValue = 0, BehaviorParams = new() { ["periodTicks"] = 20 } });

        _links.Clear();
        _links.Add(new SimLinkRow
        {
            SourceTag = "Var1",
            Targets = new() { ["Var2"] = 75.0 }
        });

        SceneNameBox.Text = "DemoScene";
    }

    private SimSceneData BuildScene()
    {
        return new SimSceneData
        {
            Name = SceneNameBox.Text,
            DeviceId = DeviceIdBox.Text,
            Entries = _entries.Select(e => new SimEntry
            {
                TagName = e.TagName,
                DataType = e.DataType,
                BehaviorType = e.BehaviorType,
                InitialValue = e.InitialValue,
                BehaviorParams = e.BehaviorParams
            }).ToList(),
            Links = _links.Select(l => new SimLinkEntry
            {
                SourceTag = l.SourceTag,
                Targets = l.Targets
            }).ToList()
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = BuildScene();
        DialogResult = true;
        Close();
    }
}
