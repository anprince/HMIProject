using System.ComponentModel;
using System.IO;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.ProjectGeneration;
using Hmi.Studio.ViewModels;
using ModelContextProtocol.Server;

namespace Hmi.Studio.Services;

/// <summary>
/// 面向 MCP 的 Studio 写工具。全部要求 <see cref="AutomationPermissions.WriteProject"/>。
/// 控件与画面属性改动经 <see cref="ViewModels.MainWindowViewModel.UndoRedo"/> 落栈，用户可 Ctrl+Z 撤销；
/// 例外：<c>add_screen</c>（画面增删不落栈）、<c>generate_language_keys</c>（批量词条生成不落栈），
/// 以及 <c>new_project</c> / <c>open_project</c> / <c>generate_project_from_config</c>
/// 等工程生命周期工具（替换整个工程，不落栈）。其余改动都能在画布上立刻看到。
/// </summary>
[McpServerToolType]
public sealed class StudioMcpWriteTools
{
    private readonly StudioAutomationHost _host;
    private readonly MainWindowViewModel _vm;

    public StudioMcpWriteTools(StudioAutomationHost host, MainWindowViewModel vm)
    {
        _host = host;
        _vm = vm;
    }

    [McpServerTool, Description("在当前画面新增控件。type 取 list_widget_types 返回的类型名；properties 为属性名到值的映射")]
    public string add_widget(
        [Description("控件类型名，如 TextLabel / Lamp / Button")] string type,
        [Description("左上角 X 坐标")] double x,
        [Description("左上角 Y 坐标")] double y,
        [Description("可选：要一并设置的属性，如 {\"Text\":\"启动\",\"FontSize\":18}")] Dictionary<string, object?>? properties = null)
        => Guard("add_widget", new { type, x, y }, () => _host.OnUi(() =>
        {
            // 一次调用 = 一步撤销：否则"新增 + N 个属性"会在撤销栈里散成 N+1 步
            var undoDepth = _vm.BeginAutomationEdit();

            WidgetSchema schema;
            try
            {
                schema = ResolveSchema(type);
            }
            catch (InvalidOperationException ex)
            {
                // 类型名写错是最常见的调用错误：必须把「未知控件类型」原样带回，
                // 否则 agent 只看到 MCP 宿主的通用错误文案，无法自我纠正
                return Failure(ex.Message);
            }

            // 用 TryAddWidget 拿真实实例：控件被拒（开发中）时不弹窗、也不会误改上一个控件
            var widget = _vm.TryAddWidget(schema, x, y, out var addError);
            if (widget == null) return Failure(addError ?? "控件添加失败");

            var applied = new List<object>();
            if (properties != null)
            {
                foreach (var (key, value) in properties)
                {
                    var ok = _vm.SetWidgetProperty(widget.Id, key, value, out var error);
                    applied.Add(new { property = key, ok, error });
                }
            }

            // 调用方没有显式给尺寸时，按文本量算自动撑开（否则长文本会被裁掉）
            var autoFit = HasExplicitSize(properties) ? null : _vm.AutoFitWidgetToText(widget.Id);

            _vm.EndAutomationEdit(undoDepth, $"自动化：新增 {schema.DisplayName}");
            return AutomationJson.Serialize(new
            {
                widgetId = widget.Id,
                type = schema.DisplayName,
                applied,
                autoFitWidth = autoFit?.Width,
                autoFitHeight = autoFit?.Height,
            });
        }));

    [McpServerTool, Description("修改控件属性（可撤销）。属性名必须是 list_widget_types 返回的可写属性；未显式设置 Width/Height 时，文本类控件的尺寸会按文本自动撑开")]
    public string update_widget(
        [Description("控件 Id")] string widgetId,
        [Description("属性名到新值的映射")] Dictionary<string, object?> properties)
        => Guard("update_widget", new { widgetId, properties }, () => _host.OnUi(() =>
        {
            // 同 add_widget：多个属性合并为一步撤销
            var undoDepth = _vm.BeginAutomationEdit();

            var results = properties.Select(kv =>
            {
                var ok = _vm.SetWidgetProperty(widgetId, kv.Key, kv.Value, out var error);
                return new { property = kv.Key, ok, error };
            }).ToList();

            if (!HasExplicitSize(properties)) _vm.AutoFitWidgetToText(widgetId);

            _vm.EndAutomationEdit(undoDepth, $"自动化：修改 {properties.Count} 个属性");

            // 外层补一个整体结论：全部成功才是 ok=true，避免 agent 逐条翻 results
            return AutomationJson.Serialize(new
            {
                ok = results.All(r => r.ok),
                widgetId,
                results,
            });
        }));

