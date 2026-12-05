using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.ProjectGeneration;

public sealed class ImportOptions
{
    public SourceOptions Source { get; set; } = new();
    public OutputOptions Output { get; set; } = new();
    public DeviceOptions Device { get; set; } = new();
    public ProjectOptions Project { get; set; } = new();
    public ScanOptions Scan { get; set; } = new();
    public AlarmOptions Alarm { get; set; } = new();
    public TagOptions Tags { get; set; } = new();

    /// <summary>画面里使用的轴定义（名称 + PLC 轴序号 + 点位名）。</summary>
    public List<AxisOptions> Axes { get; set; } = new();

    /// <summary>X/Y 逐点注释：键为软元件名（<c>X0</c>/<c>Y37</c>），值为中文注释。</summary>
    public Dictionary<string, string> IoComments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static ImportOptions Load(string path)
    {
        var json = File.ReadAllText(path);
        var options = JsonSerializer.Deserialize<ImportOptions>(json, JsonSettings)
                      ?? throw new InvalidOperationException($"无法解析配置文件：{path}");
        options.Normalize(path);
        return options;
    }

    public static readonly JsonSerializerOptions JsonSettings = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>轴定义；配置为空时给出默认 4 轴（夹紧轴=A0 已由 PLC 伺服报警文本确证，其余待现场核对）。</summary>
    public IReadOnlyList<AxisOptions> EffectiveAxes => Axes.Count > 0 ? Axes : DefaultAxes;

    public static IReadOnlyList<AxisOptions> DefaultAxes { get; } = new[]
    {
        new AxisOptions { Name = "夹紧轴", Index = 0, PositionNames = { "安全等待位", "产品夹紧位", "备用", "备用", "备用" } },
        new AxisOptions { Name = "轨道调宽窄轴", Index = 1, PositionNames = { "轨道等待位", "1#产品位", "2#产品位", "3#产品位", "4#产品位" } },
        new AxisOptions { Name = "中间轨道", Index = 2, PositionNames = { "备用", "备用", "备用", "备用", "备用" } },
        new AxisOptions { Name = "顶升轴", Index = 3, PositionNames = { "皮带面下位", "皮带接料位", "皮带夹紧位", "顶升位", "备用" } },
    };

    private void Normalize(string configPath)
    {
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? Directory.GetCurrentDirectory();
        var workspaceRoot = FindWorkspaceRoot(baseDir);
        Source.PlcVariableCsv = Resolve(baseDir, Source.PlcVariableCsv);
        Source.HmiVariableCsv = Resolve(baseDir, Source.HmiVariableCsv);
        Source.PlcConfigIni = Resolve(baseDir, Source.PlcConfigIni);
        Source.HmiProjectFile = Resolve(baseDir, Source.HmiProjectFile);
        Source.AlarmTextsJson = Resolve(baseDir, Source.AlarmTextsJson);
        Output.ProjectPath = Resolve(workspaceRoot, Output.ProjectPath);
        Output.ChecklistPath = Resolve(workspaceRoot, Output.ChecklistPath);
        Output.ExtractedTextPath = Resolve(workspaceRoot, Output.ExtractedTextPath);
        IoComments = new Dictionary<string, string>(
            IoComments ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        Axes ??= new List<AxisOptions>();
        Tags ??= new TagOptions();
        Tags.KeepGroups ??= new List<string>();
    }

    private static string Resolve(string baseDir, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDir, path));
    }

    /// <summary>从 Config 目录向上找到包含 Hmi.slnx / Hmi.Core 的工作区根。</summary>
    private static string FindWorkspaceRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Hmi.slnx")) ||
                Directory.Exists(Path.Combine(dir.FullName, "Hmi.Core")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return startDir;
    }
}

public sealed class SourceOptions
{
    public string PlcVariableCsv { get; set; } = "";
    public string HmiVariableCsv { get; set; } = "";
    public string PlcConfigIni { get; set; } = "";
    public string HmiProjectFile { get; set; } = "";

