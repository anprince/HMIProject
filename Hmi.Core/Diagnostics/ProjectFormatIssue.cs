namespace Hmi.Core;

/// <summary>问题严重程度。</summary>
public enum IssueSeverity
{
    /// <summary>不阻断加载，仅提示（如格式版本号不一致但结构兼容）。</summary>
    Warning = 0,

    /// <summary>阻断加载：工程结构与当前程序不兼容，必须升级后才能打开。</summary>
    Error = 1,
}

/// <summary>
/// 问题的可修复性分级。它决定了"谁来修"：
/// 确定性规则（工具）修、语义级改写（AI/人工）修、还是只能人工判断。
/// </summary>
public enum IssueFixKind
{
    /// <summary>纯改名/补默认值/旧字段搬迁——升级工具可按规则表确定性修复。</summary>
    AutoFixable = 0,

    /// <summary>字段语义变化、结构重构——只能由 AI 或人工改写片段。</summary>
    NeedsAiRewrite = 1,

    /// <summary>无法判定意图，必须人工确认（工具不得擅自改动）。</summary>
    ManualReview = 2,
}

/// <summary>
/// 工程格式问题代码。这些字符串是工具、UI 与 AI 之间的契约，**新增时只追加，不要改名**。
/// </summary>
public static class ProjectFormatCodes
{
    /// <summary>文件不是合法 JSON，或缺少工程根节点。</summary>
    public const string InvalidJson = "INVALID_JSON";

    /// <summary>工程格式版本与当前程序不一致（仅警告，结构兼容仍可打开）。</summary>
    public const string SchemaVersionMismatch = "SCHEMA_VERSION_MISMATCH";

    /// <summary>控件对象缺少 <c>$type</c> 鉴别字段。</summary>
    public const string MissingTypeDiscriminator = "MISSING_TYPE_DISCRIMINATOR";

    /// <summary>控件 <c>$type</c> 在当前程序中不存在（改名、删除或来自更高版本）。</summary>
    public const string UnknownWidgetType = "UNKNOWN_WIDGET_TYPE";

    /// <summary>对象里出现了当前模型不认识的字段（字段被改名/删除，或来自更高版本）。</summary>
    public const string UnmappedProperty = "UNMAPPED_PROPERTY";

    /// <summary>必填成员缺失或被显式写成 null，加载后会在运行期引发空引用。</summary>
    public const string MissingRequired = "MISSING_REQUIRED";

    /// <summary>值的 JSON 类型与模型不符（如数字字段写成字符串）。</summary>
    public const string ValueTypeMismatch = "VALUE_TYPE_MISMATCH";
}

/// <summary>
/// 单条工程格式问题。定位信息必须精确到 JSON 路径，否则 AI 无法只改必要片段。
/// </summary>
public sealed class ProjectFormatIssue
{
    /// <summary>问题代码，取值见 <see cref="ProjectFormatCodes"/>。</summary>
    public string Code { get; init; } = "";

    public IssueSeverity Severity { get; init; } = IssueSeverity.Error;

    /// <summary>
    /// JSON 路径（点号 + 数组下标），如 <c>screens[3].widgets[12].$type</c>。
    /// 根节点用 <c>$</c> 表示。
    /// </summary>
    public string JsonPath { get; init; } = "";

    /// <summary>所属画面 Id（问题不在画面内时为 null）。</summary>
    public string? ScreenId { get; init; }

    /// <summary>相关控件类型鉴别名（<c>$type</c> 原值或所属控件的类型）。</summary>
    public string? WidgetType { get; init; }

    /// <summary>期望值（如当前支持的类型名、模型字段名）。</summary>
    public string? Expected { get; init; }

    /// <summary>实际值（如文件里写的类型名、字段名）。敏感值会先脱敏。</summary>
    public string? Actual { get; init; }

    public IssueFixKind FixKind { get; init; } = IssueFixKind.ManualReview;

    /// <summary>人可读说明（进对话框与 AI prompt）。</summary>
    public string Message { get; init; } = "";

    /// <summary>修复建议（可空）。</summary>
    public string? Hint { get; init; }

    /// <summary>单行展示：<c>[ERROR] UNKNOWN_WIDGET_TYPE screens[3].widgets[12].$type — ...</c></summary>
    public string ToLine()
    {
        var severity = Severity == IssueSeverity.Error ? "ERROR" : "WARN ";
        var head = $"[{severity}] {Code} {JsonPath}";
        return string.IsNullOrEmpty(Message) ? head : $"{head} — {Message}";
    }
}
