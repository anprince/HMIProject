using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Storage;
using Hmi.Studio.Services;
using Hmi.Studio.ViewModels.Commands;
using Hmi.Studio.Views.DesignCanvas;
using NLog;

namespace Hmi.Studio.ViewModels;

/// <summary>Studio 主 ViewModel —— 统领所有子面板，管理工程全生命周期</summary>
public partial class MainWindowViewModel : ObservableObject
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly IProjectService _projectService;
    private readonly WidgetRegistry _widgetRegistry;
    private readonly IRecentProjectRepository _recentProjectRepository;
    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IProcessService _processService;
    private readonly IStudioDialogService _studioDialogService;
    private readonly IProjectFormatErrorPresenter _formatErrorPresenter;

    // ─── 子面板 ───
    public ToolboxViewModel Toolbox { get; }
    public PropertyPanelViewModel PropertyPanel { get; }
    public ProjectTreeViewModel ProjectTree { get; }
    public BindingPanelViewModel BindingPanel { get; }
    public ScriptEditorViewModel ScriptEditor { get; }
    public AgentPanelViewModel AgentPanel { get; }

    // ─── 状态 ───
    [ObservableProperty] private string _title = "HMI Studio";
    [ObservableProperty] private string _statusText = "就绪";
    [ObservableProperty] private bool _isProjectLoaded;
    [ObservableProperty] private string? _currentProjectPath;
    [ObservableProperty] private bool _isDirty;

    // ─── 多语言（设计期预览 + 属性面板词条 Key） ───

    /// <summary>设计画布预览语言（只影响显示，不改工程数据）。</summary>
    [ObservableProperty] private string? _previewLanguage;

    /// <summary>可选预览语言：内建中英包 + 工程语言表的并集（新建/打开工程、翻译管理保存后重建）。</summary>
    public ObservableCollection<string> LanguageOptions { get; } = new();

    /// <summary>工程可用词条 Key（属性面板 LangKey 下拉的数据源）。</summary>
    public ObservableCollection<string> LanguageKeys { get; } = new();

    partial void OnPreviewLanguageChanged(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        _designLocalizer.SetLanguage(value);
        RefreshCanvas();
        Log($"设计预览语言: {value}");
    }

    // ─── 最近打开方案（「文件」下拉里的二级子菜单） ───

    /// <summary>仓库读出来的原样快照（顺序即最近性）。UI 只看下面投影后的集合。</summary>
    private List<RecentProjectInfo> _recentSnapshot = new();

    /// <summary>最近打开方案（已投影成菜单条目，含「当前工程」标记）</summary>
    public ObservableCollection<RecentProjectMenuItem> RecentProjects { get; } = new();

    /// <summary>有没有最近记录：没有时子菜单置灰，免得点开一个空壳面板</summary>
    public bool HasRecentProjects => RecentProjects.Count > 0;

    /// <summary>
    /// 最近一次打开工程时的格式诊断（成功时可能只有警告，失败时是阻断性报告）。
    /// 供自动化工具把"为什么打不开"原样回传给调用方，而不是一句笼统的失败。
    /// </summary>
    public ProjectFormatReport? LastFormatReport { get; private set; }

    // ─── 工程数据和渲染器 ───
    public Project? Project { get; private set; }
    
    /// <summary>当前正在编辑的画面（可设置，双击工程树切换）</summary>
    public Screen EditingScreen
    {
        get => _editingScreen;
        set
        {
            if (_editingScreen != value)
            {
                _editingScreen = value;
                SelectedWidgets.Clear();
                UpdatePropertyPanel();
                OnPropertyChanged(nameof(EditingScreen));
                OnPropertyChanged(nameof(CurrentScreen));
                RefreshCanvas();
            }
        }
    }
    private Screen _editingScreen = new Screen { Name = "Screen1" };

    /// <summary>CurrentScreen 保持向后兼容（别名）</summary>
    public Screen CurrentScreen => EditingScreen;
    /// <summary>画布渲染器——必须与 DI 里的注册表同实例，插件注册的控件才能在画布上渲染出来</summary>
    public ScreenRenderer Renderer { get; }
    public UndoRedoManager UndoRedo { get; } = new();
    public WidgetRegistry Registry => _widgetRegistry;

    // ─── 选中的控件（支持多选）───
    public ObservableCollection<Widget> SelectedWidgets { get; } = new();
    public Widget? SelectedWidget => SelectedWidgets.FirstOrDefault();

    /// <summary>
    /// 当前工程的设备选择列表（供属性面板 DirectDeviceId 下拉选择）。
    /// 包含全部真实 PLC 设备，并始终在末尾追加本机内存（ModbusPro），
    /// 使按钮等控件在"直接地址"数据来源下可直接选择写入本机内存。
    /// </summary>
    public IEnumerable<DeviceOption> DeviceIds
    {
        get
        {
            var options = Project?.Devices
                .Select(d => new DeviceOption(d.Id, d.Id))
                .ToList() ?? new List<DeviceOption>();
            // 本机内存（ModbusPro）：每个工程默认自带，恒可选
            options.Add(new DeviceOption(LocalMemory.DeviceId, LocalMemory.DisplayName));
            return options;
        }
    }

    /// <summary>当前工程的画面列表（供属性面板 TargetScreenId 下拉选择）</summary>
    public IEnumerable<ScreenDisplayItem> ScreenDisplayItems =>
        Project?.Screens.OrderBy(s => s.ScreenNumber)
            .Select(s => new ScreenDisplayItem(s.Id, $"{s.ScreenNumber}. {s.Name}"))
        ?? Enumerable.Empty<ScreenDisplayItem>();

    /// <summary>当前工程的 TagItem 列表（缓存的可观察集合，供属性面板"绑定变量"下拉/弹窗选择，显示"分组.变量名"）。
    /// 用固定单一实例避免每次绑定求值重建集合导致过滤 view 失效；Tag 增删后调用 <see cref="RebuildTagNames"/> 刷新。</summary>
    public ObservableCollection<TagItem> TagItems { get; } = new();

    /// <summary>当前工程的变量表（分组）只读列表，供变量选择弹窗按分组过滤使用。</summary>
    public IReadOnlyList<TagGroup> TagGroups =>
        Project?.TagGroups ?? (IReadOnlyList<TagGroup>)Array.Empty<TagGroup>();

    /// <summary>重建 TagItems 集合内容（清空后按当前工程全部分组变量重新填充），供工程加载/新建/变量表编辑/导入后调用。</summary>
    private void RebuildTagNames()
    {
        TagItems.Clear();
        if (Project == null) return;
        foreach (var g in Project.TagGroups)
        {
            foreach (var item in TagItem.FromGroup(g))
                TagItems.Add(item);
        }
    }

    // ─── 画布设置 ───
    [ObservableProperty] private double _zoomLevel = 1.0;
    [ObservableProperty] private double _gridSize = 10.0;
    [ObservableProperty] private bool _isGridVisible;

    /// <summary>
    /// 网格吸附开关。默认关闭：拖动/放置控件完全按像素自由移动（Agent 生成的任意像素布局不会被挪动）；
    /// 只有显式开启（画布右键「开启网格吸附」/ 关闭时的「关闭网格吸附」）后，拖动才按 <see cref="GridSize"/> 对齐。
    /// </summary>
    [ObservableProperty] private bool _snapToGrid;

    /// <summary>画板深浅开关：true=深色画板（默认），false=浅色画板。仅影响设计器画布衬底，不改变画面纸 WYSIWYG。</summary>
    [ObservableProperty] private bool _isLightBoard;

    /// <summary>内存剪贴板（Widget 深拷贝列表）</summary>
    private List<Widget>? _clipboard;

    public event Action? CanvasRefreshRequested;

    // ─── 输出日志 ───
    public ObservableCollection<string> OutputLines { get; } = new();

    /// <summary>标记工程已修改</summary>
    public void MarkDirty()
    {
        if (!IsDirty)
        {
            IsDirty = true;
            UpdateTitle();
        }
    }

    /// <summary>更新标题栏文字（含脏标记 *）</summary>
    private void UpdateTitle()
    {
        var name = Project?.Name ?? "";
        Title = string.IsNullOrEmpty(name)
            ? "HMI Studio"
            : $"HMI Studio - {name}{(IsDirty ? " *" : "")}";
    }

    /// <summary>保存成功后重置状态</summary>
    private void OnSaved()
    {
        IsDirty = false;
        UpdateTitle();
        StatusText = $"工程已保存 ({DateTime.Now:HH:mm:ss})";
    }

    /// <summary>设计期翻译解析器（注入的本地化服务；词条来自工程语言表或内建中英包）。</summary>
    private readonly Hmi.Engine.ILocalizationService _designLocalizer;

    /// <summary>上次载入词条所用的语言表对象与其内容签名，用于判断是否需要重载。</summary>
    private Dictionary<string, string>? _designLangSource;
    private int _designLangStamp = -1;

    /// <summary>
    /// 设计期文本解析：把 <c>@lang:key</c> 解析成当前语言的文字。
    /// </summary>
    /// <remarks>
    /// 词条**按需重载**，而不是在每个"加载工程"入口显式初始化：只要当前工程的
    /// <see cref="Hmi.Core.Project.Languages"/> 换了对象或内容变了，下次取词条就会重新载入。
    /// 这样新建 / 打开 / 命令行 / 撤销后替换工程对象都能自动生效，不依赖谁记得调用；
    /// 内容变动用「条数 + 词条总长度」这个廉价签名识别（取字符串长度是 O(1)，渲染热路径上开销可忽略）。
    /// 加载策略与运行端一致：内建中英包打底 + 工程语言表按 key 覆盖——
    /// 老工程存的是保存当时的语言表，二选一的话新增控件文案会以键名画在设计画布上。
    /// </remarks>
    private string ResolveDesignText(string text)
    {
        var languages = Project?.Languages;
        var stamp = languages == null
            ? 0
            : HashCode.Combine(languages.Count, TotalEntryLength(languages));

        if (!ReferenceEquals(_designLangSource, languages) || stamp != _designLangStamp)
        {
            _designLangSource = languages;
            _designLangStamp = stamp;
            _designLocalizer.Initialize(BuiltInLanguagePack.Merge(languages), Project?.DefaultLanguage);
            // Initialize 会把当前语言重置成第一个可用语种，这里把用户选的预览语种再放回去，
            // 否则每次改词条/切工程都会悄悄跳回 zh。
            ApplyDesignLanguage();
        }

        return _designLocalizer.GetString(text);
    }

    /// <summary>把预览语种（缺省用工程默认语种）应用到设计期解析器。</summary>
    private void ApplyDesignLanguage()
    {
        var lang = PreviewLanguage;
        if (string.IsNullOrWhiteSpace(lang)) lang = Project?.DefaultLanguage;
        if (string.IsNullOrWhiteSpace(lang)) return;
        if (_designLocalizer.GetLanguages().Contains(lang))
            _designLocalizer.SetLanguage(lang);
    }

    /// <summary>
    /// 重建预览语言列表与词条 Key 列表。
    /// 新建/打开工程、翻译管理保存后调用；预览语种失效时回落到工程默认语言。
    /// </summary>
    public void RefreshLanguageOptions()
    {
        var merged = BuiltInLanguagePack.Merge(Project?.Languages);

        var languages = merged.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        LanguageOptions.Clear();
        foreach (var lang in languages) LanguageOptions.Add(lang);

        var target = PreviewLanguage;
        if (string.IsNullOrWhiteSpace(target) || !languages.Contains(target))
            target = Project?.DefaultLanguage;
        if (string.IsNullOrWhiteSpace(target) || !languages.Contains(target))
            target = languages.FirstOrDefault();

        if (target != null)
        {
            if (string.Equals(target, PreviewLanguage, StringComparison.Ordinal))
                _designLocalizer.SetLanguage(target);   // 语言表变了、语种没变：重放一次让词条生效
            else
                PreviewLanguage = target;               // setter 里 SetLanguage + RefreshCanvas
        }

        LanguageKeys.Clear();
        foreach (var key in BuiltInLanguagePack.AllKeys(Project?.Languages))
            LanguageKeys.Add(key);
    }

    /// <summary>强制下次取词条时重载语言表（翻译管理保存后调用，等长改写也能立刻生效）。</summary>
    public void InvalidateDesignLanguage()
    {
        _designLangSource = null;
        _designLangStamp = -1;
    }

    /// <summary>属性面板 LangKey 编辑器的建议器（XAML 不能直接绑方法，这里包成委托属性）。</summary>
    public Func<string, string?> LanguageKeySuggestion => SuggestLanguageKey;

    /// <summary>
    /// 属性面板 LangKey 编辑器的建议 Key：<c>画面名.控件名.用途</c>，重复时追加序号。
    /// </summary>
    /// <param name="propertyName">属性名（如 <c>TextKey</c>）；用途取去掉 Key 后缀的部分。</param>
    public string? SuggestLanguageKey(string propertyName)
    {
        var widget = SelectedWidget;
        var screen = CurrentScreen;
        if (widget == null || screen == null) return null;

        var purpose = propertyName.EndsWith("Key", StringComparison.Ordinal)
            ? propertyName[..^3]
            : propertyName;
        var baseKey = $"{screen.Name}.{widget.Name}.{purpose}";

        var existing = new HashSet<string>(BuiltInLanguagePack.AllKeys(Project?.Languages));
        if (!existing.Contains(baseKey)) return baseKey;

        for (var n = 2; ; n++)
        {
            var candidate = $"{baseKey}_{n}";
            if (!existing.Contains(candidate)) return candidate;
        }
    }

    private static int TotalEntryLength(Dictionary<string, string> languages)
    {
        var total = 0;
        foreach (var value in languages.Values) total += value?.Length ?? 0;
        return total;
    }

    public MainWindowViewModel(IProjectService projectService, WidgetRegistry widgetRegistry,
        IRecentProjectRepository recentProjectRepository, StudioAgentService agentService,
        IMessageDialogService dialogService, IFileDialogService fileDialogService,
        IProcessService processService, IStudioDialogService studioDialogService,
        IProjectFormatErrorPresenter formatErrorPresenter,
        Hmi.Engine.ILocalizationService designLocalizer)
    {
        _projectService = projectService;
        _widgetRegistry = widgetRegistry;
        _recentProjectRepository = recentProjectRepository;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;
        _processService = processService;
        _studioDialogService = studioDialogService;
        _formatErrorPresenter = formatErrorPresenter;
        _designLocalizer = designLocalizer;

        // 传入文本解析器：否则画布上的 @lang:key 会原样显示成键名（报警条就是典型：设计预览里
        // 显示的是一串英文键，运行时才被替换成"无报警"）
        Renderer = new ScreenRenderer(widgetRegistry, ResolveDesignText)
        {
            // 弹窗元件在设计画布上要显示"弹的哪张画面"，渲染器本身不持有工程，这里注入查名委托
            ScreenNameResolver = id => Project?.FindScreen(id)?.Name,
        };
        Toolbox = new ToolboxViewModel(widgetRegistry);
        PropertyPanel = new PropertyPanelViewModel();
        ProjectTree = new ProjectTreeViewModel(widgetRegistry);
        BindingPanel = new BindingPanelViewModel(widgetRegistry);
        ScriptEditor = new ScriptEditorViewModel();
        AgentPanel = new AgentPanelViewModel(agentService, this);

        // 监听所有编辑操作以追踪脏状态
        UndoRedo.CommandExecuted += MarkDirty;
        ScriptEditor.ScriptModified += MarkDirty;

        ProjectTree.ShowWelcomeHint();

        // 构造函数不能 await：最近列表必须在这里先拉一次，否则重启后「文件 → 最近打开方案」
        // 会一直是空的，直到用户自己保存/打开过一次。内部已吞掉异常，失败只降级为空列表。
        _ = RefreshRecentProjectsAsync();

        Log("HMI Studio ready. 42 widgets available.");
    }

    // ─── 文件操作 ───

    /// <summary>新建工程（公开方法，返回是否成功创建）</summary>
    public async Task<bool> CreateNewProjectAsync()
    {
        // 已有工程时提示保存
        if (Project != null)
        {
            var result = _dialogService.ShowYesNoCancel(
                "当前工程未保存，是否保存？", "新建工程");
            if (result == MessageDialogResult.Cancel) return false;
            if (result == MessageDialogResult.Yes)
                await SaveProject();
        }

        // 弹出新建工程对话框（选择名称 + 分辨率）
        var (success, projectName, width, height) = _studioDialogService.ShowNewProjectDialog();
        if (!success) return false;

        CreateNewProjectCore(projectName, width, height);
        return true;
    }

    /// <summary>
    /// 无对话框地新建工程（供 MCP new_project 调用）：只做数据构造与 UI 状态刷新，
    /// 不弹「是否保存」/「工程名分辨率」对话框——那些由 CreateNewProjectAsync 在调用前处理。
    /// </summary>
    public void CreateNewProjectCore(string projectName, int width, int height)
    {
        Project = ProjectFactory.CreateNew(projectName, width, height);
        _editingScreen = Project.Screens[0];
        ScriptEditor.LoadFromProject(Project);
        OnPropertyChanged(nameof(DeviceIds));
        OnPropertyChanged(nameof(ScreenDisplayItems));
        RebuildTagNames();
        CurrentProjectPath = null;
        IsProjectLoaded = true;
        IsDirty = false;
        UpdateTitle();
        StatusText = "就绪";
        ProjectTree.LoadProject(Project);
        BindingPanel.LoadTags(Project.TagGroups);
        AgentPanel.RefreshModelList();
        RefreshLanguageOptions();
        RefreshCanvas();
        // 欢迎页（最近工程列表）由 ShowDialog 模态打开，UI 路径靠列表 VM 的 RequestClose 关闭；
        // MCP 路径绕过那条链路，必须在这里统一关掉，否则新建完还挡着一个空列表窗口。
        _studioDialogService.CloseSolutionList();
        Log($"新工程已创建 ({width}×{height})，已预置默认账号 admin / eng / operator（初始密码同账号名）");
    }

    [RelayCommand]
    private async Task NewProject()
    {
        await CreateNewProjectAsync();
    }

    [RelayCommand]
    private async Task OpenProject()
    {
        try
        {
            var filePath = _fileDialogService.ShowOpenFileDialog(
                "HMI 工程 (*.hproj)|*.hproj", "打开工程");
            if (string.IsNullOrEmpty(filePath)) return;

            var result = await OpenProjectFromPathAsync(filePath);
            if (result == ProjectOpenResult.PathNotFound)
                _dialogService.ShowError($"工程路径不存在:\n{filePath}", "打开工程失败");
            // FormatIncompatible 已在 OpenProjectFromPathAsync 内部弹出带诊断的窗口，不再重复提示
        }
        catch (Exception ex)
        {
            Log($"打开工程失败: {ex.Message}");
            Logger.Error(ex, "打开工程失败");
            _dialogService.ShowError($"打开工程失败:\n{ex.Message}", "错误");
        }
    }

    [RelayCommand]
    internal async Task SaveProject()
    {
        if (Project == null) return;
        try
        {
            ScriptEditor.SaveToProject(); // 保存前同步脚本编辑器状态
            ValidateDirectAddressDeviceOnSave();
            // 目录同样合法（开发模式工程）。此前只判 File.Exists，于是目录工程保存时
            // 一律落到「另存为」——在自动化（MCP）场景下那是个弹给无人看的模态对话框，
            // 工具调用会一直挂着；实测就是这样把成果写成同级目录的 .hproj 的。
            // （OpenProjectFromPathAsync 早先修过同一类判断，此处是漏掉的一处）
            if (!string.IsNullOrEmpty(CurrentProjectPath)
                && (System.IO.File.Exists(CurrentProjectPath) || System.IO.Directory.Exists(CurrentProjectPath)))
            {
                await _projectService.SaveAsync(Project, CurrentProjectPath);
                await RecordRecentProjectAsync(CurrentProjectPath);
                Log($"工程已保存: {CurrentProjectPath}");
                OnSaved();
            }
            else
            {
                await SaveProjectAs();
            }
        }
        catch (Exception ex)
        {
            Log($"保存失败: {ex.Message}");
            StatusText = $"保存失败: {ex.Message}";
            Logger.Error(ex, "保存工程失败");
        }
    }

    [RelayCommand]
    private async Task SaveProjectAs()
    {
        if (Project == null) return;
        try
        {
            ScriptEditor.SaveToProject();
            ValidateDirectAddressDeviceOnSave();
            var filePath = _fileDialogService.ShowSaveFileDialog(
                "HMI Project|*.hproj|All Files|*.*",
                "另存为",
                $"{Project.Name}.hproj",
                ".hproj");
            if (string.IsNullOrEmpty(filePath)) return;

            CurrentProjectPath = filePath;
            await _projectService.SaveAsync(Project, CurrentProjectPath);
            await RecordRecentProjectAsync(CurrentProjectPath);
            Log($"工程已另存为: {CurrentProjectPath}");
            OnSaved();
        }
        catch (Exception ex)
        {
            Log($"另存失败: {ex.Message}");
            StatusText = $"另存失败: {ex.Message}";
            Logger.Error(ex, "另存工程失败");
        }
    }

    /// <summary>
    /// 保存到明确路径（无对话框）：供 MCP new_project 直接落盘为 .hproj。
    /// 路径可以尚未存在，ProjectService 会按扩展名决定打包形态。
    /// </summary>
    internal async Task SaveProjectToPathAsync(string path)
    {
        if (Project == null) return;

        ScriptEditor.SaveToProject();
        ValidateDirectAddressDeviceOnSave();
        CurrentProjectPath = path;
        await _projectService.SaveAsync(Project, path);
        await RecordRecentProjectAsync(path);
        Log($"工程已保存: {path}");
        OnSaved();
    }

    /// <summary>
    /// 保存前校验（不阻断）：
    /// ① 直接地址模式但未选目标设备的控件，运行时绑定 Key 会退化为纯地址（如 D20），
    ///    而其它同地址控件若选了设备则为复合 Key（如 ModbusPro|D20）——两者指向不同缓存条目，
    ///    写入控件更新后显示控件读不到值；
    /// ② 地址偏移配置问题（变量模式下误配、索引变量不在变量表、基地址不可偏移）。
    /// 此处输出警告日志与状态栏提示，提前暴露配置缺陷。
    /// </summary>
    private void ValidateDirectAddressDeviceOnSave()
    {
        if (Project?.Screens == null) return;

        var missing = new List<string>();
        var offsetIssues = new List<string>();
        var tagNames = Project.AllTags.Select(t => t.FullName).ToHashSet(StringComparer.Ordinal);

        foreach (var screen in Project.Screens)
        {
            if (screen == null) continue;
            foreach (var w in EnumerateWidgetsDeep(screen.Widgets))
            {
                if (w is not IHasDataBinding d) continue;
                var label = $"{screen.Name} : {(string.IsNullOrEmpty(w.Name) ? w.GetType().Name : w.Name)}";
                var hasOffset = d.DirectAddressOffset != 0 || !string.IsNullOrEmpty(d.DirectAddressOffsetTag);

                if (d.DataSource != DataSourceType.DirectAddress)
                {
                    if (hasOffset)
                        offsetIssues.Add($"{label} 的数据来源是「变量」，地址偏移不会生效" +
                                         $"（偏移 {d.DirectAddressOffset}，索引 {d.DirectAddressOffsetTag ?? "(空)"}）");
                    continue;
                }

                if (!string.IsNullOrEmpty(d.DirectAddress) && string.IsNullOrEmpty(d.DirectDeviceId))
                    missing.Add($"{label} @ {d.DirectAddress}");

                if (!hasOffset) continue;

                if (!string.IsNullOrEmpty(d.DirectAddressOffsetTag) && !tagNames.Contains(d.DirectAddressOffsetTag!))
                    offsetIssues.Add($"{label} 的偏移索引变量「{d.DirectAddressOffsetTag}」不在变量表中");

                if (string.IsNullOrEmpty(d.DirectAddress)) continue;

                var type = d.DirectDataType ?? AddressParser.DefaultDataType(d.DirectAddress);
                var plcType = Project.Devices.FirstOrDefault(x => x.Id == d.DirectDeviceId)?.PlcType
                              ?? Project.Devices.FirstOrDefault()?.PlcType;
                // 只配了索引变量时静态偏移为 0，用 1 探测一次以校验地址本身可偏移（0 会短路成功）
                var probeShift = d.DirectAddressOffset != 0 ? d.DirectAddressOffset : 1;
                if (!PlcAddressOffset.TryApply(d.DirectAddress, probeShift, type, plcType, out _, out var addressError))
                    offsetIssues.Add($"{label} @ {d.DirectAddress} 地址偏移不可用：{addressError}");
            }
        }

        if (missing.Count > 0)
        {
            Logger.Warn("保存校验：{Count} 个直接地址控件未选目标设备: {Items}", missing.Count, string.Join("; ", missing));
            Log($"[校验] {missing.Count} 个直接地址控件未选目标设备（运行时将兜底到首个设备/本机内存，可能与其它同地址控件的绑定 Key 不一致）：\n  {string.Join("\n  ", missing)}");
        }

        if (offsetIssues.Count > 0)
        {
            Logger.Warn("保存校验：{Count} 处地址偏移配置有问题: {Items}", offsetIssues.Count, string.Join("; ", offsetIssues));
            Log($"[校验] {offsetIssues.Count} 处地址偏移配置有问题（运行时将退回基地址或忽略偏移）：\n  {string.Join("\n  ", offsetIssues)}");
        }

        if (missing.Count > 0 || offsetIssues.Count > 0)
            StatusText = $"已保存，但有 {missing.Count} 个直接地址控件未选目标设备、{offsetIssues.Count} 处地址偏移配置问题（详见输出窗口）";
    }

    /// <summary>深度遍历画面控件（穿透分组容器 GroupContainerWidget.Children）。</summary>
    private static IEnumerable<Widget> EnumerateWidgetsDeep(IEnumerable<Widget> widgets)
    {
        foreach (var w in widgets)
        {
            if (w == null) continue;
            yield return w;
            if (w is GroupContainerWidget { Children.Count: > 0 } group)
            {
                foreach (var child in EnumerateWidgetsDeep(group.Children))
                    yield return child;
            }
        }
    }

    /// <summary>
    /// 从指定路径打开工程（.hproj 包，或含 project.json 的开发模式目录）。
    /// 格式不兼容时会**自己弹出诊断窗口**并返回 <see cref="ProjectOpenResult.FormatIncompatible"/>，
    /// 调用方不要再补一句"可能不是有效的 .hproj 工程包"——那会把真正的诊断盖掉。
    /// </summary>
    public async Task<ProjectOpenResult> OpenProjectFromPathAsync(string filePath)
    {
        // 目录同样合法：ProjectService.LoadAsync 支持开发模式目录，此前只判 File.Exists
        // 会让目录工程被静默忽略（表现为「点了没反应」，命令行打开尤其明显）
        if (string.IsNullOrEmpty(filePath)
            || (!System.IO.File.Exists(filePath) && !System.IO.Directory.Exists(filePath)))
            return ProjectOpenResult.PathNotFound;

        // 打开大工程（上万变量）时这条链路是同步跑在 UI 线程上的，某一步慢就会表现为
        // 「界面卡死、点了没反应」。分段打点落到日志，出问题时能直接看出是哪一段。
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lastMark = 0L;
        void Mark(string step)
        {
            var now = sw.ElapsedMilliseconds;
            Logger.Debug("[OpenProject] {Step} +{Delta}ms (total {Total}ms)", step, now - lastMark, now);
            lastMark = now;
        }

        ProjectLoadResult loadResult;
        try
        {
            loadResult = await _projectService.TryLoadAsync(filePath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 压缩包损坏/权限不足等"读都读不出来"的失败也走同一套诊断，
            // 避免只丢出一句"可能不是有效的 .hproj 工程包"
            var fallback = new ProjectFormatReport
            {
                ProjectPath = filePath,
                SchemaVersionExpected = _projectService.CurrentSchemaVersion,
            };
            fallback.Add(new ProjectFormatIssue
            {
                Code = ProjectFormatCodes.InvalidJson,
                Severity = IssueSeverity.Error,
                JsonPath = "$",
                FixKind = IssueFixKind.ManualReview,
                Message = "工程无法读取：" + ex.Message,
                Hint = "文件可能已损坏或被占用；请从备份恢复后重试",
            });
            LastFormatReport = fallback;
            Log($"工程无法读取: {ex.Message}");
            _formatErrorPresenter.Show(fallback, filePath);
            return ProjectOpenResult.FormatIncompatible;
        }

        Mark("LoadAsync");
        if (loadResult.Project == null)
        {
            var report = loadResult.Report ?? new ProjectFormatReport
            {
                ProjectPath = filePath,
                SchemaVersionExpected = _projectService.CurrentSchemaVersion,
            };
            LastFormatReport = report;
            Log($"工程格式不兼容，已拒绝打开: {filePath}");
            _formatErrorPresenter.Show(report, filePath);
            return ProjectOpenResult.FormatIncompatible;
        }

        var project = loadResult.Project;
        LastFormatReport = loadResult.Report;

        // 版本号只警告不拦截：结构兼容就连同警告一起打开，保存时自动升级版本号
        if (loadResult.Report is { WarningCount: > 0 })
            _formatErrorPresenter.ShowVersionWarning(loadResult.Report, filePath);

        CurrentProjectPath = filePath;
        Project = project;
        OnPropertyChanged(nameof(DeviceIds));
        OnPropertyChanged(nameof(ScreenDisplayItems));
        Mark("Project 赋值");
        RebuildTagNames();
        Mark("RebuildTagNames");
        _editingScreen = project.Screens.OrderBy(s => s.ScreenNumber).FirstOrDefault() ?? project.Screens.First();
        IsProjectLoaded = true;
        IsDirty = false;
        UpdateTitle();
        StatusText = $"已打开: {System.IO.Path.GetFileName(filePath)}";
        Mark("标题/状态");
        ProjectTree.LoadProject(Project);
        Mark("ProjectTree.LoadProject");
        BindingPanel.LoadTags(Project.TagGroups);
        Mark("BindingPanel.LoadTags");
        ScriptEditor.LoadFromProject(Project, ResolveProjectDirectory(filePath));
        Mark("ScriptEditor.LoadFromProject");
        AgentPanel.RefreshModelList();
        Mark("AgentPanel.RefreshModelList");
        // 放在 EditingScreen / 工程树就绪之后：PreviewLanguage 变化会触发 RefreshCanvas，
        // 提前调用会按上一个工程的画面重绘一次
        RefreshLanguageOptions();
        RefreshCanvas();
        Mark("RefreshCanvas");

        // 加入最近工程列表（顺带刷新「文件 → 最近打开方案」子菜单）
        await RecordRecentProjectAsync(filePath);
        Mark("RecentProject 写入");
        Log($"工程已打开: {filePath}");

        // 旧工程 @lang: 文案在加载时已迁移到显式 *Key 字段（只改内存，保存后才落盘）
        if (loadResult.MigratedTextKeys > 0)
        {
            StatusText = $"已打开: {System.IO.Path.GetFileName(filePath)}（迁移 {loadResult.MigratedTextKeys} 处 @lang: 文案）";
            Log($"已把 {loadResult.MigratedTextKeys} 处 @lang: 文案迁移为显式文本Key，保存工程后落盘");
        }

        // 就绪信号：自动化端点是在 OnStartup 里先于本方法启动的，连接信息文件早就存在，
        // 只靠「文件出现」无法区分「端点起来了」和「工程真的打开了」——CLI 的
        // `hmi studio --wait-ready` 就是在等这一句落盘。未启用自动化时 MarkReady 自己会跳过。
        Hmi.Automation.AutomationTokenFile.MarkReady(Hmi.Automation.AutomationRoles.Studio, filePath);

        return ProjectOpenResult.Opened;
    }

    /// <summary>由工程路径解析工程目录（兼容 .hproj 文件与工程文件夹两种形态），无路径时返回 null</summary>
    private static string? ResolveProjectDirectory(string? path)
        => Hmi.Automation.ProjectPathHelper.DirectoryOf(path);

    // ─── 控件操作 ───

    /// <summary>功能开发中、暂不可添加到画布的控件类型（优化完成后从数组移除对应项即可恢复）</summary>
    private static readonly Type[] DevWipTypes =
    {
        // 图表类：实时趋势（TrendChart）、历史趋势（HistoryChart）、饼图（PieChart）均已落地，不再拦截
        // 多媒体：音频播放（SoundPlayer）已落地，不再拦截；视频播放（VideoPlayer）待 F04 多路视频统一排期。
        // 浏览器（WebBrowser）已按决策整体移除：kiosk 场景安全暴露面大，看报表/仪表走内建化方向（F04/F06）。
        typeof(VideoPlayerWidget),
        // 系统（占位渲染）。用户登录（UserLogin）已落地：登录/登出按钮 + 当前用户显示，不再拦截
        typeof(RecipeCallWidget),
    };

    /// <summary>从工具箱添加控件到画布（交互路径：被拒时弹窗提示）</summary>
    public void AddWidget(WidgetSchema schema, double x, double y)
    {
        var widget = TryAddWidget(schema, x, y, out var error);
        if (widget == null && error != null) _dialogService.ShowWarning(error, "提示");
    }

    /// <summary>
    /// 创建控件并添加到当前画面。
    /// </summary>
    /// <remarks>
    /// 自动化（MCP）路径必须走这个重载，原因有两条：
    /// <list type="number">
    /// <item>不能弹窗——无人值守时没人点确认，工具调用会一直挂着；</item>
    /// <item>调用方需要拿到**真正的实例**。不得用「取 Widgets 末尾」来猜新建的控件：
    /// 控件类型被拒（见 <see cref="DevWipTypes"/>）时集合根本没变化，那一猜就会把属性写到
    /// 上一个控件身上（实测踩过：趋势图被拒后，它的几何被写进了前一个标签，工具还报成功）。</item>
    /// </list>
    /// </remarks>
    /// <returns>新建的控件；被拒绝时返回 null 并给出原因。</returns>
    public Widget? TryAddWidget(WidgetSchema schema, double x, double y, out string? error)
    {
        error = null;

        if (Project == null)
        {
            error = "Studio 当前没有打开工程";
            return null;
        }

        // 功能开发中的控件：拦截添加（交互路径由 AddWidget 负责弹窗）
        if (DevWipTypes.Contains(schema.WidgetType))
        {
            error = $"控件 {schema.DisplayName} 尚未实现（开发中），已拒绝添加";
            return null;
        }

        var widget = schema.DefaultFactory?.Invoke()
                     ?? (Widget)Activator.CreateInstance(schema.WidgetType)!;
        widget.X = x;
        widget.Y = y;
        widget.Name = schema.DisplayName + (CurrentScreen.Widgets.Count + 1);

        UndoRedo.Execute(new AddWidgetCommand(CurrentScreen, widget));

        ProjectTree.AddWidgetNode(CurrentScreen, widget);
        RefreshCanvas();
        SelectWidget(widget);
        Log($"添加 {schema.DisplayName} 于 ({x:F0}, {y:F0})");
        return widget;
    }

    /// <summary>选中控件（单选，替换当前选择）</summary>
    public void SelectWidget(Widget? widget)
    {
        SelectedWidgets.Clear();
        if (widget != null)
            SelectedWidgets.Add(widget);
        UpdatePropertyPanel();
    }

    /// <summary>切换控件选中状态（Ctrl+点击）</summary>
    public void ToggleSelect(Widget widget)
    {
        if (widget.Locked) return;
        if (SelectedWidgets.Contains(widget))
            SelectedWidgets.Remove(widget);
        else
            SelectedWidgets.Add(widget);
        UpdatePropertyPanel();
    }

    /// <summary>矩形框选——选中与矩形相交的所有未锁定控件</summary>
    public void SelectWidgetsInRect(Rect rect)
    {
        SelectedWidgets.Clear();
        for (int i = CurrentScreen.Widgets.Count - 1; i >= 0; i--)
        {
            var w = CurrentScreen.Widgets[i];
            if (w.Locked) continue;
            var wRect = new Rect(w.X, w.Y, w.Width, w.Height);
            if (wRect.IntersectsWith(rect))
                SelectedWidgets.Add(w);
        }
        UpdatePropertyPanel();
    }

    /// <summary>全选所有未锁定控件</summary>
    [RelayCommand]
    public void SelectAll()
    {
        SelectedWidgets.Clear();
        foreach (var w in CurrentScreen.Widgets)
        {
            if (!w.Locked)
                SelectedWidgets.Add(w);
        }
        UpdatePropertyPanel();
    }

    /// <summary>更新属性面板（多选时显示包围盒信息）</summary>
    private void UpdatePropertyPanel()
    {
        if (SelectedWidgets.Count == 1)
        {
            var widget = SelectedWidget;
            var schema = widget != null
                ? _widgetRegistry.GetSchema(widget)
                : null;
            PropertyPanel.SetWidget(widget, schema);
            BindingPanel.SetWidget(widget, schema);
        }
        else
        {
            PropertyPanel.SetWidget(null, null);
            BindingPanel.SetWidget(null, null);
        }
    }

    /// <summary>获取选中控件的包围盒</summary>
    public Rect GetSelectedBounds()
    {
        if (SelectedWidgets.Count == 0) return Rect.Empty;

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var w in SelectedWidgets)
        {
            if (w.X < minX) minX = w.X;
            if (w.Y < minY) minY = w.Y;
            if (w.X + w.Width > maxX) maxX = w.X + w.Width;
            if (w.Y + w.Height > maxY) maxY = w.Y + w.Height;
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>查找指定坐标的控件（从上层往下层找，旋转感知）</summary>
    public Widget? HitTest(double x, double y)
    {
        for (int i = CurrentScreen.Widgets.Count - 1; i >= 0; i--)
        {
            var w = CurrentScreen.Widgets[i];
            if (Math.Abs(w.Rotation) < 0.001)
            {
                // 无旋转：简单 AABB
                if (x >= w.X && x <= w.X + w.Width && y >= w.Y && y <= w.Y + w.Height)
                    return w;
            }
            else
            {
                // 有旋转：用旋转后的 AABB
                var (rx, ry, rw, rh) = SelectionAdorner.GetRotatedBounds(w.X, w.Y, w.Width, w.Height, w.Rotation);
                if (x >= rx && x <= rx + rw && y >= ry && y <= ry + rh)
                    return w;
            }
        }
        return null;
    }

    /// <summary>移动选中的控件</summary>
    public void MoveWidget(Widget widget, double oldX, double oldY, double newX, double newY)
    {
        UndoRedo.Execute(new MoveWidgetCommand(widget, oldX, oldY, newX, newY));
        if (CurrentScreen != null)
            ProjectTree.RefreshWidgetBounds(CurrentScreen);
    }

    /// <summary>批量移动所有选中控件</summary>
    public void BatchMoveWidgets(double deltaX, double deltaY)
    {
        if (SelectedWidgets.Count == 0) return;
        var commands = SelectedWidgets
            .Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, w.X + deltaX, w.Y + deltaY))
            .ToList();
        if (commands.Count > 0)
            UndoRedo.Execute(new GroupUndoCommand($"移动 {commands.Count} 个控件", commands.ToArray()));
    }

    /// <summary>删除选中的控件</summary>
    [RelayCommand]
    private void DeleteWidget()
    {
        if (SelectedWidgets.Count == 0) return;
        var toDelete = SelectedWidgets.ToList();
        var commands = toDelete
            .Select(w => (IUndoableCommand)new DeleteWidgetCommand(CurrentScreen, w))
            .ToArray();
        UndoRedo.Execute(new GroupUndoCommand($"删除 {toDelete.Count} 个控件", commands));
        foreach (var w in toDelete) ProjectTree.RemoveWidgetNode(CurrentScreen, w);
        SelectedWidgets.Clear();
        UpdatePropertyPanel();
        RefreshCanvas();
        Log($"删除 {toDelete.Count} 个控件");
    }

    // ─── 网格吸附 ───

    /// <summary>将值吸附到最近网格点</summary>
    public double SnapValue(double value)
    {
        if (!SnapToGrid || GridSize <= 0) return value;
        return Math.Round(value / GridSize) * GridSize;
    }

    /// <summary>切换网格吸附开关（画布右键菜单，文案为「开启网格吸附」/「关闭网格吸附」随状态切换）。</summary>
    [RelayCommand]
    private void ToggleSnapToGrid()
    {
        SnapToGrid = !SnapToGrid;
        Log($"网格吸附: {(SnapToGrid ? "开" : "关")}");
    }

    /// <summary>设置网格大小（画布右键菜单「网格大小」，参数形如 "5"/"10"/"20"/"50"）</summary>
    [RelayCommand]
    private void SetGridSize(string? value)
    {
        if (!double.TryParse(value, out var size)) return;
        GridSize = Math.Clamp(size, 1, 200);
        Log($"网格大小: {GridSize:F0}px");
    }

    // ─── 画布缩放 ───

    /// <summary>画布缩放下限（Ctrl+滚轮与右键菜单共用）。</summary>
    public const double MinZoom = 0.25;

    /// <summary>画布缩放上限（Ctrl+滚轮与右键菜单共用）。</summary>
    public const double MaxZoom = 4.0;

    /// <summary>右键菜单「放大/缩小」每次的缩放步长（Ctrl+滚轮一格为 5%，菜单点一次直接给 10%）。</summary>
    private const double ZoomStep = 0.10;

    /// <summary>放大画布（右键菜单「放大」，与 Ctrl+滚轮共用上下限）</summary>
    [RelayCommand]
    private void ZoomIn() => SetZoom(ZoomLevel + ZoomStep);

    /// <summary>缩小画布（右键菜单「缩小」）</summary>
    [RelayCommand]
    private void ZoomOut() => SetZoom(ZoomLevel - ZoomStep);

    /// <summary>重置缩放为 100%（右键菜单「重置缩放」，与 Ctrl+0 效果一致）</summary>
    [RelayCommand]
    private void ResetZoom() => SetZoom(1.0);

    private void SetZoom(double zoom)
    {
        var clamped = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(clamped - ZoomLevel) < 0.0001) return;
        ZoomLevel = clamped;
        Log($"缩放: {ZoomLevel:P0}");
    }

    /// <summary>复制选中控件到内存剪贴板</summary>
    [RelayCommand]
    public void CopyWidgets()
    {
        if (SelectedWidgets.Count == 0) return;
        _clipboard = SelectedWidgets.Select(w => w.DeepClone()).ToList();
        Log($"复制 {_clipboard.Count} 个控件到剪贴板");
    }

    /// <summary>从内存剪贴板粘贴控件（带偏移）</summary>
    [RelayCommand]
    public void PasteWidgets()
    {
        if (_clipboard == null || _clipboard.Count == 0) return;

        const double offset = 20;
        var newWidgets = new List<Widget>();
        var commands = new List<IUndoableCommand>();

        foreach (var clone in _clipboard.Select(w => w.DeepClone()))
        {
            clone.X += offset;
            clone.Y += offset;
            clone.Name = clone.Name + "_copy";
            commands.Add(new AddWidgetCommand(CurrentScreen, clone));
            newWidgets.Add(clone);
        }

        UndoRedo.Execute(new GroupUndoCommand($"粘贴 {newWidgets.Count} 个控件", commands.ToArray()));

        foreach (var w in newWidgets) ProjectTree.AddWidgetNode(CurrentScreen, w);
        SelectedWidgets.Clear();
        foreach (var w in newWidgets)
            SelectedWidgets.Add(w);
        UpdatePropertyPanel();
        RefreshCanvas();
        Log($"粘贴 {newWidgets.Count} 个控件");
    }

    // ─── 对齐与分布命令 ───

    [RelayCommand] public void AlignLeft()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].X;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, target, w.Y)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("左对齐", commands)); RefreshCanvas(); Log("左对齐"); }
    }

    [RelayCommand] public void AlignRight()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].X + SelectedWidgets[0].Width;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, target - w.Width, w.Y)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("右对齐", commands)); RefreshCanvas(); Log("右对齐"); }
    }

    [RelayCommand] public void AlignTop()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].Y;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, w.X, target)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("上对齐", commands)); RefreshCanvas(); Log("上对齐"); }
    }

    [RelayCommand] public void AlignBottom()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].Y + SelectedWidgets[0].Height;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, w.X, target - w.Height)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("下对齐", commands)); RefreshCanvas(); Log("下对齐"); }
    }

    [RelayCommand] public void AlignCenterH()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].X + SelectedWidgets[0].Width / 2;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, target - w.Width / 2, w.Y)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("水平居中", commands)); RefreshCanvas(); Log("水平居中"); }
    }

    [RelayCommand] public void AlignCenterV()
    {
        if (SelectedWidgets.Count < 2) return;
        var target = SelectedWidgets[0].Y + SelectedWidgets[0].Height / 2;
        var commands = SelectedWidgets.Skip(1).Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new MoveWidgetCommand(w, w.X, w.Y, w.X, target - w.Height / 2)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("垂直居中", commands)); RefreshCanvas(); Log("垂直居中"); }
    }

    [RelayCommand] public void DistributeH()
    {
        if (SelectedWidgets.Count < 3) return;
        var sorted = SelectedWidgets.OrderBy(w => w.X).ToList();
        double start = sorted[0].X;
        double end = sorted[^1].X;
        double spacing = (end - start) / (sorted.Count - 1);
        var commands = new List<IUndoableCommand>();
        for (int i = 1; i < sorted.Count - 1; i++)
        {
            var w = sorted[i];
            double newX = start + spacing * i;
            commands.Add(new MoveWidgetCommand(w, w.X, w.Y, newX, w.Y));
        }
        if (commands.Count > 0)
        { UndoRedo.Execute(new GroupUndoCommand("水平分布", commands.ToArray())); RefreshCanvas(); Log("水平分布"); }
    }

    [RelayCommand] public void DistributeV()
    {
        if (SelectedWidgets.Count < 3) return;
        var sorted = SelectedWidgets.OrderBy(w => w.Y).ToList();
        double start = sorted[0].Y;
        double end = sorted[^1].Y;
        double spacing = (end - start) / (sorted.Count - 1);
        var commands = new List<IUndoableCommand>();
        for (int i = 1; i < sorted.Count - 1; i++)
        {
            var w = sorted[i];
            double newY = start + spacing * i;
            commands.Add(new MoveWidgetCommand(w, w.X, w.Y, w.X, newY));
        }
        if (commands.Count > 0)
        { UndoRedo.Execute(new GroupUndoCommand("垂直分布", commands.ToArray())); RefreshCanvas(); Log("垂直分布"); }
    }

    // ─── 层级管理 ───

    [RelayCommand] public void BringToFront()
    {
        if (SelectedWidgets.Count == 0) return;
        int maxZ = CurrentScreen.Widgets.Any() ? CurrentScreen.Widgets.Max(w => w.ZIndex) : 0;
        var commands = SelectedWidgets.Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new ZIndexChangeCommand(w, w.ZIndex, ++maxZ)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("置顶", commands)); RefreshCanvas(); Log("置顶"); }
    }

    [RelayCommand] public void SendToBack()
    {
        if (SelectedWidgets.Count == 0) return;
        int minZ = CurrentScreen.Widgets.Any() ? CurrentScreen.Widgets.Min(w => w.ZIndex) : 0;
        var commands = SelectedWidgets.Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new ZIndexChangeCommand(w, w.ZIndex, --minZ)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("置底", commands)); RefreshCanvas(); Log("置底"); }
    }

    [RelayCommand] public void BringForward()
    {
        if (SelectedWidgets.Count == 0) return;
        var commands = SelectedWidgets.Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new ZIndexChangeCommand(w, w.ZIndex, w.ZIndex + 1)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("上移一层", commands)); RefreshCanvas(); Log("上移一层"); }
    }

    [RelayCommand] public void SendBackward()
    {
        if (SelectedWidgets.Count == 0) return;
        var commands = SelectedWidgets.Where(w => !w.Locked)
            .Select(w => (IUndoableCommand)new ZIndexChangeCommand(w, w.ZIndex, w.ZIndex - 1)).ToArray();
        if (commands.Length > 0)
        { UndoRedo.Execute(new GroupUndoCommand("下移一层", commands)); RefreshCanvas(); Log("下移一层"); }
    }

    // ─── 锁定/解锁 ───

    [RelayCommand] public void LockSelected()
    {
        foreach (var w in SelectedWidgets) w.Locked = true;
        MarkDirty();
        Log($"锁定 {SelectedWidgets.Count} 个控件");
    }

    [RelayCommand] public void UnlockSelected()
    {
        foreach (var w in SelectedWidgets) w.Locked = false;
        MarkDirty();
        Log($"解锁 {SelectedWidgets.Count} 个控件");
    }

    /// <summary>请求刷新画布（由 View 层监听处理）</summary>
    public void RefreshCanvas()
    {
        CanvasRefreshRequested?.Invoke();
    }

    /// <summary>根据 CLR 类型查找 WidgetSchema</summary>
    public WidgetSchema? GetSchemaByType(Type widgetType)
    {
        return _widgetRegistry.GetSchema(widgetType);
    }

    /// <summary>根据类型全名查找 WidgetSchema（用于拖拽，支持跨程序集查找）</summary>
    public WidgetSchema? FindSchemaByFullName(string typeFullName)
    {
        return _widgetRegistry.GetSchemaByFullName(typeFullName);
    }

    // ─── 撤销/重做 ───

    [RelayCommand]
    private void Undo()
    {
        if (UndoRedo.Undo())
        {
            PruneStaleSelection();
            RefreshCanvas();
            PropertyPanel.RefreshCounter++;
            ProjectTree.SyncScreenWidgets(CurrentScreen);
            Log("撤销");
        }
    }

    [RelayCommand]
    private void Redo()
    {
        if (UndoRedo.Redo())
        {
            PruneStaleSelection();
            RefreshCanvas();
            PropertyPanel.RefreshCounter++;
            ProjectTree.SyncScreenWidgets(CurrentScreen);
            Log("重做");
        }
    }

    /// <summary>
    /// 剔除已经不在当前画面上的选中项。
    /// </summary>
    /// <remarks>
    /// 撤销/重做可能把控件从画面上移除（撤销"新增控件"时尤其常见），而
    /// <see cref="SelectedWidgets"/> 持有的是控件实例引用、不会自动失效。不清理就会出现
    /// "幽灵选中"：属性面板仍显示一个已经不存在的控件，后续按该 Id 调用的自动化操作
    /// 也会命中无效对象。
    /// </remarks>
    private void PruneStaleSelection()
    {
        if (SelectedWidgets.Count == 0 || CurrentScreen == null) return;

        var stale = SelectedWidgets
            .Where(w => Hmi.Automation.WidgetFinder.FindById(CurrentScreen, w.Id) == null)
            .ToList();

        if (stale.Count == 0) return;

        foreach (var widget in stale) SelectedWidgets.Remove(widget);
        UpdatePropertyPanel();
        Log($"清理 {stale.Count} 个无效选中项");
    }

    // ─── 对话框（管理界面） ───

    [RelayCommand]
    private void OpenTagTable()
    {
        if (Project == null) return;
        var result = _studioDialogService.ShowVariablesDialog(
            Project.TagGroups, Project.Devices, Project.Runtime.AddressMergeGap);
        if (result != null)
        {
            Project.TagGroups.Clear();
            Project.TagGroups.AddRange(result);
            BindingPanel.LoadTags(Project.TagGroups);
            ProjectTree.LoadProject(Project);
            MarkDirty();
            RebuildTagNames();
            Log($"变量表已更新 ({Project.AllTags.Count()} 个变量, {Project.TagGroups.Count} 个分组)");
            LogScanBudget();
        }
    }

    /// <summary>
    /// 变量表变更后输出扫描负载摘要（配置期提示，不改变运行时行为）。
    /// 估算复用运行时的地址合并逻辑与协议上限，避免"估算一套、运行一套"。
    /// </summary>
    private void LogScanBudget()
    {
        if (Project == null) return;

        var report = ScanBudgetAdvisor.ForProject(Project);
        if (report.Items.Count == 0)
            return;

        Log("扫描负载：" + report.ToSummaryText().Replace(Environment.NewLine, " ｜ "));
        foreach (var item in report.OverBudgetItems)
            Log($"⚠ {item.DeviceId} [{item.Scan}]：{item.Suggestions[0]}");
    }

    [RelayCommand]
    private void OpenDeviceConfig()
    {
        if (Project == null) return;
        var result = _studioDialogService.ShowDeviceDialog(Project.Devices);
        if (result != null)
        {
            Project.Devices.Clear();
            Project.Devices.AddRange(result);
            ProjectTree.LoadProject(Project);
            OnPropertyChanged(nameof(DeviceIds));
            MarkDirty();
            Log($"设备配置已更新 ({Project.Devices.Count} 个设备)");
        }
    }

    [RelayCommand]
    private void OpenScreenManager()
    {
        if (Project == null) return;

        var result = _studioDialogService.ShowScreensDialog(
            Project.Screens, Project.StartScreenId, Project.BaseResolution);
        if (result == null) return;

        Project.Screens.Clear();
        Project.Screens.AddRange(result.Screens);
        if (result.StartScreenId != null)
            Project.StartScreenId = result.StartScreenId;

        // 分层引用（底层/上层）是改在 Screen 对象上的：改完必须重绘画布，
        // 否则设计预览里看不到新加的底层画面、或还留着已撤销的旧引用。
        ProjectTree.LoadProject(Project);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        RefreshCanvas();
        MarkDirty();
        Log($"画面管理已更新 ({Project.Screens.Count} 个画面)");
    }

    /// <summary>打开脚本编辑弹窗（公开方法，由菜单/工程树调用）</summary>
    public void OpenScriptEditor(ScriptDef? selectScript = null)
    {
        if (Project == null) return;

        ScriptEditor.SaveToProject(); // 同步底部面板编辑状态到 Project.Scripts

        var tagNames = Project.AllTags.Select(t => t.FullName).ToList();
        var result = _studioDialogService.ShowScriptDialog(
            Project.Scripts, tagNames, selectScript?.Id);

        if (result != null)
        {
            Project.Scripts = result;
            ScriptEditor.LoadFromProject(Project, ResolveProjectDirectory(CurrentProjectPath)); // 同步底部面板
            ProjectTree.LoadProject(Project);      // 刷新树节点计数
            MarkDirty();
            Log($"脚本编辑已保存 ({Project.Scripts.Count} 个脚本)");
        }
    }

    [RelayCommand]
    private void OpenRecipeManager()
    {
        if (Project == null) return;
        var tagNames = Project.AllTags.Select(t => t.FullName);
        var result = _studioDialogService.ShowRecipeDialog(Project.Recipes, tagNames);
        if (result != null)
        {
            Project.Recipes.Clear();
            Project.Recipes.AddRange(result);
            ProjectTree.LoadProject(Project);
            MarkDirty();
            Log($"配方管理已更新 ({Project.Recipes.Count} 个配方组)");
        }
    }

    [RelayCommand]
    private void OpenSystemSettings()
    {
        var (runtime, projectName) = _studioDialogService.ShowSystemSettingsDialog(
            Project?.Runtime, Project?.Name, Project?.Runtime?.AgentSettings, Project?.Screens);

        if (runtime != null && Project != null)
        {
            // 更新运行时设置
            Project.Runtime = runtime;

            // 更新工程名称（如果用户修改了）
            if (!string.IsNullOrEmpty(projectName) && projectName != Project.Name)
            {
                Project.Name = projectName;
                OnPropertyChanged(nameof(Project));
            }

            UpdateTitle();
            MarkDirty();
            Log("系统设置已更新");
        }
    }

    [RelayCommand]
    private void OpenUserManager()
    {
        if (Project == null) return;
        var result = _studioDialogService.ShowUserDialog(Project.Users, Project.Runtime.SessionTimeoutMinutes);
        if (result != null)
        {
            Project.Users.Clear();
            Project.Users.AddRange(result.Users);
            Project.Runtime.SessionTimeoutMinutes = result.SessionTimeoutMinutes;
            MarkDirty();
            Log($"用户管理已更新 ({result.Users.Count} 个账号，闲置自动登出 {(result.SessionTimeoutMinutes > 0 ? $"{result.SessionTimeoutMinutes} 分钟" : "已禁用")})");
        }
    }

    [RelayCommand]
    private void OpenModbusProSettings()
    {
        if (Project == null) return;
        var result = _studioDialogService.ShowModbusProSettingsDialog(Project.Runtime.ModbusPro);
        if (result != null)
        {
            Project.Runtime.ModbusPro = result;
            MarkDirty();
            Log("MODBUS Pro 设置已更新");
        }
    }

    [RelayCommand]
    private void OpenSolutionList()
    {
        _studioDialogService.ShowSolutionList(_recentProjectRepository, this);
    }

    // ─── 最近打开方案（「文件」下拉里的二级子菜单） ───

    /// <summary>当前工程一变，「最近打开方案」里那条的勾要跟着挪。</summary>
    partial void OnCurrentProjectPathChanged(string? value) => RebuildRecentMenu();

    /// <summary>读盘 → 更新快照 → 重建菜单。启动、写入、清除后各调一次。</summary>
    private async Task RefreshRecentProjectsAsync()
    {
        try
        {
            _recentSnapshot = await _recentProjectRepository.LoadAsync();
        }
        catch (Exception ex)
        {
            // 最近列表只是便捷入口，读不出来不能拖垮启动
            Logger.Warn(ex, "读取最近工程列表失败");
            _recentSnapshot = new List<RecentProjectInfo>();
        }

        RebuildRecentMenu();
    }

    /// <summary>按当前快照重建菜单集合（≤10 条，整体重建最省心，不会残留已删除的项）。</summary>
    private void RebuildRecentMenu()
    {
        var items = RecentProjectMenuBuilder.Build(_recentSnapshot, CurrentProjectPath);

        RecentProjects.Clear();
        foreach (var item in items)
            RecentProjects.Add(item);

        OnPropertyChanged(nameof(HasRecentProjects));
    }

    /// <summary>
    /// 记一次"打开/保存到某路径"，并把子菜单刷到最新。
    /// 所有写最近记录的地方都走这里：散着写容易漏刷新，菜单和磁盘就对不上了。
    /// </summary>
    private async Task RecordRecentProjectAsync(string path)
    {
        try
        {
            await _recentProjectRepository.AddOrUpdateAsync(path, System.IO.Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception ex)
        {
            // 记录失败不该影响保存/打开本身
            Logger.Warn(ex, "写入最近工程记录失败: {Path}", path);
        }

        await RefreshRecentProjectsAsync();
    }

    /// <summary>摘掉一条失效记录（工程被删/改名）。</summary>
    private async Task RemoveRecentProjectAsync(string path)
    {
        try
        {
            await _recentProjectRepository.RemoveAsync(path);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "移除最近工程记录失败: {Path}", path);
        }

        await RefreshRecentProjectsAsync();
    }

    /// <summary>
    /// 打开最近列表里的一条。
    /// 参数必须是 <see cref="string"/> 路径：Menu 会在展开时按参数类型算 CanExecute，
    /// 换成记录对象会直接抛强转异常（VM8 那边真机崩过）。
    /// </summary>
    [RelayCommand]
    private async Task OpenRecentProject(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            // 记录可能是很久以前留下的：文件被删/移动后给明确提示，并顺手摘掉这条死记录
            if (!System.IO.File.Exists(path) && !System.IO.Directory.Exists(path))
            {
                await RemoveRecentProjectAsync(path);
                _dialogService.ShowWarning($"工程已不存在，已从最近列表移除:\n{path}", "打开工程失败");
                return;
            }

            var result = await OpenProjectFromPathAsync(path);
            if (result == ProjectOpenResult.PathNotFound)
            {
                await RemoveRecentProjectAsync(path);
                _dialogService.ShowWarning($"工程路径不存在:\n{path}", "打开工程失败");
            }
            // FormatIncompatible 已在 OpenProjectFromPathAsync 内部弹过带诊断的窗口，这里不再补提示
        }
        catch (Exception ex)
        {
            Log($"打开最近工程失败: {ex.Message}");
            Logger.Error(ex, "打开最近工程失败: {Path}", path);
            _dialogService.ShowError($"打开工程失败:\n{ex.Message}", "错误");
        }
    }

    /// <summary>清空最近记录（连带把磁盘上的 recent.json 一起清掉）。</summary>
    [RelayCommand]
    private async Task ClearRecentProjects()
    {
        try
        {
            await _recentProjectRepository.SaveAsync(new List<RecentProjectInfo>());
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "清空最近工程记录失败");
        }

        _recentSnapshot = new List<RecentProjectInfo>();
        RebuildRecentMenu();
        Log("最近打开记录已清除");
        StatusText = "最近打开记录已清除";
    }

    [RelayCommand]
    private void OpenSimScene()
    {
        if (Project == null) return;

        // 从工程变量名列表生成初始条目（FullName）
        var tagNames = Project.AllTags.Select(t => t.FullName);

        var scene = _studioDialogService.ShowSimSceneDialog(tagNames);
        if (scene != null)
        {
            // 保存场景文件到工程目录
            var sceneDir = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(
                    System.IO.Path.GetFullPath(".")) ?? ".",
                "Scenes");
            System.IO.Directory.CreateDirectory(sceneDir);
            var filePath = System.IO.Path.Combine(sceneDir, $"{scene.Name}.simscene");
            SimSceneManager.Save(filePath, scene);

            ProjectTree.LoadProject(Project);
            MarkDirty();
            Log($"模拟场景已保存: {filePath} ({scene.Entries.Count} 变量, {scene.Links.Count} 联动)");
        }
    }

    /// <summary>
    /// 扫描画面字面量，批量生成显式词条 Key（只填空 Key；原文写入默认语言）。
    /// 生成后仍需在翻译管理里补其它语言的译文，切换语言才会看到变化。
    /// </summary>
    [RelayCommand]
    private void GenerateLanguageKeys()
    {
        if (Project == null) return;

        var preview = GenerateLanguageKeysForAutomation(dryRun: true);
        if (preview.Total == 0)
        {
            _dialogService.ShowInfo(
                "没有发现可以生成词条的文本（Key 已配置、文本为空或已使用 @lang: 前缀）。",
                "扫描文本生成词条");
            return;
        }

        if (!_dialogService.ShowQuestion(preview.Summary, "扫描文本生成词条")) return;

        try
        {
            GenerateLanguageKeysForAutomation(dryRun: false);
        }
        catch (InvalidOperationException ex)
        {
            // 默认语言词条表损坏时生成器会中止写入，避免把用户可手工修复的 JSON 覆盖成空表
            _dialogService.ShowError(ex.Message, "扫描文本生成词条");
        }
    }

    internal sealed record LanguageKeyPreview(
        string Screen, string Widget, string Property, string Key, string Text);

    internal sealed record LanguageKeyGenerationResult(
        int Total, int Written, string Language, bool DryRun,
        string Summary, IReadOnlyList<LanguageKeyPreview> Sample);

    internal LanguageKeyGenerationResult GenerateLanguageKeysForAutomation(bool dryRun)
    {
        if (Project == null) throw new InvalidOperationException("当前没有打开工程");

        var plan = WidgetTextKeyGenerator.Scan(Project);
        var language = string.IsNullOrWhiteSpace(Project.DefaultLanguage) ? "zh" : Project.DefaultLanguage;
        var summary = WidgetTextKeyGenerator.BuildSummary(plan, language);
        var sample = plan.Entries.Take(20)
            .Select(e => new LanguageKeyPreview(e.ScreenName, e.WidgetName, e.PropertyName, e.Key, e.Text))
            .ToList();

        if (dryRun || plan.Total == 0)
            return new(plan.Total, 0, language, dryRun, summary, sample);

        var written = ApplyLanguageKeys(plan);
        return new(plan.Total, written, language, false, summary, sample);
    }

    /// <summary>批量生成词条的写入口（菜单命令与 MCP 共用）。</summary>
    private int ApplyLanguageKeys(WidgetTextKeyPlan plan)
    {
        var count = WidgetTextKeyGenerator.Apply(Project!, plan);
        InvalidateDesignLanguage();
        RefreshLanguageOptions();
        UpdatePropertyPanel();
        MarkDirty();
        RefreshCanvas();
        Log($"已生成 {count} 个词条 Key（原文写入 {Project!.DefaultLanguage}，其它语言建空词条待翻译）");
        return count;
    }

    [RelayCommand]
    private void OpenTranslationManager()
    {
        if (Project == null) return;

        // 若工程尚无语言数据，提供默认中文模板
        if (Project.Languages == null || Project.Languages.Count == 0)
        {
            Project.Languages = new Dictionary<string, string>
            {
                ["zh"] = "{}",
                ["en"] = "{}"
            };
        }

        var result = _studioDialogService.ShowTranslationDialog(Project.Languages, Project.DefaultLanguage);
        if (result != null)
        {
            Project.Languages.Clear();
            foreach (var (lang, json) in result.Languages)
                Project.Languages[lang] = json;

            if (!string.IsNullOrWhiteSpace(result.DefaultLanguage))
                Project.DefaultLanguage = result.DefaultLanguage;

            // 翻译确定后强制重新取词条：等长改写（无报警 → 设备正常）靠"条数+总长度"签名识别不到，
            // 不显式作废就仍是旧文案（TODO §6.3）
            InvalidateDesignLanguage();
            RefreshLanguageOptions();
            ProjectTree.LoadProject(Project);
            MarkDirty();
            RefreshCanvas();
            Log($"翻译管理已更新 ({Project.Languages.Count} 个语言，默认 {Project.DefaultLanguage})");
        }
    }

    [RelayCommand]
    private void OpenAlarmEditor()
    {
        if (Project == null) return;
        var result = _studioDialogService.ShowAlarmDialog(Project.AlarmGroups, Project.Devices);
        if (result != null)
        {
            Project.AlarmGroups.Clear();
            Project.AlarmGroups.AddRange(result);
            ProjectTree.LoadProject(Project);
            MarkDirty();
            Log($"报警定义已更新 ({Project.AllAlarms.Count()} 条)");
        }
    }

    // ─── M4 Excel 导入导出 + 工程检查 + 帮助 ───

    [RelayCommand]
    private void ImportTags()
    {
        if (Project == null) return;
        var filePath = _fileDialogService.ShowOpenFileDialog(
            "CSV File|*.csv|All Files|*.*", "导入变量表");
        if (filePath != null)
        {
            try
            {
                var content = System.IO.File.ReadAllText(filePath);
                var importedGroups = ExcelExportService.ImportTagsFromCsv(content);
                // 合并导入的分组：同名分组合并，新分组追加
                foreach (var importedGroup in importedGroups)
                {
                    var existing = Project.TagGroups.FirstOrDefault(g => g.Name == importedGroup.Name);
                    if (existing != null)
                        existing.Tags.AddRange(importedGroup.Tags);
                    else
                        Project.TagGroups.Add(importedGroup);
                }
                ProjectTree.LoadProject(Project);
                BindingPanel.LoadTags(Project.TagGroups);
                MarkDirty();
                RebuildTagNames();
                Log($"变量导入完成: {importedGroups.Sum(g => g.Tags.Count)} 个变量, {importedGroups.Count} 个分组");
            }
            catch (System.Exception ex)
            {
                Log($"导入失败: {ex.Message}");
            }
        }
    }

    [RelayCommand]
    private void ExportTags()
    {
        if (Project == null) return;
        var filePath = _fileDialogService.ShowSaveFileDialog(
            "CSV File|*.csv|All Files|*.*",
            "导出变量表",
            $"Tags_{Project.Name}_{System.DateTime.Now:yyyyMMdd}.csv",
            ".csv");
        if (filePath != null)
        {
            try
            {
                ExcelExportService.SaveTagsToCsv(Project.TagGroups, System.IO.Path.GetDirectoryName(filePath)!);
                Log($"变量导出完成: {Project.AllTags.Count()} 个变量, {Project.TagGroups.Count} 个分组");
            }
            catch (System.Exception ex)
            {
                Log($"导出失败: {ex.Message}");
            }
        }
    }

    [RelayCommand]
    private void CheckProject()
    {
        if (Project == null) return;
        var report = ProjectChecker.Check(Project);
        _studioDialogService.ShowCheckReportDialog(report);
        Log($"工程检查完成: {report.ErrorCount} 错误, {report.WarningCount} 警告");
    }

    [RelayCommand]
    private void OpenHelp()
    {
        _studioDialogService.ShowHelpWindow();
    }

    [RelayCommand]
    private void CheckUpdate()
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        var msg = $"当前版本: v{version?.ToString() ?? "1.0.0"}\n" +
                  $"运行时: .NET {Environment.Version}\n" +
                  $"构建: {System.IO.File.GetLastWriteTime(Environment.ProcessPath!):yyyy-MM-dd HH:mm}\n\n" +
                  "已是最新版本。";
        _dialogService.ShowInfo(msg, "检查更新");
    }

    [RelayCommand]
    private void OpenAbout()
    {
        var msg = $"HMI Studio\n\n" +
                  $"版本: v{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0"}\n" +
                  $"技术栈: .NET 8.0 + WPF + Prism\n" +
                  $"© 2024-2026 SHTC";
        _dialogService.ShowInfo(msg, "关于");
    }

    [RelayCommand]
    private async Task TestRun()
    {
        try
        {
            // 1) 前置检查：是否已加载工程
            if (Project == null)
            {
                _dialogService.ShowWarning("请先新建或打开工程", "测试运行");
                return;
            }

            // 2) 未保存 → 弹出 SaveAs
            if (string.IsNullOrEmpty(CurrentProjectPath))
            {
                await SaveProjectAs();
                if (string.IsNullOrEmpty(CurrentProjectPath))
                    return; // 用户取消
            }

            // 3) 保存工程
            await _projectService.SaveAsync(Project, CurrentProjectPath);
            Log($"工程已保存: {CurrentProjectPath}");
            OnSaved();

            // 4) 查找 Runtime.exe（已在 csproj 中配置输出到 Studio 同目录）
            var studioDir = _processService.GetAppDirectory();
            if (string.IsNullOrEmpty(studioDir))
            {
                _dialogService.ShowError("无法获取 Studio 所在目录", "测试运行");
                return;
            }

            var runtimePath = Path.Combine(studioDir, "Hmi.Runtime.exe");
            if (!File.Exists(runtimePath))
            {
                _dialogService.ShowError(
                    $"未找到 Runtime 可执行文件:\n{runtimePath}\n\n请先编译 Hmi.Runtime 项目",
                    "测试运行");
                return;
            }

            // 5) 检测 Runtime 是否已在运行
            if (_processService.IsProcessRunning("Hmi.Runtime"))
            {
                var result = _dialogService.ShowQuestion(
                    "HMI Runtime 已在运行中，是否关闭已有实例并重新启动？\n\n" +
                    "选择「是」将关闭已有 Runtime 并启动新实例\n选择「否」将取消操作",
                    "测试运行");
                if (!result)
                    return;
                _processService.KillProcess("Hmi.Runtime");
            }

            // 6) 启动 Runtime
            _processService.Start(runtimePath, $"\"{CurrentProjectPath}\"");

            Log($"测试运行已启动: {CurrentProjectPath}");
        }
        catch (Exception ex)
        {
            Log($"测试运行失败: {ex.Message}");
            Logger.Error(ex, "测试运行失败");
            _dialogService.ShowError($"测试运行失败:\n{ex.Message}", "错误");
        }
    }

    // ─── 工程树右键菜单命令 ───

    [RelayCommand]
    private void AddNewScreen()
    {
        if (Project == null) return;
        var maxNum = Project.Screens.Any() ? Project.Screens.Max(s => s.ScreenNumber) : 0;
        var newScreen = new Screen
        {
            Name = $"Window{maxNum + 1}",
            ScreenNumber = maxNum + 1,
            Width = Project.BaseResolution.Width,
            Height = Project.BaseResolution.Height
        };
        Project.Screens.Add(newScreen);
        ProjectTree.AddScreenNode(newScreen);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        EditingScreen = newScreen;
        MarkDirty();
        Log($"新建窗口: {newScreen.Name} (编号 {newScreen.ScreenNumber})");
    }

    /// <summary>生成一张与系统小键盘同布局的 300×358 自定义数字键盘画面。</summary>
    [RelayCommand]
    private void CreateStandardKeypad()
    {
        if (Project == null) return;

        var maxNum = Project.Screens.Any() ? Project.Screens.Max(s => s.ScreenNumber) : 0;
        var screen = StandardKeypadTemplate.CreateScreen();
        var baseName = screen.Name;
        var suffix = 2;
        while (Project.Screens.Any(s => string.Equals(s.Name, screen.Name, StringComparison.Ordinal)))
            screen.Name = $"{baseName}{suffix++}";
        screen.ScreenNumber = maxNum + 1;

        Project.Screens.Add(screen);
        ProjectTree.AddScreenNode(screen);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        EditingScreen = screen;
        MarkDirty();
        Log($"新建标准数字键盘画面: {screen.Name} (编号 {screen.ScreenNumber})");
    }

    [RelayCommand]
    private void DuplicateScreen()
    {
        if (Project == null) return;
        if (ProjectTree.SelectedNode?.Tag is not Screen source) return;

        // 深拷贝画面：新 Id + 新编号，控件用 DeepClone 深拷贝（含所有配置与绑定）
        var maxNum = Project.Screens.Any() ? Project.Screens.Max(s => s.ScreenNumber) : 0;
        var clone = new Screen
        {
            Id = Guid.NewGuid().ToString(),
            Name = $"{source.Name}_copy",
            ScreenNumber = maxNum + 1,
            Width = source.Width,
            Height = source.Height,
            BackgroundColor = source.BackgroundColor,
            MinSecurityLevel = source.MinSecurityLevel,
            Transition = source.Transition,
            TransitionMs = source.TransitionMs,
            ShowOverlay = source.ShowOverlay,
            OverlayColor = source.OverlayColor,
            // 重叠窗口引用不复制（新画面默认不引用任何窗口）
            BottomScreenId = null,
            MiddleScreenId = null,
            TopScreenId = null,
            Widgets = source.Widgets.Select(w => w.DeepClone()).ToList()
        };

        Project.Screens.Add(clone);
        ProjectTree.AddScreenNode(clone);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        EditingScreen = clone;
        MarkDirty();
        Log($"复制窗口: {source.Name} → {clone.Name} (编号 {clone.ScreenNumber})");
    }

    [RelayCommand]
    private void OpenScreenProperty()
    {
        if (ProjectTree.SelectedNode?.Tag is not Screen screen) return;
        if (_studioDialogService.ShowScreenPropertyDialog(screen, Project!.Screens))
        {
            ProjectTree.LoadProject(Project);
            OnPropertyChanged(nameof(ScreenDisplayItems));
            RefreshCanvas();
            MarkDirty();
            Log($"窗口属性已更新: {screen.Name}");
        }
    }

    [RelayCommand]
    private void DeleteCurrentScreen()
    {
        if (ProjectTree.SelectedNode?.Tag is not Screen screen || Project == null) return;
        if (Project.Screens.Count <= 1)
        {
            _dialogService.ShowWarning("至少保留一个窗口", "提示");
            return;
        }
        // 检查其他窗口的引用
        var refScreens = Project.Screens
            .Where(s => s.Id != screen.Id &&
                        (s.BottomScreenId == screen.Id || s.MiddleScreenId == screen.Id || s.TopScreenId == screen.Id))
            .ToList();
        if (refScreens.Count > 0)
        {
            var nms = string.Join("、", refScreens.Select(s => s.Name));
            if (!_dialogService.ShowQuestion(
                $"窗口「{screen.Name}」正被 {refScreens.Count} 个窗口引用：\n{nms}\n\n确认删除？",
                "删除确认"))
                return;
            foreach (var rs in refScreens)
            {
                if (rs.BottomScreenId == screen.Id) rs.BottomScreenId = null;
                if (rs.MiddleScreenId == screen.Id) rs.MiddleScreenId = null;
                if (rs.TopScreenId == screen.Id) rs.TopScreenId = null;
            }
        }
        Project.Screens.Remove(screen);
        ProjectTree.RemoveScreenNode(screen);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        EditingScreen = Project.Screens.First();
        MarkDirty();
        Log($"已删除窗口: {screen.Name}");
    }

    [RelayCommand]
    private void SetStartScreen(Screen screen)
    {
        if (Project == null) return;
        Project.StartScreenId = screen.Id;
        MarkDirty();
        Log($"已将「{screen.Name}」设为起始画面");
    }

    // ─── 设备：新建/复制/删除 ───

    [RelayCommand]
    private void AddDevice()
    {
        if (Project == null) return;
        var dev = new DeviceConfig
        {
            Id = GenerateDeviceId(),
            Name = $"Device{Project.Devices.Count + 1}",
            PlcType = PlcType.ModbusTcp,
            Host = "127.0.0.1",
            Port = 502,
            TimeoutMs = 3000
        };
        Project.Devices.Add(dev);
        ProjectTree.AddDeviceNode(dev);
        OnPropertyChanged(nameof(DeviceIds));
        MarkDirty();
        Log($"新建设备: {dev.Id} ({dev.PlcType})");
    }

    [RelayCommand]
    private void DuplicateDevice()
    {
        if (ProjectTree.SelectedNode?.Tag is not DeviceConfig source || Project == null) return;
        var clone = CloneDevice(source, GenerateDeviceId(), $"{source.Name}_copy");
        Project.Devices.Add(clone);
        ProjectTree.AddDeviceNode(clone);
        OnPropertyChanged(nameof(DeviceIds));
        MarkDirty();
        Log($"复制设备: {source.Name} → {clone.Name} ({clone.Id})");
    }

    [RelayCommand]
    private void DeleteDevice()
    {
        if (ProjectTree.SelectedNode?.Tag is not DeviceConfig dev || Project == null) return;

        // 引用检查：变量/直接地址绑定/报警直接地址是否引用该设备 Id
        var tagRefs = Project.AllTags.Count(t => t.DeviceId == dev.Id);
        var alarmRefs = Project.AllAlarms.Count(a => a.DirectDeviceId == dev.Id);
        var widgetRefs = Project.Screens
            .Sum(s => s.Widgets.Count(w => w is IHasDataBinding b && b.DirectDeviceId == dev.Id));
        int totalRefs = tagRefs + alarmRefs + widgetRefs;
        if (totalRefs > 0)
        {
            if (!_dialogService.ShowQuestion(
                $"设备「{dev.Id}」正被 {totalRefs} 处引用（变量 {tagRefs}、报警 {alarmRefs}、控件 {widgetRefs}）。\n删除后这些绑定将失效，确认删除？",
                "删除确认"))
                return;
        }

        Project.Devices.Remove(dev);
        ProjectTree.RemoveDeviceNode(dev);
        OnPropertyChanged(nameof(DeviceIds));
        MarkDirty();
        Log($"已删除设备: {dev.Id}");
    }

    // ─── 变量分组：新建/复制/删除 ───

    [RelayCommand]
    private void AddTagGroup()
    {
        if (Project == null) return;
        var group = new TagGroup { Name = GenerateUniqueGroupName("分组", Project.TagGroups.Select(g => g.Name)) };
        Project.TagGroups.Add(group);
        ProjectTree.AddTagGroupNode(group);
        RebuildTagNames();
        MarkDirty();
        Log($"新建变量分组: {group.Name}");
    }

    [RelayCommand]
    private void DuplicateTagGroup()
    {
        if (ProjectTree.SelectedNode?.Tag is not TagGroup source || Project == null) return;
        var name = GenerateUniqueGroupName($"{source.Name}_copy", Project.TagGroups.Select(g => g.Name));
        var clone = new TagGroup
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            Tags = source.Tags.Select(t => CloneTag(t, GenerateUniqueTagName(t.Name, source.Tags.Select(x => x.Name)))).ToList()
        };
        foreach (var t in clone.Tags) t.GroupName = clone.Name;
        Project.TagGroups.Add(clone);
        ProjectTree.AddTagGroupNode(clone);
        RebuildTagNames();
        MarkDirty();
        Log($"复制变量分组: {source.Name} → {clone.Name} ({clone.Tags.Count} 个变量)");
    }

    [RelayCommand]
    private void DeleteTagGroup()
    {
        if (ProjectTree.SelectedNode?.Tag is not TagGroup group || Project == null) return;
        int count = group.Tags.Count;
        if (count > 0 && !_dialogService.ShowQuestion(
            $"变量分组「{group.Name}」包含 {count} 个变量，删除后这些变量及其绑定将一并移除。确认删除？",
            "删除确认"))
            return;

        Project.TagGroups.Remove(group);
        ProjectTree.RemoveTagGroupNode(group);
        RebuildTagNames();
        MarkDirty();
        Log($"已删除变量分组: {group.Name} ({count} 个变量)");
    }

    // ─── 变量：新建/复制/删除 ───

    [RelayCommand]
    private void AddTag()
    {
        if (Project == null) return;

        // 确定目标分组：选中变量节点 → 其所属分组；选中分组 → 该分组；否则第一个分组
        TagGroup? target = null;
        if (ProjectTree.SelectedNode?.Tag is Tag selTag)
            target = Project.TagGroups.FirstOrDefault(g => g.Tags.Contains(selTag));
        else if (ProjectTree.SelectedNode?.Tag is TagGroup selGroup)
            target = selGroup;
        target ??= Project.TagGroups.FirstOrDefault();

        if (target == null)
        {
            // 无分组时先建默认分组
            target = new TagGroup { Name = "默认分组" };
            Project.TagGroups.Add(target);
            ProjectTree.AddTagGroupNode(target);
        }

        var tag = new Tag
        {
            Name = GenerateUniqueTagName($"Tag{target.Tags.Count + 1}", target.Tags.Select(t => t.Name)),
            GroupName = target.Name,
            DeviceId = Project.Devices.FirstOrDefault()?.Id ?? "",
            Address = "",
            DataType = DataType.Int16,
            Access = AccessMode.ReadWrite,
            Scan = ScanClass.Normal,
            Scale = 1
        };
        target.Tags.Add(tag);
        ProjectTree.AddTagNode(target, tag);
        RebuildTagNames();
        MarkDirty();
        Log($"新建变量: {tag.FullName}");
    }

    [RelayCommand]
    private void DuplicateTag()
    {
        if (ProjectTree.SelectedNode?.Tag is not Tag source || Project == null) return;
        var group = Project.TagGroups.FirstOrDefault(g => g.Tags.Contains(source));
        if (group == null) return;

        var clone = CloneTag(source, GenerateUniqueTagName($"{source.Name}_copy", group.Tags.Select(t => t.Name)));
        clone.GroupName = group.Name;
        group.Tags.Add(clone);
        ProjectTree.AddTagNode(group, clone);
        RebuildTagNames();
        MarkDirty();
        Log($"复制变量: {source.FullName} → {clone.FullName}");
    }

    [RelayCommand]
    private void DeleteTag()
    {
        if (ProjectTree.SelectedNode?.Tag is not Tag tag || Project == null) return;
        var group = Project.TagGroups.FirstOrDefault(g => g.Tags.Contains(tag));
        if (group == null) return;

        // 引用检查：控件/报警/脚本/配方/采样组是否引用该变量 FullName
        string fullName = tag.FullName;
        int widgetRefs = Project.Screens.Sum(s => EnumerateWidgetsDeep(s.Widgets).Count(w =>
            w is IHasDataBinding b && (b.TagName == fullName || b.DirectAddressOffsetTag == fullName)));
        int alarmRefs = Project.AllAlarms.Count(a => a.TagName == fullName);
        int sampleRefs = Project.SampleGroups.Sum(sg => sg.TagNames.Count(n => n == fullName));
        int totalRefs = widgetRefs + alarmRefs + sampleRefs;
        if (totalRefs > 0)
        {
            if (!_dialogService.ShowQuestion(
                $"变量「{fullName}」正被 {totalRefs} 处引用（控件 {widgetRefs}、报警 {alarmRefs}、采样 {sampleRefs}）。\n删除后这些绑定将失效，确认删除？",
                "删除确认"))
                return;
        }

        group.Tags.Remove(tag);
        ProjectTree.RemoveTagNode(group, tag);
        RebuildTagNames();
        MarkDirty();
        Log($"已删除变量: {fullName}");
    }

    // ─── 报警分组：新建/复制/删除 ───

    [RelayCommand]
    private void AddAlarmGroup()
    {
        if (Project == null) return;
        var group = new AlarmGroup { Name = GenerateUniqueGroupName("报警组", Project.AlarmGroups.Select(g => g.Name)) };
        Project.AlarmGroups.Add(group);
        ProjectTree.AddAlarmGroupNode(group);
        MarkDirty();
        Log($"新建报警分组: {group.Name}");
    }

    [RelayCommand]
    private void DuplicateAlarmGroup()
    {
        if (ProjectTree.SelectedNode?.Tag is not AlarmGroup source || Project == null) return;
        var name = GenerateUniqueGroupName($"{source.Name}_copy", Project.AlarmGroups.Select(g => g.Name));
        var clone = new AlarmGroup
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            Alarms = source.Alarms.Select(a => CloneAlarm(a, $"{a.Message}_copy")).ToList()
        };
        Project.AlarmGroups.Add(clone);
        ProjectTree.AddAlarmGroupNode(clone);
        MarkDirty();
        Log($"复制报警分组: {source.Name} → {clone.Name} ({clone.Alarms.Count} 个报警)");
    }

    [RelayCommand]
    private void DeleteAlarmGroup()
    {
        if (ProjectTree.SelectedNode?.Tag is not AlarmGroup group || Project == null) return;
        int count = group.Alarms.Count;
        if (count > 0 && !_dialogService.ShowQuestion(
            $"报警分组「{group.Name}」包含 {count} 个报警，删除后一并移除。确认删除？",
            "删除确认"))
            return;

        Project.AlarmGroups.Remove(group);
        ProjectTree.RemoveAlarmGroupNode(group);
        MarkDirty();
        Log($"已删除报警分组: {group.Name} ({count} 个报警)");
    }

    // ─── 报警：新建/复制/删除 ───

    [RelayCommand]
    private void AddAlarm()
    {
        if (Project == null) return;

        AlarmGroup? target = null;
        if (ProjectTree.SelectedNode?.Tag is AlarmDef selAlarm)
            target = Project.AlarmGroups.FirstOrDefault(g => g.Alarms.Contains(selAlarm));
        else if (ProjectTree.SelectedNode?.Tag is AlarmGroup selGroup)
            target = selGroup;
        target ??= Project.AlarmGroups.FirstOrDefault();

        if (target == null)
        {
            target = new AlarmGroup { Name = "默认报警组" };
            Project.AlarmGroups.Add(target);
            ProjectTree.AddAlarmGroupNode(target);
        }

        var alarm = new AlarmDef
        {
            Id = Guid.NewGuid().ToString(),
            Message = $"Alarm{target.Alarms.Count + 1}",
            Condition = CompareOp.Greater,
            Threshold = 0,
            Priority = 1,
            RequiresAck = true,
            Enabled = true
        };
        target.Alarms.Add(alarm);
        ProjectTree.AddAlarmNode(target, alarm);
        MarkDirty();
        Log($"新建报警: {alarm.Message}");
    }

    [RelayCommand]
    private void DuplicateAlarm()
    {
        if (ProjectTree.SelectedNode?.Tag is not AlarmDef source || Project == null) return;
        var group = Project.AlarmGroups.FirstOrDefault(g => g.Alarms.Contains(source));
        if (group == null) return;

        var clone = CloneAlarm(source, $"{source.Message}_copy");
        group.Alarms.Add(clone);
        ProjectTree.AddAlarmNode(group, clone);
        MarkDirty();
        Log($"复制报警: {source.Message} → {clone.Message}");
    }

    [RelayCommand]
    private void DeleteAlarm()
    {
        if (ProjectTree.SelectedNode?.Tag is not AlarmDef alarm || Project == null) return;
        var group = Project.AlarmGroups.FirstOrDefault(g => g.Alarms.Contains(alarm));
        if (group == null) return;

        group.Alarms.Remove(alarm);
        ProjectTree.RemoveAlarmNode(group, alarm);
        MarkDirty();
        Log($"已删除报警: {alarm.Message}");
    }

    // ─── 深拷贝与名称生成辅助 ───

    private static DeviceConfig CloneDevice(DeviceConfig src, string newId, string newName) => new()
    {
        Id = newId,
        Name = newName,
        PlcType = src.PlcType,
        Host = src.Host,
        Port = src.Port,
        TimeoutMs = src.TimeoutMs,
        Options = new Dictionary<string, string>(src.Options),
        SiemensSeries = src.SiemensSeries,
        InovanceProtocol = src.InovanceProtocol,
        InovanceSeries = src.InovanceSeries
    };

    private static Tag CloneTag(Tag src, string newName) => new()
    {
        Name = newName,
        DeviceId = src.DeviceId,
        Address = src.Address,
        DataType = src.DataType,
        Access = src.Access,
        Scan = src.Scan,
        Scale = src.Scale,
        Offset = src.Offset,
        Unit = src.Unit,
        Comment = src.Comment,
        InitialValue = src.InitialValue
    };

    private static AlarmDef CloneAlarm(AlarmDef src, string newMessage) => new()
    {
        Id = Guid.NewGuid().ToString(),
        DataSource = src.DataSource,
        TagName = src.TagName,
        DirectAddress = src.DirectAddress,
        DirectDataType = src.DirectDataType,
        DirectDeviceId = src.DirectDeviceId,
        Condition = src.Condition,
        Threshold = src.Threshold,
        Priority = src.Priority,
        Message = newMessage,
        RequiresAck = src.RequiresAck,
        SoundFile = src.SoundFile,
        Group = src.Group,
        Enabled = src.Enabled,
        DelayMs = src.DelayMs,
        Deadband = src.Deadband,
        DisplayColor = src.DisplayColor,
        BitIndex = src.BitIndex
    };

    /// <summary>生成唯一的设备 Id（基于现有设备 Id 集合，避免与引用冲突）。</summary>
    private string GenerateDeviceId()
    {
        var existing = new HashSet<string>(Project!.Devices.Select(d => d.Id));
        int n = Project.Devices.Count + 1;
        while (existing.Contains($"Device{n}")) n++;
        return $"Device{n}";
    }

    /// <summary>生成唯一名称：若 baseName 已存在则追加递增数字（2,3,4…）直到唯一。</summary>
    private static string GenerateUniqueName(string baseName, IEnumerable<string> existing)
    {
        var set = new HashSet<string>(existing);
        if (!set.Contains(baseName)) return baseName;
        int n = 2;
        while (set.Contains($"{baseName}{n}")) n++;
        return $"{baseName}{n}";
    }

    /// <summary>生成唯一分组名（在现有分组名集合内追加数字直到唯一）。</summary>
    private static string GenerateUniqueGroupName(string baseName, IEnumerable<string> existing)
        => GenerateUniqueName(baseName, existing);

    /// <summary>生成组内唯一变量名。</summary>
    private static string GenerateUniqueTagName(string baseName, IEnumerable<string> groupExisting)
        => GenerateUniqueName(baseName, groupExisting);

    [RelayCommand]
    private void MoveScreenUp()
    {
        if (ProjectTree.SelectedNode?.Tag is not Screen screen) return;
        var sorted = Project!.Screens.OrderBy(s => s.ScreenNumber).ToList();
        var idx = sorted.IndexOf(screen);
        if (idx <= 0) return;
        (sorted[idx - 1].ScreenNumber, sorted[idx].ScreenNumber) = (sorted[idx].ScreenNumber, sorted[idx - 1].ScreenNumber);
        ProjectTree.LoadProject(Project);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        MarkDirty();
    }

    [RelayCommand]
    private void MoveScreenDown()
    {
        if (ProjectTree.SelectedNode?.Tag is not Screen screen) return;
        var sorted = Project!.Screens.OrderBy(s => s.ScreenNumber).ToList();
        var idx = sorted.IndexOf(screen);
        if (idx >= sorted.Count - 1) return;
        (sorted[idx + 1].ScreenNumber, sorted[idx].ScreenNumber) = (sorted[idx].ScreenNumber, sorted[idx + 1].ScreenNumber);
        ProjectTree.LoadProject(Project);
        OnPropertyChanged(nameof(ScreenDisplayItems));
        MarkDirty();
    }

    // ─── 日志 ───

    public void Log(string msg)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        OutputLines.Add(entry);
        Logger.Info(msg);
    }

    /// <summary>清空输出面板所有日志条目（仅清空 UI 列表，不影响 NLog 落盘日志）</summary>
    [RelayCommand]
    public void ClearOutput()
    {
        OutputLines.Clear();
    }
}
