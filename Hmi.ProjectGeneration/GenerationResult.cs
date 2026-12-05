using Hmi.Core;
using Hmi.ProjectGeneration.Services;

namespace Hmi.ProjectGeneration;

/// <summary>生成结果：供 CLI 打印摘要、供 Studio MCP 返回统计信息。</summary>
public sealed class GenerationResult
{
    public required Project Project { get; init; }

    public required TagImportResult Import { get; init; }

    public required GenerationSummary Summary { get; init; }

    public required IReadOnlyList<string> MissingTags { get; init; }

    public required InovanceProtocol Protocol { get; init; }

    /// <summary>实际写入的主输出路径；dry-run 或未写入时为 null。</summary>
    public string? ProjectPath { get; init; }

    /// <summary>实际写入的额外 .hproj 路径；未打包时为 null。</summary>
    public string? PackagePath { get; init; }

    /// <summary>实际写入的地址核对清单路径；未写入时为 null。</summary>
    public string? ChecklistPath { get; init; }

    /// <summary>实际写入的旧 HMI 可读文本路径；未提取时为 null。</summary>
    public string? ExtractedTextPath { get; init; }
}

/// <summary>生成统计摘要，避免调用方依赖内部导入器/画面构建器的可变状态。</summary>
public sealed class GenerationSummary
{
    public string ProjectName { get; init; } = "";

    public string ProfileName { get; init; } = "";

    public int SourceRows { get; init; }

    public int TagCount { get; init; }

    /// <summary>因「未被画面/报警/配方/取样引用」被裁掉的变量数（未开启裁剪时为 0）。</summary>
    public int PrunedTagCount { get; init; }

    public int AlarmTagCount { get; init; }

    public int ExpandedArrayGroups { get; init; }

    public int ExpandedWordArrayGroups { get; init; }

    public int ExpandedPackedBitGroups { get; init; }

    public int SkippedCount { get; init; }

    public int MalformedRows { get; init; }

    public int AlarmCount { get; init; }

    public int RecipeGroupCount { get; init; }

    public int ScreenCount { get; init; }

    public int NormalScanCount { get; init; }

    public int SlowScanCount { get; init; }

    public int EventScanCount { get; init; }

    public int MissingTagCount { get; init; }

    public IReadOnlyDictionary<string, int> SkippedByCategory { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> AddressPrefixCounts { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
}
