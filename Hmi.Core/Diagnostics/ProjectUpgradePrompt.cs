using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hmi.Core;

/// <summary>
/// 生成"交给 AI 的一次性升级材料"：目标格式契约 + 精确问题清单 + 受影响的 JSON 片段 + 输出约定。
/// <para>
/// 三条硬约束在这里落地：<br/>
/// 1. **只给片段，不给整包**——整包重写不可控，也无法保证图片 base64 不被改坏；<br/>
/// 2. **必须脱敏**——工程里带着 AI Agent 的 API Key，导出前统一过 <see cref="ProjectRedaction"/>；<br/>
/// 3. **必须限定输出格式**——要求回传 <c>[{jsonPath, action, value}]</c>，便于人/工具核对与回填。
/// </para>
/// <para>
/// 纯函数（不读文件、不联网），离线工具与 Studio 诊断对话框共用同一份实现，
/// 避免"命令行给 AI 的"和"界面上复制的"两套说法。
/// </para>
/// </summary>
public static class ProjectUpgradePrompt
{
    /// <summary>单片段最大字符数。</summary>
    public const int MaxSnippetChars = 8000;

    /// <summary>整份 prompt 最大字符数。</summary>
    public const int MaxPromptChars = 160_000;

    /// <summary>给 AI 阅读的 JSON 序列化选项：不转义中文，避免 prompt 里全是 \uXXXX。</summary>
    public static readonly JsonSerializerOptions ReadableJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 组装 AI 修复材料。
    /// </summary>
    /// <param name="projectRoot">工程 JSON 根节点；为 null 时只输出问题清单（文件坏到无法解析时的降级）。</param>
    /// <param name="report">诊断报告（内部会做脱敏副本）。</param>
    /// <param name="maxSnippets">最多附带多少个片段。</param>
    public static string Build(JsonNode? projectRoot, ProjectFormatReport report, int maxSnippets = 20)
    {
        ArgumentNullException.ThrowIfNull(report);

        var safeReport = report.Redacted();
        var snippets = projectRoot == null
            ? new List<(string Path, string Json)>()
            : CollectSnippets(projectRoot, safeReport, maxSnippets);

        var involvedTypes = ResolveInvolvedTypes(safeReport);

        var builder = new StringBuilder();
        builder.AppendLine("# 任务：把旧版 HMI 工程片段改写为当前格式");
        builder.AppendLine();
        builder.AppendLine("你是一个 HMI 组态软件的工程文件升级助手。下面给出的是**当前程序**期望的 JSON 格式契约，");
        builder.AppendLine("以及一个旧工程中与当前格式不兼容的片段。请只改写这些片段。");
        builder.AppendLine();
        builder.AppendLine("## 硬性约束");
        builder.AppendLine();
        builder.AppendLine("1. 只输出**需要改动的片段**，不要重写整个工程，不要复述未改动的内容。");
        builder.AppendLine("2. 每个片段必须保留原本的 `id`、坐标尺寸、`bindings` 等语义内容，除非问题清单明确要求改。");
        builder.AppendLine("3. 不要臆造字段：只能使用下面「字段契约」中列出的字段名。");
        builder.AppendLine("4. 不确定的改动请保留原值并在 `reason` 里说明，不要静默删除用户数据。");
        builder.AppendLine("5. 输出必须是纯 JSON。");
        builder.AppendLine();
        builder.AppendLine("## 当前格式契约");
        builder.AppendLine();
        builder.AppendLine($"- schemaVersion = {Project.CurrentFormatVersion}");
        builder.AppendLine($"- 已注册控件类型（`$type` 取值）：{string.Join("、", WidgetJsonConverter.KnownTypes.Keys.OrderBy(k => k, StringComparer.Ordinal))}");
        builder.AppendLine();

        if (involvedTypes.Count > 0)
        {
            builder.AppendLine("### 本次涉及的控件字段契约");
            builder.AppendLine();
            builder.AppendLine(WidgetSchemaDump.BuildForTypes(involvedTypes));
            builder.AppendLine();
        }

        builder.AppendLine("## 问题清单");
        builder.AppendLine();
        if (safeReport.Issues.Count == 0)
        {
            builder.AppendLine("（无）");
        }
        else
        {
            foreach (var issue in safeReport.Issues)
            {
                builder.AppendLine(
                    $"- `{issue.Code}` @ `{issue.JsonPath}`" +
                    (issue.WidgetType != null ? $"（控件 {issue.WidgetType}）" : "") +
                    $"：{issue.Message}" +
                    (issue.Expected != null ? $" 期望：{issue.Expected}" : "") +
                    (issue.Actual != null ? $" 实际：{issue.Actual}" : "") +
                    $" [{(issue.Severity == IssueSeverity.Error ? "阻断" : "警告")}/{FixKindText(issue.FixKind)}]");
            }
        }
        builder.AppendLine();

        builder.AppendLine("## 待改写片段");
        builder.AppendLine();
        if (snippets.Count == 0)
        {
            builder.AppendLine("（未能从文件中提取片段，请根据问题清单人工定位）");
        }
        else
        {
            foreach (var snippet in snippets)
            {
                builder.AppendLine($"### `{snippet.Path}`");
                builder.AppendLine("```json");
                builder.AppendLine(snippet.Json);
                builder.AppendLine("```");
                builder.AppendLine();
            }
        }

        builder.AppendLine("## 输出格式");
        builder.AppendLine();
        builder.AppendLine("```json");
        builder.AppendLine("[");
        builder.AppendLine("  {");
        builder.AppendLine("    \"jsonPath\": \"screens[3].widgets[12]\",");
        builder.AppendLine("    \"action\": \"replace\",");
        builder.AppendLine("    \"value\": { \"$type\": \"TextLabel\", \"id\": \"...\", \"x\": 10, \"y\": 20 },");
        builder.AppendLine("    \"reason\": \"一句话说明改了什么\"");
        builder.AppendLine("  }");
        builder.AppendLine("]");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("- `action` 只能是 `replace`（整节点替换）或 `delete`（删除该节点/字段）。");
        builder.AppendLine("- `jsonPath` 必须与问题清单里的路径**逐字一致**（含数组下标）。");
        builder.AppendLine("- 多个片段放在同一个数组里返回。");

        var prompt = builder.ToString();
        return prompt.Length <= MaxPromptChars
            ? prompt
            : prompt[..MaxPromptChars] + "\n\n（内容过长已截断；请优先处理前面列出的高优先级问题）";
    }

