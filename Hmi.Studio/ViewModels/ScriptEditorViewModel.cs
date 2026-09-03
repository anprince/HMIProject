using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Core;
using Hmi.Scripting;
using Hmi.Scripting.Editor;

namespace Hmi.Studio.ViewModels;

/// <summary>脚本编辑器 ViewModel —— 脚本列表管理、代码编辑、编译检查、搜索过滤</summary>
public partial class ScriptEditorViewModel : ObservableObject
{
    private readonly CSharpScriptEngine _scriptEngine = new();
    private Hmi.Core.Project? _project;
    private ScriptEditorService? _editorService;

    /// <summary>原始脚本列表</summary>
    public ObservableCollection<ScriptItemViewModel> Scripts { get; } = new();

    /// <summary>当前选中的脚本</summary>
    [ObservableProperty]
    private ScriptItemViewModel? _selectedScript;

    /// <summary>当前编辑的脚本代码</summary>
    [ObservableProperty]
    private string _scriptCode = "#region 使用提示\n\n// ── 变量读写（推荐 Tags 静态类，类型安全 + IntelliSense） ──\n// 读取:  var val = Tags.变量名;\n// 写入:  Tags.变量名 = 值;\n// ── 备选方式（动态变量名或双精度值时使用 Host） ──\n// 读取:  double? val = Host.ReadTag(\"变量名\");\n// 写入:  Host.WriteTag(\"变量名\", value);\n// 读取原始类型:  object? val = Host.ReadTagValue(\"变量名\");\n// 写入原始类型:  Host.WriteTagValue(\"变量名\", value);\n// ── 日志输出 ──\n//  Host.Log(\"message\");\n// ── 已自动导入的命名空间 ──\n//  System, System.Linq, System.Windows, Hmi.Core, Hmi.Scripting\n\n#endregion\n\n// 在此编写你的 C# 脚本\nreturn 0;";

    /// <summary>编译/执行输出消息</summary>
    [ObservableProperty]
    private string _outputMessage = "";

    /// <summary>输出消息颜色（成功=Green, 错误=Red）</summary>
    [ObservableProperty]
    private string _outputColor = "#888";

    /// <summary>脚本名称输入</summary>
    [ObservableProperty]
    private string _newScriptName = "";

    /// <summary>当前选中的触发器类型索引</summary>
    [ObservableProperty]
    private int _triggerTypeIndex;

    /// <summary>触发条件输入</summary>
    [ObservableProperty]
    private string _triggerCondition = "";

    /// <summary>脚本搜索过滤文本</summary>
    [ObservableProperty]
    private string _scriptFilterText = "";

    /// <summary>过滤后的脚本列表（绑定到 ListBox）</summary>
    public ObservableCollection<ScriptItemViewModel> FilteredScripts { get; } = new();

    /// <summary>脚本内容变更事件（用于外部脏状态跟踪）</summary>
    public event Action? ScriptModified;

    /// <summary>当前工程的 Tag 定义列表（提供给 ScriptEditorService 用于补全和类型感知 IntelliSense）</summary>
    [ObservableProperty]
    private IReadOnlyList<Tag>? _tags;

    /// <summary>触发器类型列表</summary>
    public static IReadOnlyList<string> TriggerTypes { get; } = new[]
    {
        "OnTagChange (变量变化)",
        "OnTimer (定时)",
        "OnScreenLoad (画面加载)",
        "OnScreenUnload (画面卸载)",
        "OnButtonClick (按钮点击)",
        "OnProjectLoad (工程加载)",
        "OnProjectUnload (工程退出)",
    };

    public ScriptEditorViewModel()
    {
    }

    /// <summary>设置编辑器服务引用（由 ScriptEditorPanel.xaml.cs 调用）</summary>
    public void SetEditorService(ScriptEditorService? service)
    {
        _editorService = service;
        if (_editorService != null && Tags != null)
            _editorService.SetTags(Tags);
    }

    // ─── 脚本过滤 ───

