namespace Hmi.Automation.Dto;

/// <summary>工程概览（脱敏后的对外视图）。</summary>
public sealed record ProjectSummary(
    string Name,
    string? Author,
    int SchemaVersion,
    string BaseResolution,
    int ScreenCount,
    int WidgetCount,
    int TagGroupCount,
    int TagCount,
    int DeviceCount,
    int AlarmCount,
    int ScriptCount,
    string? StartScreenId);

public sealed record ScreenSummary(
    string Id, string Name, int ScreenNumber, string Size, int WidgetCount,
    string? BottomScreenId, string? MiddleScreenId, string? TopScreenId);

public sealed record WidgetSummary(
    string Id, string Type, string Name,
    double X, double Y, double Width, double Height,
    int ZIndex, double Rotation, bool Visible,
    IReadOnlyDictionary<string, object?> Properties);

public sealed record ScreenDetail(
    string Id, string Name, int ScreenNumber, double Width, double Height,
    IReadOnlyList<WidgetSummary> Widgets);

public sealed record TagSummary(
    string FullName, string DeviceId, string Address, string DataType,
    string Access, string Scan, double Scale, double Offset, string? Unit, string? Comment);

public sealed record TagGroupSummary(string Name, int Count, IReadOnlyList<TagSummary> Tags);

/// <summary>设备概览。Options 只导出键名，绝不导出值（可能含令牌/口令）。</summary>
public sealed record DeviceSummary(
    string Id, string Name, string PlcType, string Host, int Port, int TimeoutMs,
    IReadOnlyList<string> OptionKeys, string? InovanceProtocol, string? InovanceSeries);

public sealed record AlarmSummary(
    string Id, string Message, string DataSource, string Target,
    string Condition, double Threshold, int Priority, bool Enabled, string? Group);

public sealed record CheckItemDto(string Level, string Message, string? Source, string? Detail);

public sealed record CheckReportDto(int ErrorCount, int WarningCount, IReadOnlyList<CheckItemDto> Items);

public sealed record LayoutIssueDto(
    string Kind, string Severity, string WidgetId, string WidgetName, string Message, string? OtherWidgetId);

public sealed record RenderResultDto(string Path, int Width, int Height);