    private static string FixKindText(IssueFixKind kind) => kind switch
    {
        IssueFixKind.AutoFixable => "可自动修",
        IssueFixKind.NeedsAiRewrite => "需改写",
        _ => "需人工确认",
    };

    /// <summary>从问题里推断涉及的控件类型，用于内联契约（避免整份 schema 塞进 prompt）。</summary>
    private static List<Type> ResolveInvolvedTypes(ProjectFormatReport report)
    {
        var types = new List<Type>();

        foreach (var issue in report.Issues)
        {
            if (issue.WidgetType == null) continue;
            if (WidgetJsonConverter.KnownTypes.TryGetValue(issue.WidgetType, out var type) && !types.Contains(type))
                types.Add(type);
        }

        // 有未知控件时无法推断类型，把全部契约都给出去，让 AI 自己找等价控件
        if (report.Issues.Any(i => i.Code == ProjectFormatCodes.UnknownWidgetType))
            types.AddRange(WidgetJsonConverter.KnownTypes.Values.Where(t => !types.Contains(t)));

        return types;
    }

    // ─── 片段提取 ───

    private static List<(string Path, string Json)> CollectSnippets(
        JsonNode root, ProjectFormatReport report, int maxSnippets)
    {
        var snippets = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var issue in report.Issues)
        {
            if (snippets.Count >= maxSnippets) break;
            if (issue.Code == ProjectFormatCodes.SchemaVersionMismatch) continue;
            if (string.IsNullOrEmpty(issue.JsonPath) || issue.JsonPath == "$") continue;

            var located = ResolveNearestWidget(root, issue.JsonPath);
            if (located == null) continue;
            if (!seen.Add(located.Value.Path)) continue;

            var text = located.Value.Node.ToJsonString(ReadableJsonOptions);
            text = ProjectRedaction.RedactTextual(text);

            if (text.Length > MaxSnippetChars)
                text = text[..MaxSnippetChars] + "\n…（片段过长已截断）";

            snippets.Add((located.Value.Path, text));
        }

        return snippets;
    }

    /// <summary>
    /// 定位到最近的"带 $type 的对象"（即整个控件）；找不到就用最深的可解析节点。
    /// 路径解析统一走 <see cref="ProjectJsonPath"/>——补丁应用到同一份路径语义上，
    /// 否则会出现"提示词里说的是一个位置、补丁落到另一个位置"的隐性错位。
    /// </summary>
    private static (string Path, JsonNode Node)? ResolveNearestWidget(JsonNode root, string jsonPath)
    {
        // 从最长的前缀往回退：优先给整个控件，退而求其次给最深的可解析节点
        foreach (var prefix in PrefixChain(jsonPath))
        {
            if (ProjectJsonPath.TryResolve(root, prefix) is JsonObject obj && obj.ContainsKey("$type"))
                return (prefix, obj);
        }

        var deepest = ProjectJsonPath.TryResolve(root, jsonPath);
        return deepest != null ? (jsonPath, deepest) : null;
    }

    /// <summary>
    /// 把 <c>screens[0].widgets[1].$type</c> 展开成从长到短的前缀链：
    /// <c>screens[0].widgets[1].$type</c> → <c>screens[0].widgets[1]</c> → … → <c>screens</c>。
    /// </summary>
    private static IEnumerable<string> PrefixChain(string jsonPath)
    {
        var prefixes = new List<string>();
        var current = new StringBuilder();

        foreach (var token in jsonPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracket = token.IndexOf('[');
            if (bracket < 0)
            {
                AppendName(current, token);
                prefixes.Add(current.ToString());
                continue;
            }

            var name = token[..bracket];
            if (name.Length > 0)
            {
                AppendName(current, name);
                prefixes.Add(current.ToString());
            }

            var indexText = token[(bracket + 1)..].TrimEnd(']');
            if (!int.TryParse(indexText, out var index)) continue;

            current.Append('[').Append(index).Append(']');
            prefixes.Add(current.ToString());
        }

        prefixes.Reverse();
        return prefixes;
    }

    private static void AppendName(StringBuilder builder, string name)
    {
        if (builder.Length > 0) builder.Append('.');
        builder.Append(name);
    }
}
