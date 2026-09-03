using System.Windows.Controls;
using Hmi.Studio.ViewModels;
using Hmi.Scripting.Editor;

namespace Hmi.Studio.Views;

/// <summary>脚本编辑器面板 —— 集成 ScriptEditorService，提供语法高亮/折叠/诊断/补全等能力</summary>
public partial class ScriptEditorPanel : UserControl
{
    private ScriptEditorService? _editorService;
    private ScriptEditorViewModel? _viewModel;
    private bool _isSettingCode; // 防止循环更新

    public ScriptEditorPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ScriptEditorViewModel vm)
        {
            _viewModel = vm;

            // 配置编辑器服务
            _editorService = new ScriptEditorService();
            if (vm.Tags != null)
                _editorService.SetTags(vm.Tags);
            _editorService.Configure(CodeEditor);

            // ── 代码同步：使用 Document.Text 避免破坏撤销栈 ──
            CodeEditor.Document.TextChanged += (s, args) =>
            {
                if (_isSettingCode) return;
                _viewModel.ScriptCode = CodeEditor.Document.Text;
            };

            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(ScriptEditorViewModel.ScriptCode)
                    && CodeEditor.Document.Text != vm.ScriptCode)
                {
                    SetCode(vm.ScriptCode);
                }
                if (args.PropertyName == nameof(ScriptEditorViewModel.Tags))
                {
                    if (vm.Tags != null)
                        _editorService?.SetTags(vm.Tags);
                }
            };

            // 设置初始文本
            SetCode(vm.ScriptCode ?? "");

            // 通知 ViewModel 编辑器引用（用于编译检查等）
            vm.SetEditorService(_editorService);
        }
    }

    private void OnUnloaded(object sender, System.Windows.RoutedEventArgs e)
    {
        _editorService?.Dispose();
        _editorService = null;
    }

    private void SetCode(string code)
    {
        _isSettingCode = true;
        CodeEditor.Document.Text = code ?? "";
        CodeEditor.Document.UndoStack.ClearAll();
        _isSettingCode = false;
    }
}