    [McpServerTool, Description("删除控件（可撤销）")]
    public string delete_widget([Description("控件 Id")] string widgetId)
        => Guard("delete_widget", new { widgetId }, () => _host.OnUi(() =>
        {
            // 先探存在性，失败时带回原因（否则 agent 只拿到 deleted:false 无从纠正）
            if (_vm.FindWidget(widgetId) == null)
                return Failure($"未找到控件: {widgetId}");

            var deleted = _vm.DeleteWidgetById(widgetId);
            return AutomationJson.Serialize(new { ok = deleted, deleted, widgetId });
        }));

    [McpServerTool, Description("把控件移动到指定坐标（可撤销）")]
    public string move_widget(
        [Description("控件 Id")] string widgetId,
        [Description("目标 X")] double x,
        [Description("目标 Y")] double y)
        => Guard("move_widget", new { widgetId, x, y }, () => _host.OnUi(() =>
        {
            if (_vm.FindWidget(widgetId) == null)
                return Failure($"未找到控件: {widgetId}");

            var moved = _vm.MoveWidgetById(widgetId, x, y);
            return AutomationJson.Serialize(new { ok = moved, moved, widgetId });
        }));

    [McpServerTool, Description("把 Studio 的当前编辑画面切到指定画面（等价于工程树里双击）。之后的 add_widget / update_widget 都作用于该画面")]
    public string open_screen([Description("画面 Id / 名称 / 编号（任一）")] string screen)
        => Guard("open_screen", new { screen }, () => _host.OnUi(() =>
        {
            try
            {
                var current = _vm.OpenScreenById(screen);
                return AutomationJson.Serialize(new
                {
                    ok = true,
                    screenId = current.Id,
                    name = current.Name,
                    number = current.Number,
                    widgetCount = _vm.CurrentScreen.Widgets.Count,
                });
            }
            catch (InvalidOperationException ex)
            {
                return Failure(ex.Message);
            }
        }));

    [McpServerTool, Description("新建画面（编号自增、尺寸取基础分辨率），新画面会成为当前编辑画面。注意：画面增删不进撤销栈（与菜单「新建窗口」一致）")]
    public string add_screen([Description("可选：画面名称；缺省沿用既有规则 WindowN")] string? name = null)
        => Guard("add_screen", new { name }, () => _host.OnUi(() =>
        {
            try
            {
                var created = _vm.AddScreen(name);
                return AutomationJson.Serialize(new
                {
                    ok = true,
                    screenId = created.Id,
                    name = created.Name,
                    number = created.Number,
                });
            }
            catch (InvalidOperationException ex)
            {
                return Failure(ex.Message);
            }
        }));