    partial void OnScriptFilterTextChanged(string value)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        FilteredScripts.Clear();
        string filter = ScriptFilterText?.Trim() ?? "";
        foreach (var item in Scripts)
        {
            if (string.IsNullOrEmpty(filter)
                || item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || item.TriggerDescription.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                FilteredScripts.Add(item);
            }
        }
    }

    // ─── 命令 ───

    [RelayCommand]
    private void AddScript()
    {
        if (string.IsNullOrWhiteSpace(NewScriptName)) return;

        var type = (ScriptTriggerType)Math.Clamp(TriggerTypeIndex, 0, 6);
        var script = new ScriptDef
        {
            Name = NewScriptName,
            TriggerType = type,
            TriggerCondition = string.IsNullOrWhiteSpace(TriggerCondition) ? null : TriggerCondition,
            ScriptBody =
            $"#region 使用提示\n\n" +
            $"/********************************************************************" +
            $"\n── 变量读写（推荐 Tags 静态类，类型安全 + IntelliSense） ──\n" +
            $"读取:  var val = Tags.变量名;\n" +
            $"写入:  Tags.变量名 = 值;\n" +           
            $"\n── 备选方式（动态变量名或双精度值时使用 Host） ──\n" +
            $"读取:  double? val = Host.ReadTag(\"变量名\");\n" +
            $"写入:  Host.WriteTag(\"变量名\", value);\n" +
            $"读取原始类型:  object? val = Host.ReadTagValue(\"变量名\");\n" +
            $"写入原始类型:  Host.WriteTagValue(\"变量名\", value);\n " +          
            $"\n── 日志输出 ── \n" +
            $"Host.Log(\"message\");\n " +
            $"" +
            $"\n── 已自动导入的命名空间 ──\n" +
            $"using System;\n" +
            $"using System.Linq;\n" +
            $"using System.Windows;\n" +
            $"using Hmi.Core;\n" +
            $"using Hmi.Scripting;\n" +
            $"*******************************************************************/ \n" +
            $"#endregion\n\n" +          
            $"// 在此编写你的 C# 脚本\n\n" +            
            $"return 0;"
        };

        var vm = new ScriptItemViewModel(script);
        Scripts.Add(vm);
        SelectedScript = vm;
        ScriptCode = script.ScriptBody;

        NewScriptName = "";
        ApplyFilter();
        SetOutput("脚本已创建: " + script.Name, "#4CAF50");
        ScriptModified?.Invoke();
    }

    [RelayCommand]
    private void RemoveScript()
    {
        if (SelectedScript == null) return;
        var name = SelectedScript.Name;
        Scripts.Remove(SelectedScript);
        SelectedScript = null;
        ScriptCode = "";
        ApplyFilter();
        SetOutput("脚本已删除: " + name, "#888");
        ScriptModified?.Invoke();
    }

    [RelayCommand]
    private void CompileCheck()
    {
        if (SelectedScript == null || string.IsNullOrWhiteSpace(ScriptCode))
        {
            SetOutput("请先选择脚本并输入代码", "#FF9800");
            return;
        }

        SelectedScript.Script.ScriptBody = ScriptCode;
        var result = _scriptEngine.Compile(SelectedScript.Script.Id, ScriptCode);

        if (result.Success)
        {
            SetOutput($"编译通过 ({result.CompileTimeMs:F1}ms)", "#4CAF50");
        }
        else
        {
            var errors = string.Join("\n", result.Errors.Select(e => e.ToString()));
            SetOutput($"编译失败:\n{errors}", "#F44336");
        }
    }

    [RelayCommand]
    private async Task RunScript()
    {
        if (SelectedScript == null || string.IsNullOrWhiteSpace(ScriptCode))
        {
            SetOutput("请先选择脚本并输入代码", "#FF9800");
            return;
        }

        SelectedScript.Script.ScriptBody = ScriptCode;
        var host = new ScriptContext();
        var result = await _scriptEngine.CompileAndExecuteAsync(
            SelectedScript.Script.Id, ScriptCode, host);

        if (result.Success)
        {
            SetOutput($"执行成功 ({result.ExecutionTimeMs + result.CompileTimeMs:F1}ms)",
                "#4CAF50");
        }
        else
        {
            SetOutput($"执行失败: {result.Error}", "#F44336");
        }
    }

    /// <summary>从 Project.Scripts 加载脚本列表</summary>
    public void LoadFromProject(Hmi.Core.Project? project)
    {
        _project = project;
        Scripts.Clear();

        // 传递完整 Tag 定义列表（含 DataType）到编辑器服务（跨分组的全量展平视图）
        Tags = project?.AllTags?.ToList();
        if (_editorService != null && Tags != null)
            _editorService.SetTags(Tags);
        if (Tags != null)
            _scriptEngine.SetTags(Tags);

        if (project?.Scripts == null) return;

        foreach (var script in project.Scripts)
        {
            Scripts.Add(new ScriptItemViewModel(script));
        }
        ApplyFilter();
    }

    /// <summary>保存当前编辑的脚本到 Project.Scripts</summary>
    public void SaveToProject()
    {
        if (_project == null) return;

        if (SelectedScript != null)
        {
            SelectedScript.Script.ScriptBody = ScriptCode;
            SelectedScript.Script.TriggerType = (ScriptTriggerType)Math.Clamp(TriggerTypeIndex, 0, 6);
            SelectedScript.Script.TriggerCondition = string.IsNullOrWhiteSpace(TriggerCondition) ? null : TriggerCondition;
            SelectedScript.Name = SelectedScript.Script.Name;
        }

        _project.Scripts = Scripts.Select(s => s.Script).ToList();
    }

    /// <summary>选择脚本时更新代码编辑区和属性</summary>
    /// <summary>防止选择脚本时触发 ScriptModified</summary>
    private bool _suppressScriptModified;

    partial void OnScriptCodeChanged(string value)
    {
        if (_suppressScriptModified) return;
        // 用户编辑代码时通知外部（用于脏状态跟踪）
        ScriptModified?.Invoke();
    }

    partial void OnSelectedScriptChanged(ScriptItemViewModel? value)
    {
        if (value == null)
        {
            _suppressScriptModified = true;
            ScriptCode = "";
            TriggerTypeIndex = 0;
            TriggerCondition = "";
            _suppressScriptModified = false;
            return;
        }

        _suppressScriptModified = true;
        ScriptCode = value.Script.ScriptBody;
        TriggerTypeIndex = (int)value.Script.TriggerType;
        TriggerCondition = value.Script.TriggerCondition ?? "";
        _suppressScriptModified = false;
    }

    partial void OnTagsChanged(IReadOnlyList<Tag>? value)
    {
        if (_editorService != null && value != null)
            _editorService.SetTags(value);
    }

    private void SetOutput(string message, string color)
    {
        OutputMessage = message;
        OutputColor = color;
    }
}

