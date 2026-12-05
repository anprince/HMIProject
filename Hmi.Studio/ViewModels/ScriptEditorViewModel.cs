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
    private string _scriptCode = "#region 使用提示\n\n// ── 变量读写（推荐 Tags 静态类，类型安全 + IntelliSense） ──\n// 读取:  var val = Tags.变量名;\n// 写入:  Tags.变量名 = 值;\n// ── 备选方式（动态变量名或双精度值时使用 Host） ──\n// 读取:  double? val = Host.ReadTag(\"变量名\");\n// 写入:  Host.WriteTag(\"变量名\", value);\n// 读取原始类型:  object? val = Host.ReadTagValue(\"变量名\");\n// 写入原始类型:  Host.WriteTagValue(\"变量名\", value);\n// ── 日志输出 ──\n//  Host.Log(\"message\");\n// ── 异步等待（超时按协作取消生效） ──\n//  await Task.Delay(500);\n// ── 已自动导入的命名空间 ──\n//  System, System.Linq, System.Threading, System.Threading.Tasks, System.Windows, Hmi.Core, Hmi.Scripting\n\n#endregion\n\n// 在此编写你的 C# 脚本\nreturn 0;";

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

    /// <summary>触发器类型列表（Function 为预留值，编辑器暂不开放创建）</summary>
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
        var name = NewScriptName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        // 重名拒绝：避免列表里两个同名脚本无从区分
        if (Scripts.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SetOutput($"脚本名称已存在: {name}", "#FF9800");
            return;
        }

        var type = ClampTriggerType(TriggerTypeIndex);
        if (!ValidateTriggerCondition(type, TriggerCondition)) return;

        var script = new ScriptDef
        {
            Name = name,
            TriggerType = type,
            TriggerCondition = string.IsNullOrWhiteSpace(TriggerCondition) ? null : TriggerCondition.Trim(),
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
            $"\n── 异步等待（超时按协作取消生效） ──\n" +
            $"await Task.Delay(500);\n" +
            $"\n── 已自动导入的命名空间 ──\n" +
            $"using System;\n" +
            $"using System.Linq;\n" +
            $"using System.Threading;\n" +
            $"using System.Threading.Tasks;\n" +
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
    private async Task CompileCheck()
    {
        if (SelectedScript == null || string.IsNullOrWhiteSpace(ScriptCode))
        {
            SetOutput("请先选择脚本并输入代码", "#FF9800");
            return;
        }

        SelectedScript.Script.ScriptBody = ScriptCode;
        var scriptId = SelectedScript.Script.Id;
        var code = ScriptCode;

        // Roslyn 编译是 CPU 密集操作（单脚本可达数百毫秒），移出 UI 线程避免输入法/界面卡顿
        var result = await Task.Run(() => _scriptEngine.Compile(scriptId, code));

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
        var scriptId = SelectedScript.Script.Id;
        var code = ScriptCode;

        var result = await Task.Run(() =>
            _scriptEngine.CompileAndExecuteAsync(scriptId, code, host));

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
    /// <param name="project">工程</param>
    /// <param name="projectDirectory">工程目录（.hproj 文件路径或工程文件夹，用于解析脚本引用的相对路径与约定目录）</param>
    public void LoadFromProject(Hmi.Core.Project? project, string? projectDirectory = null)
    {
        _project = project;
        Scripts.Clear();
        _loadedScript = null;
        SelectedScript = null;

        // 传递完整 Tag 定义列表（含 DataType）到编辑器服务（跨分组的全量展平视图）
        Tags = project?.AllTags?.ToList();
        if (_editorService != null && Tags != null)
            _editorService.SetTags(Tags);
        if (Tags != null)
            _scriptEngine.SetTags(Tags);

        // 注入工程脚本引用（与 Runtime 侧 LoadScripts 同一解析口径）：
        // 缺了它，用第三方 DLL 的脚本在 Studio 里编译检查/IntelliSense 会误报错误，运行时却正常
        var references = ScriptReferenceResolver.MergeReferencePaths(project?.ScriptReferences, projectDirectory);
        _scriptEngine.SetExternalReferences(references);
        _editorService?.SetExternalReferences(references);

        if (project?.Scripts == null) return;

        foreach (var script in project.Scripts)
        {
            Scripts.Add(new ScriptItemViewModel(script));
        }
        ApplyFilter();
    }

    /// <summary>保存当前编辑的脚本到 Project.Scripts。触发条件非法时保留旧值并返回 false（消息见 OutputMessage）。</summary>
    public bool SaveToProject()
    {
        if (_project == null) return false;

        if (SelectedScript != null)
        {
            var type = ClampTriggerType(TriggerTypeIndex);
            var condition = string.IsNullOrWhiteSpace(TriggerCondition) ? null : TriggerCondition.Trim();
            if (!ValidateTriggerCondition(type, condition))
                return false; // 不改写旧值，避免非法触发条件存进工程

            SelectedScript.Script.ScriptBody = ScriptCode;
            SelectedScript.Script.TriggerType = type;
            SelectedScript.Script.TriggerCondition = condition;
            SelectedScript.Name = SelectedScript.Script.Name;
            SelectedScript.RefreshDisplay();
        }

        _project.Scripts = Scripts.Select(s => s.Script).ToList();
        return true;
    }

    /// <summary>校验当前编辑中的脚本触发条件（弹窗"确定"前调用；消息写入 OutputMessage）</summary>
    public bool ValidateSelectedScriptEdits()
    {
        if (SelectedScript == null) return true;
        return ValidateTriggerCondition(ClampTriggerType(TriggerTypeIndex), TriggerCondition);
    }

    /// <summary>OnTimer 最小周期：再短就是空转烧 CPU，没有工业场景需要</summary>
    private const int MinTimerPeriodMs = 100;

    private static ScriptTriggerType ClampTriggerType(int index)
        => (ScriptTriggerType)Math.Clamp(index, 0, Enum.GetValues<ScriptTriggerType>().Length - 1);

    /// <summary>触发条件按类型校验：不合法返回 false 并通过输出区提示</summary>
    private bool ValidateTriggerCondition(ScriptTriggerType type, string? condition)
    {
        switch (type)
        {
            case ScriptTriggerType.OnTimer:
                if (!int.TryParse(condition, out var periodMs) || periodMs <= 0)
                {
                    SetOutput("OnTimer 触发条件必须是正整数毫秒（如 1000）", "#F44336");
                    return false;
                }
                if (periodMs < MinTimerPeriodMs)
                {
                    SetOutput($"OnTimer 周期过短（{periodMs}ms）会空转占用 CPU，最小 {MinTimerPeriodMs}ms", "#FF9800");
                    return false;
                }
                return true;

            case ScriptTriggerType.OnTagChange:
                if (string.IsNullOrWhiteSpace(condition))
                {
                    SetOutput("OnTagChange 需要填写触发变量名", "#F44336");
                    return false;
                }
                if (Tags is { Count: > 0 }
                    && !Tags.Select(t => t.FullName).Contains(condition.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    SetOutput($"触发变量不存在: {condition.Trim()}（请按变量表填写全名，如 分组.变量名）", "#FF9800");
                    return false;
                }
                return true;

            case ScriptTriggerType.OnScreenLoad:
            case ScriptTriggerType.OnScreenUnload:
                if (string.IsNullOrWhiteSpace(condition))
                {
                    SetOutput("画面触发需要填写 ScreenId", "#F44336");
                    return false;
                }
                return true;

            case ScriptTriggerType.OnButtonClick:
                if (string.IsNullOrWhiteSpace(condition))
                {
                    SetOutput("按钮触发需要填写控件 Id", "#F44336");
                    return false;
                }
                return true;

            default:
                return true; // OnProjectLoad / OnProjectUnload 无触发条件
        }
    }

    /// <summary>选择脚本时更新代码编辑区和属性</summary>
    /// <summary>防止选择脚本时触发 ScriptModified</summary>
    private bool _suppressScriptModified;

    /// <summary>当前已加载到编辑区的脚本——切换选择时把未保存的编辑提交回去（代码 + 触发器字段），避免静默丢失</summary>
    private ScriptItemViewModel? _loadedScript;

    partial void OnScriptCodeChanged(string value)
    {
        if (_suppressScriptModified) return;
        // 用户编辑代码时通知外部（用于脏状态跟踪）
        ScriptModified?.Invoke();
    }

    partial void OnSelectedScriptChanged(ScriptItemViewModel? value)
    {
        // 切换前把上一个脚本的编辑提交回它的 ScriptDef（与显式保存同口径）；
        // 此前只有点保存才提交，改完触发器/代码直接点列表切换会静默丢失
        if (_loadedScript != null && !ReferenceEquals(_loadedScript, value))
        {
            _loadedScript.Script.ScriptBody = ScriptCode;
            _loadedScript.Script.TriggerType = ClampTriggerType(TriggerTypeIndex);
            _loadedScript.Script.TriggerCondition = string.IsNullOrWhiteSpace(TriggerCondition) ? null : TriggerCondition.Trim();
            _loadedScript.Name = _loadedScript.Script.Name;
            _loadedScript.RefreshDisplay();
        }
        _loadedScript = value;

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
        ScriptTriggerType.Function => "子程序",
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

    /// <summary>Script 的名称/触发器被外部修改后刷新列表项显示</summary>
    public void RefreshDisplay()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(TriggerDescription)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Name)));
    }
}