    [McpServerTool, Description("修改画面属性（名称/分辨率/底层/中层/顶层引用/遮罩/安全级别），可撤销。画面用 Id、名称或编号指定；" +
                               "引用字段（bottomScreen/middleScreen/topScreen）传 \"none\" 表示清除该层。校验失败时一个字段都不会改")]
    public string update_screen(
        [Description("画面 Id / 名称 / 编号")] string screen,
        [Description("可选：新名称（不得与其他画面重名）")] string? name = null,
        [Description("可选：新宽度（像素，须 > 0）")] double? width = null,
        [Description("可选：新高度（像素，须 > 0）")] double? height = null,
        [Description("可选：底层画面（公共底图/装饰等，位于主底色之上），传 \"none\" 清除")] string? bottomScreen = null,
        [Description("可选：中层画面（导航条等，位于主背景之上、主控件之下），传 \"none\" 清除")] string? middleScreen = null,
        [Description("可选：顶层画面（报警弹窗等），传 \"none\" 清除")] string? topScreen = null,
        [Description("可选：顶层画面是否显示遮罩")] bool? showOverlay = null,
        [Description("可选：遮罩颜色 #AARRGGBB / #RRGGBB，空串清除")] string? overlayColor = null,
        [Description("可选：安全级别 0~10——运行端进入该画面所需的最低用户安全级别，0 = 不限制")] int? minSecurityLevel = null)
        => Guard("update_screen", new { screen, name, width, height, bottomScreen, middleScreen, topScreen, showOverlay, overlayColor, minSecurityLevel },
            () => _host.OnUi(() =>
        {
            var result = _vm.UpdateScreenById(screen, new ScreenUpdate
            {
                Name = name,
                Width = width,
                Height = height,
                BottomScreenId = bottomScreen,
                MiddleScreenId = middleScreen,
                TopScreenId = topScreen,
                ShowOverlay = showOverlay,
                OverlayColor = overlayColor,
                MinSecurityLevel = minSecurityLevel,
            });

            if (!result.Ok || result.Screen == null) return Failure(result.Error ?? "画面修改失败");

            var updated = result.Screen;
            return AutomationJson.Serialize(new
            {
                ok = true,
                screenId = updated.Id,
                name = updated.Name,
                number = updated.ScreenNumber,
                size = $"{updated.Width}x{updated.Height}",
                bottomScreenId = updated.BottomScreenId,
                middleScreenId = updated.MiddleScreenId,
                topScreenId = updated.TopScreenId,
                showOverlay = updated.ShowOverlay,
                overlayColor = updated.OverlayColor?.ToString(),
                minSecurityLevel = updated.MinSecurityLevel,
                warnings = result.Warnings,
            });
        }));

    [McpServerTool, Description("在画布上选中控件（便于人工对照；不影响工程内容）")]
    public string select_widget([Description("控件 Id")] string widgetId)
        => Guard("select_widget", new { widgetId }, () => _host.OnUi(() =>
        {
            var found = _vm.FindWidget(widgetId) != null;
            if (found) _vm.SelectWidgetById(widgetId);
            return AutomationJson.Serialize(new
            {
                ok = found,
                selected = widgetId,
                error = found ? null : $"未找到控件: {widgetId}",
            });
        }));

    /// <summary>
    /// 把可预期的失败包成结构化结果。
    /// </summary>
    /// <remarks>
    /// 必须这样返回、不能靠抛异常：MCP 宿主会把异常文本替换成
    /// <c>An error occurred invoking ...</c> 这类通用文案，agent 就看不到
    /// "可用画面清单 / 未知控件类型"这种它必须据以自我纠正的信息了（实测得出）。
    /// </remarks>
    private static string Failure(string message)
        => AutomationJson.Serialize(new { ok = false, error = message });

    [McpServerTool, Description("撤销最近一次改动（含人工操作，撤销栈是共用的）")]
    public string undo() => Guard("undo", null, () => _host.OnUi(() =>
    {
        _vm.UndoLast();
        return AutomationJson.Serialize(new
        {
            undoCount = _vm.UndoRedo.UndoCount,
            redoCount = _vm.UndoRedo.RedoCount,
            isDirty = _vm.IsDirty,
        });
    }));

    [McpServerTool, Description("重做")]
    public string redo() => Guard("redo", null, () => _host.OnUi(() =>
    {
        _vm.RedoLast();
        return AutomationJson.Serialize(new
        {
            undoCount = _vm.UndoRedo.UndoCount,
            redoCount = _vm.UndoRedo.RedoCount,
            isDirty = _vm.IsDirty,
        });
    }));