/// <summary>脚本列表项 ViewModel</summary>
public partial class ScriptItemViewModel : ObservableObject
{
    public ScriptDef Script { get; }

    [ObservableProperty]
    private string _name;

    /// <summary>触发器类型描述</summary>
    public string TriggerDescription => Script.TriggerType switch
    {
        ScriptTriggerType.OnTagChange => $"变量: {Script.TriggerCondition ?? "-"}",
        ScriptTriggerType.OnTimer => $"定时: {Script.TriggerCondition ?? "0"}ms",
        ScriptTriggerType.OnScreenLoad => $"画面: {Script.TriggerCondition ?? "-"}",
        ScriptTriggerType.OnScreenUnload => $"画面: {Script.TriggerCondition ?? "-"}",
        ScriptTriggerType.OnButtonClick => $"控件: {Script.TriggerCondition ?? "-"}",
        ScriptTriggerType.OnProjectLoad => "工程加载",
        ScriptTriggerType.OnProjectUnload => "工程退出",
        _ => Script.TriggerCondition ?? ""
    };

    /// <summary>是否启用</summary>
    public bool IsEnabled
    {
        get => Script.Enabled;
        set
        {
            Script.Enabled = value;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsEnabled)));
        }
    }

    public ScriptItemViewModel(ScriptDef script)
    {
        Script = script;
        _name = script.Name;
    }
}
