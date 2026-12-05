using System.Windows;
using Hmi.Core;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Views.Dialogs;

/// <summary>脚本编辑器模态弹窗 —— 深拷贝编辑，确定写回，取消丢弃</summary>
public partial class ScriptDialog : Window
{
    public ScriptEditorViewModel Editor { get; }

    private List<ScriptDef> _originalScripts;
    private bool _committed;

    /// <summary>
    /// 打开脚本编辑弹窗
    /// </summary>
    /// <param name="scripts">工程中的当前脚本列表</param>
    /// <param name="tagNames">工程 Tag 名称列表（提供代码补全）</param>
    /// <param name="selectScriptId">可选：需要预选中的脚本 ID，双击工程树节点时传入</param>
    public ScriptDialog(IEnumerable<ScriptDef> scripts, IReadOnlyList<string> tagNames, string? selectScriptId = null)
    {
        InitializeComponent();
        DataContext = this;

        // 深拷贝原始脚本列表（避免修改原数据）
        _originalScripts = scripts.Select(CloneScript).ToList();

        // 用临时 Project 承载脚本列表，加载到编辑器 ViewModel
        var tempTags = tagNames.Select(name => new Tag { Name = name }).ToList();
        var tempProject = new Project
        {
            Scripts = _originalScripts.ToList(),
            TagGroups = { new TagGroup { Name = "默认分组", Tags = tempTags } }
        };

        Editor = new ScriptEditorViewModel();
        Editor.LoadFromProject(tempProject);

        // 如果指定了预选脚本 ID，定位到对应项
        if (selectScriptId != null)
        {
            var target = Editor.Scripts.FirstOrDefault(s => s.Script.Id == selectScriptId);
            if (target != null)
            {
                Editor.SelectedScript = target;
            }
        }
    }

    /// <summary>获取编辑结果（仅在用户点击"确定"后返回修改后的列表）</summary>
    public List<ScriptDef> GetResult()
    {
        if (!_committed) return _originalScripts;

        Editor.SaveToProject();
        return Editor.Scripts.Select(s => s.Script).ToList();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 触发条件校验：不合法时留在弹窗内修正，避免无效配置写进工程
        if (!Editor.ValidateSelectedScriptEdits())
        {
            MessageBox.Show(Editor.OutputMessage, "触发条件无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _committed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static ScriptDef CloneScript(ScriptDef s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        TriggerType = s.TriggerType,
        TriggerCondition = s.TriggerCondition,
        ScriptBody = s.ScriptBody,
        Enabled = s.Enabled,
        TimeoutMs = s.TimeoutMs
    };
}