    [McpServerTool, Description("保存当前工程到磁盘")]
    public async Task<string> save_project()
        => await GuardAsync("save_project", null, async () =>
        {
            // 没有路径的工程会走「另存为」——那是模态对话框，无人值守时工具会一直挂着，
            // 因此提前返回可读原因，而不是让调用方等到超时
            var path = _host.OnUi(() => _vm.CurrentProjectPath);
            if (string.IsNullOrEmpty(path))
                return Failure("当前工程尚未保存过（无路径）。请先在 Studio 里「另存为」指定文件，之后 save_project 才能直接写回");

            await _host.OnUiAsync(() => _vm.SaveProject());
            return AutomationJson.Serialize(new
            {
                saved = true,
                path = _host.OnUi(() => _vm.CurrentProjectPath),
            });
        });

    [McpServerTool, Description("打开已有 .hproj 或含 project.json 的开发模式工程目录（无对话框）。当前工程有未保存改动时拒绝")]
    public async Task<string> open_project(
        [Description("工程路径：.hproj 文件，或含 project.json 的开发模式目录")] string path)
        => await GuardAsync("open_project", new { path }, async () =>
        {
            if (string.IsNullOrWhiteSpace(path))
                return Failure("工程路径不能为空");

            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
                return Failure($"工程路径不存在：{fullPath}");

            if (_host.OnUi(() => _vm.IsDirty))
                return Failure("当前工程有未保存改动，请先 save_project 或在 Studio 中保存后再打开其他工程");

            var result = await _host.OnUiAsync(() => _vm.OpenProjectFromPathAsync(fullPath));
            if (result != ProjectOpenResult.Opened)
            {
                // 把结构化诊断原样回给 agent —— 它才有机会据此生成修复补丁，
                // 一句"可能不是有效的 .hproj"对模型来说等于没有信息。
                var report = _host.OnUi(() => _vm.LastFormatReport);
                return AutomationJson.Serialize(new
                {
                    ok = false,
                    path = fullPath,
                    reason = result.ToString(),
                    formatReport = report?.Redacted(),
                    hint = "用 Hmi.ProjectDoctor inspect/fix 升级该工程后再试；prompt 子命令可导出 AI 修复材料",
                });
            }

            return AutomationJson.Serialize(new
            {
                ok = true,
                path = fullPath,
                projectName = _host.OnUi(() => _vm.Project?.Name),
                screenCount = _host.OnUi(() => _vm.Project?.Screens.Count ?? 0),
                tagCount = _host.OnUi(() => _vm.Project?.AllTags.Count() ?? 0),
                alarmCount = _host.OnUi(() => _vm.Project?.AllAlarms.Count() ?? 0),
            });
        });

