namespace Hmi.Core;

/// <summary>分层画面的层位（按 EBPro 的 z 序：底层 → 中层 → 顶层）</summary>
public enum ScreenLayerKind
{
    /// <summary>底层：位于主画面背景色之下（背景图等；主画面背景不透明时会被盖住）</summary>
    Bottom = 0,

    /// <summary>中层：位于主画面背景色之上、主画面控件之下（导航条等）</summary>
    Middle = 1,

    /// <summary>顶层：位于主画面所有控件之上（报警弹窗等）</summary>
    Top = 2,
}

/// <summary>分层引用的配置问题类型</summary>
public enum ScreenLayerIssue
{
    /// <summary>画面把自己的引用指向自己</summary>
    SelfReference = 0,

    /// <summary>引用指向不存在的画面（画面被删或工程被外部改写）</summary>
    Dangling = 1,

    /// <summary>循环引用（A 的底层是 B、B 的底层是 A）</summary>
    Cyclic = 2,
}

/// <summary>分层引用诊断（可序列化，供 check_project 直接输出）</summary>
public sealed record ScreenLayerDiagnostic(
    ScreenLayerKind Kind,
    string ScreenId,
    string? ReferencedId,
    ScreenLayerIssue Issue,
    string Message);

/// <summary>
/// 「主画面 → 底层/中层/顶层画面」的**唯一**解析口径：**只认画面自身的显式引用**
/// （<see cref="Screen.BottomScreenId"/> / <see cref="Screen.MiddleScreenId"/> / <see cref="Screen.TopScreenId"/>）。
/// </summary>
/// <remarks>
/// <para>
/// 没有工程级兜底：一张画面要么自己配了引用、要么就没有这一层。曾经的"工程默认底层/上层画面"
/// 是隐式全局——看不见地改变所有画面，已移除；要批量套用请复制这张画面的引用（逐张显式配置）。
/// </para>
/// <para>
/// 为什么必须收敛到一处：这条规则原先在四处各写一份——运行端 <c>MainWindow.ResolveLayers</c>、
/// Studio 设计画布 <c>RenderBottomScreenWidgets</c>（**只认自身引用**）、离线/MCP 出图（**完全不合成底层**）、
/// 工程静态检查（**不校验**）。于是同一个工程"设计预览、出图、运行端"三处看到的画面可能不一样，
/// 而这类差异只有肉眼比对才能发现。纯函数放在 <c>Hmi.Core</c> 之后，四处共用同一实现，且能被单测直接覆盖
/// （Studio / Runtime 是 WinExe，测试项目引用不到）。
/// </para>
/// <para>
/// 引用无效（自引用 / 悬空）时不静默忽略：报诊断并禁用该层，与运行端既有行为
/// （找不到引用时写警告并禁用该层）保持一致，并把问题交给 <see cref="Inspect"/> 报出来。
/// </para>
/// </remarks>
public static class ScreenLayerResolver
{
    private static readonly ScreenLayerKind[] AllLayers =
    {
        ScreenLayerKind.Bottom,
        ScreenLayerKind.Middle,
        ScreenLayerKind.Top,
    };

    /// <summary>层位的中文名（诊断文案统一从这里取，禁止各处再写二元判断）。</summary>
    public static string GetLayerLabel(ScreenLayerKind kind) => kind switch
    {
        ScreenLayerKind.Bottom => "底层",
        ScreenLayerKind.Middle => "中层",
        ScreenLayerKind.Top => "顶层",
        _ => kind.ToString(),
    };

    /// <summary>
    /// 解析某个画面所引用的底层/中层/顶层画面（未配置引用或引用无效时返回 null）。
    /// </summary>
    /// <param name="project">工程；null 时直接返回 null</param>
    /// <param name="main">主画面（当前显示/编辑的画面）；null 时返回 null</param>
    /// <param name="kind">要解析的层位</param>
    /// <param name="diagnostic">有配置问题时给出诊断，否则为 null</param>
    public static Screen? Resolve(Project? project, Screen? main, ScreenLayerKind kind,
        out ScreenLayerDiagnostic? diagnostic)
    {
        diagnostic = null;
        if (project == null || main == null) return null;

        var referencedId = GetReference(main, kind);

        // 未配置引用 → 这张画面就没有这一层
        if (string.IsNullOrWhiteSpace(referencedId)) return null;

        var label = GetLayerLabel(kind);

        // 自引用：报错
        if (string.Equals(referencedId, main.Id, StringComparison.Ordinal))
        {
            diagnostic = new ScreenLayerDiagnostic(kind, main.Id, referencedId, ScreenLayerIssue.SelfReference,
                $"画面「{main.Name}」的{label}引用指向自己（{referencedId}），已禁用该层");
            return null;
        }

        var screen = project.FindScreen(referencedId);
        if (screen == null)
        {
            // 悬空：配了却找不到画面（画面被删或工程被外部改写）
            diagnostic = new ScreenLayerDiagnostic(kind, main.Id, referencedId, ScreenLayerIssue.Dangling,
                $"画面「{main.Name}」的{label}引用 '{referencedId}' 不存在，已禁用该层");
            return null;
        }

        return screen;
    }

    /// <summary>
    /// 全工程分层引用体检：自引用、悬空引用、循环引用。
    /// </summary>
    /// <remarks>
    /// 循环在今天的单层合成渲染下不会导致无限递归，但它意味着配置意图无法解释，
    /// 且一旦将来支持多层叠加就会爆栈，因此在这里一并拦下。
    /// 沿每个层位分别走一遍引用链，回到起点即判为环。
    /// </remarks>
    public static IReadOnlyList<ScreenLayerDiagnostic> Inspect(Project? project)
    {
        var issues = new List<ScreenLayerDiagnostic>();
        if (project == null) return issues;

        // 1) 逐画面的直接错误（自引用 / 悬空）
        foreach (var screen in project.Screens)
        {
            foreach (var kind in AllLayers)
            {
                Resolve(project, screen, kind, out var diagnostic);
                if (diagnostic != null && diagnostic.Issue != ScreenLayerIssue.Cyclic)
                    issues.Add(diagnostic);
            }
        }

        // 2) 环检测：从每个画面出发沿同一层位走引用链，回到起点即报告一次
        foreach (var kind in AllLayers)
        {
            foreach (var start in project.Screens)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal) { start.Id };
                var current = Resolve(project, start, kind, out _);

                while (current != null)
                {
                    if (!visited.Add(current.Id))
                    {
                        issues.Add(new ScreenLayerDiagnostic(kind, start.Id, current.Id, ScreenLayerIssue.Cyclic,
                            $"画面「{start.Name}」的{GetLayerLabel(kind)}引用构成循环" +
                            $"（经过 {string.Join(" → ", visited)}）；当前渲染只合成一层不会出错，但建议清理该配置"));
                        break;
                    }

                    current = Resolve(project, current, kind, out _);
                }
            }
        }

        return issues;
    }

    private static string? GetReference(Screen screen, ScreenLayerKind kind) => kind switch
    {
        ScreenLayerKind.Bottom => screen.BottomScreenId,
        ScreenLayerKind.Middle => screen.MiddleScreenId,
        ScreenLayerKind.Top => screen.TopScreenId,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的画面层位"),
    };
}