    /// <summary>PLC 报警数组逐位文本（可选）；缺省相对 Config 目录。</summary>
    public string AlarmTextsJson { get; set; } = "example-alarm-texts.json";
}

public sealed class OutputOptions
{
    public string ProjectPath { get; set; } = "";
    public string ChecklistPath { get; set; } = "";
    public string ExtractedTextPath { get; set; } = "";
}

public sealed class DeviceOptions
{
    public string Id { get; set; } = "plc-easy-521";
    public string Name { get; set; } = "Inovance Easy";
    public string Host { get; set; } = "192.168.1.88";
    public int Port { get; set; } = 12939;
    public int TimeoutMs { get; set; } = 3000;

    /// <summary>显式协议：InovanceEasyNet（Easy 原生）或 InovanceTcpNet（Modbus）。</summary>
    public string Protocol { get; set; } = "InovanceEasyNet";

    /// <summary>汇川系列档位：Easy / AM / H3U / H5U。</summary>
    public string Series { get; set; } = "Easy";
}

public sealed class ProjectOptions
{
    public string Name { get; set; } = "示例工程 HMI";
    public int Width { get; set; } = 1024;
    public int Height { get; set; } = 600;
    public string StartScreenId { get; set; } = "scr-home";
    public string HmiIp { get; set; } = "192.168.0.11";

    /// <summary>生成 profile；默认内置螺丝锁付版式（profile 名为历史命名）。新项目可新增配置并切换该值。</summary>
    public string Profile { get; set; } = "vietnam-screw";
}

public sealed class ScanOptions
{
    public string Default { get; set; } = "Event";
    public string Referenced { get; set; } = "Slow";
    public string Critical { get; set; } = "Normal";
}

public sealed class AlarmOptions
{
    public bool ExpandAlarmArrays { get; set; } = true;
    public bool IncludeAxisAlarms { get; set; } = true;
    public int MaxPerGroup { get; set; } = 100;
}

/// <summary>
/// 变量裁剪：开启后只把「被画面 / 报警 / 配方 / 取样组引用」的变量写进工程，
/// 其余（多为 PLC 里与 HMI 无关的中间变量、数组的未用元素）不进变量表。
/// </summary>
public sealed class TagOptions
{
    /// <summary>是否裁剪未被引用的变量。默认关闭，保持「全量导入」的历史行为。</summary>
    public bool PruneUnreferenced { get; set; }

    /// <summary>整组保留的变量表名（如 <c>报警</c>）：即使组内变量未被引用也不裁剪。</summary>
    public List<string> KeepGroups { get; set; } = new();
}

/// <summary>一条轴定义：画面显示名 + PLC 轴序号（<c>A{Index}</c>）+ 点位名表。</summary>
public sealed class AxisOptions
{
    public string Name { get; set; } = "";
    public int Index { get; set; }
    public List<string> PositionNames { get; set; } = new();
}

/// <summary>PLC 报警数组逐位文本（<c>Config/example-alarm-texts.json</c>）。</summary>
public sealed class AlarmTextOptions
{
    /// <summary>键为数组变量名（<c>Alarm_0</c>…），值为按位序的报警文本。</summary>
    public Dictionary<string, List<string>> Arrays { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static AlarmTextOptions Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new AlarmTextOptions();

        var json = File.ReadAllText(path);
        var options = JsonSerializer.Deserialize<AlarmTextOptions>(json, ImportOptions.JsonSettings)
                      ?? new AlarmTextOptions();
        options.Arrays = new Dictionary<string, List<string>>(
            options.Arrays ?? new Dictionary<string, List<string>>(), StringComparer.OrdinalIgnoreCase);
        return options;
    }

    /// <summary>取某数组第 index 位的文本；未定义返回 null。</summary>
    public string? Get(string arrayName, int index)
        => Arrays.TryGetValue(arrayName, out var texts) && index >= 0 && index < texts.Count
            ? texts[index]
            : null;
}