    [McpServerTool, Description("从生成配置批量构建完整工程并保存为 .hproj，可选立即在 Studio 打开。目标已存在时需显式 overwrite=true；当前工程有未保存改动时拒绝打开新工程")]
    public async Task<string> generate_project_from_config(
        [Description("生成配置 JSON 的绝对路径（如 tools/Hmi.ProjectImporter/Config/vietnam-screw.json）")] string configPath,
        [Description("可选：输出 .hproj 路径；传目录时自动拼工程名，留空时按配置输出目录与工程名推导")] string? outputPath = null,
        [Description("可选：生成后立即在 Studio 打开，默认 true")] bool openAfterGenerate = true,
        [Description("可选：目标 .hproj 已存在时是否覆盖，默认 false")] bool overwrite = false,
        [Description("可选：覆盖配置里的 profile 名称")] string? profile = null)
        => await GuardAsync("generate_project_from_config",
            new { configPath, outputPath, openAfterGenerate, overwrite, profile }, async () =>
        {
            if (string.IsNullOrWhiteSpace(configPath))
                return Failure("configPath 不能为空");

            var fullConfigPath = Path.GetFullPath(configPath);
            if (!File.Exists(fullConfigPath))
                return Failure($"生成配置不存在：{fullConfigPath}");

            var targetPath = ResolveGeneratedProjectPath(outputPath, fullConfigPath);
            if (!targetPath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
                return Failure($"生成目标必须是 .hproj：{targetPath}");

            if (File.Exists(targetPath) && !overwrite)
                return Failure($"目标工程已存在，未覆盖：{targetPath}（需要覆盖请传 overwrite=true）");

            if (openAfterGenerate && _host.OnUi(() => _vm.IsDirty))
                return Failure("当前工程有未保存改动，请先 save_project 或在 Studio 中保存后再生成并打开新工程");

            var directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            // 生成会构造大量领域对象并写盘，放到后台线程，避免 19 屏/上万变量时卡住 Studio UI。
            var result = await Task.Run(() => new ProjectGenerationService().GenerateAsync(
                new GenerationRequest
                {
                    ConfigPath = fullConfigPath,
                    ProjectOutputPath = targetPath,
                    ProfileName = profile,
                    // Studio 侧只生成 .hproj；清单由 CLI 负责，避免自动写配置里的仓库路径。
                    WriteChecklist = false
                }));

            var opened = false;
            if (openAfterGenerate)
            {
                var openResult = await _host.OnUiAsync(() => _vm.OpenProjectFromPathAsync(targetPath));
                if (openResult != ProjectOpenResult.Opened)
                    return Failure($"工程已生成但打开失败（{openResult}）：{targetPath}");
                opened = true;
            }

            return AutomationJson.Serialize(new
            {
                ok = true,
                projectName = result.Project.Name,
                path = targetPath,
                profile = result.Summary.ProfileName,
                screenCount = result.Summary.ScreenCount,
                tagCount = result.Summary.TagCount,
                alarmCount = result.Summary.AlarmCount,
                missingTagCount = result.Summary.MissingTagCount,
                opened,
            });
        });

    private WidgetSchema ResolveSchema(string type)
        => _vm.Registry.GetSchema(type)
           ?? throw new InvalidOperationException(
               $"未知控件类型: {type}（先用 list_widget_types 查可用类型名）");

    [McpServerTool, Description("新建工程并保存为 .hproj（无需对话框）：指定名称/分辨率与可选的保存目录或 .hproj 路径；含 Screen1、默认报警组与 admin/eng/operator 三个默认账号；当前工程有未保存改动时拒绝")]
    public async Task<string> new_project(
        [Description("工程名称（不能为空）")] string name,
        [Description("可选：基础分辨率宽度，默认 1024；范围 320~4096")] int width = ProjectFactory.DefaultWidth,
        [Description("可选：基础分辨率高度，默认 768；范围 240~2160")] int height = ProjectFactory.DefaultHeight,
        [Description("可选：保存目录或完整 .hproj 路径；缺省为当前工程同目录，无当前工程时保存到 文档\\HMIProjects")] string? path = null)
        => await GuardAsync("new_project", new { name, width, height, path }, async () =>
        {
            // 校验与脏检查必须在 UI 线程读 VM；写盘放到 CreateNewProjectCore 之后
            var precheckError = _host.OnUi(() =>
            {
                if (ProjectFactory.ValidateName(name) is { } nameError) return nameError;
                if (ProjectFactory.ValidateResolution(width, height) is { } resError) return resError;
                if (_vm.IsDirty)
                    return "当前工程有未保存改动，请先 save_project 保存，或在 Studio 中手动保存后再新建";
                return null;
            });
            if (precheckError != null) return Failure(precheckError);

            var currentPath = _host.OnUi(() => _vm.CurrentProjectPath);
            var targetPath = ResolveProjectPath(path, name, currentPath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

            _host.OnUi(() =>
            {
                _vm.CreateNewProjectCore(name, width, height);
                return true;
            });
            await _host.OnUiAsync(() => _vm.SaveProjectToPathAsync(targetPath));

            var project = _host.OnUi(() => _vm.Project!);
            return AutomationJson.Serialize(new
            {
                ok = true,
                projectName = project.Name,
                path = targetPath,
                width = project.BaseResolution.Width,
                height = project.BaseResolution.Height,
                screenCount = project.Screens.Count,
                userCount = project.Users.Count,
                users = project.Users.Select(u => u.Username).ToList(),
                message = $"新工程 {project.Name} 已创建并保存为 .hproj（含 admin / eng / operator 三个默认账号，初始密码同账号名）",
            });
        });

    /// <summary>
    /// MCP 新建工程的落盘路径统一为 .hproj：显式路径优先；否则跟当前工程同目录；
    /// 没有当前工程时落到「文档\HMIProjects」，避免无人值守调用弹对话框或写出开发模式 JSON 目录。
    /// </summary>
    public static string ResolveProjectPath(string? requestedPath, string name, string? currentPath)
    {
        var fileName = SanitizeFileName(name) + ".hproj";
        if (!string.IsNullOrWhiteSpace(requestedPath))
        {
            var trimmed = requestedPath.Trim();
            return trimmed.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(trimmed)
                : Path.Combine(Path.GetFullPath(trimmed), fileName);
        }

        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            var current = Path.GetFullPath(currentPath);
            var dir = Directory.Exists(current) ? current : Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(dir))
                return Path.Combine(dir, fileName);
        }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HMIProjects");
        return Path.Combine(fallback, fileName);
    }

