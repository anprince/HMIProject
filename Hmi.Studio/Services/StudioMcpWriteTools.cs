using System.ComponentModel;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Studio.ViewModels;
using ModelContextProtocol.Server;

namespace Hmi.Studio.Services;

/// <summary>
/// 面向 MCP 的 Studio 写工具。全部要求 <see cref="AutomationPermissions.WriteProject"/>，
/// 且全部经 <see cref="ViewModels.MainWindowViewModel.UndoRedo"/> 落栈——agent 的每次改动
/// 用户都能 Ctrl+Z 撤销，也能在画布上立刻看到。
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

    [McpServerTool, Description("修改画面属性（名称/分辨率/底层引用/上层引用/遮罩/安全级别），可撤销。画面用 Id、名称或编号指定；" +
                               "引用字段（bottomScreen/topScreen）传 \"none\" 表示清除该层。校验失败时一个字段都不会改")]
    public string update_screen(
        [Description("画面 Id / 名称 / 编号")] string screen,
        [Description("可选：新名称（不得与其他画面重名）")] string? name = null,
        [Description("可选：新宽度（像素，须 > 0）")] double? width = null,
        [Description("可选：新高度（像素，须 > 0）")] double? height = null,
        [Description("可选：底层画面（公共导航条等），传 \"none\" 清除")] string? bottomScreen = null,
        [Description("可选：上层画面（报警弹窗等），传 \"none\" 清除")] string? topScreen = null,
        [Description("可选：上层画面是否显示遮罩")] bool? showOverlay = null,
        [Description("可选：遮罩颜色 #AARRGGBB / #RRGGBB，空串清除")] string? overlayColor = null,
        [Description("可选：安全级别 0~10——运行端进入该画面所需的最低用户安全级别，0 = 不限制")] int? minSecurityLevel = null)
        => Guard("update_screen", new { screen, name, width, height, bottomScreen, topScreen, showOverlay, overlayColor, minSecurityLevel },
            () => _host.OnUi(() =>
        {
            var result = _vm.UpdateScreenById(screen, new ScreenUpdate
            {
                Name = name,
                Width = width,
                Height = height,
                BottomScreenId = bottomScreen,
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

    private WidgetSchema ResolveSchema(string type)
        => _vm.Registry.GetSchema(type)
           ?? throw new InvalidOperationException(
               $"未知控件类型: {type}（先用 list_widget_types 查可用类型名）");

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