    /// <summary>
    /// 解析批量生成的目标 .hproj：显式路径优先；否则用配置的 output.projectPath 目录 + 工程名；
    /// 配置也没有输出目录时落到「文档\HMIProjects」。
    /// </summary>
    public static string ResolveGeneratedProjectPath(string? requestedPath, string configPath)
    {
        var options = ImportOptions.Load(configPath);
        var fileName = SanitizeFileName(options.Project.Name) + ".hproj";

        if (!string.IsNullOrWhiteSpace(requestedPath))
        {
            var trimmed = requestedPath.Trim();
            return trimmed.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(trimmed)
                : Path.Combine(Path.GetFullPath(trimmed), fileName);
        }

        var configured = options.Output.ProjectPath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(configured)
                : Path.Combine(Path.GetFullPath(configured), fileName);
        }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HMIProjects");
        return Path.Combine(fallback, fileName);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "HmiProject" : cleaned;
    }

    /// <summary>调用方是否显式给了尺寸——给了就不做按文本自适应，尊重调用方意图。</summary>
    private static bool HasExplicitSize(IDictionary<string, object?>? properties)
        => properties != null && properties.Keys.Any(key =>
            string.Equals(key, "Width", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Height", StringComparison.OrdinalIgnoreCase));

    private string Guard(string tool, object? args, Func<string> body)
    {
        var summary = AutomationAudit.Summarize(args);

        // 权限不足返回结构化拒绝：抛异常会被 MCP 宿主换成通用文案，Remedy 指引到不了 agent
        if (AutomationContext.Check(AutomationPermissions.WriteProject) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            // 可预期的输入错误（如画面切换失败）结构化返回；其余异常照旧上抛——真实堆栈只在 automation.log
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }

    [McpServerTool, Description("扫描画面中带词条 Key 配对的文本，批量生成显式 *Key（原文写入默认语言词条表，其它语言建空条目待翻译）。dryRun=true 只预览不修改工程。该工具不进撤销栈，误生成需手动回退或不保存")]
    public string generate_language_keys(
        [Description("可选：只预览不写入，默认 false")] bool dryRun = false)
        => Guard("generate_language_keys", new { dryRun }, () => _host.OnUi(() =>
        {
            var result = _vm.GenerateLanguageKeysForAutomation(dryRun);
            return AutomationJson.Serialize(new
            {
                ok = true,
                total = result.Total,
                written = result.Written,
                language = result.Language,
                dryRun = result.DryRun,
                summary = result.Summary,
                sample = result.Sample,
            });
        }));

    private async Task<string> GuardAsync(string tool, object? args, Func<Task<string>> body)
    {
        var summary = AutomationAudit.Summarize(args);

        if (AutomationContext.Check(AutomationPermissions.WriteProject) is { } denial)
        {
            AutomationAudit.Record(tool, summary, false, 0, denial);
            return AutomationJson.Serialize(new { ok = false, error = denial });
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await body();
            AutomationAudit.Record(tool, summary, true, sw.ElapsedMilliseconds, null);
            return result;
        }
        catch (InvalidOperationException ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            return AutomationJson.Serialize(new { ok = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            AutomationAudit.Record(tool, summary, false, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }
}
