namespace Hmi.ProjectGeneration;

/// <summary>
/// 一次工程生成请求：输入是配置文件和输出覆盖项，输出由 <see cref="ProjectGenerationService"/> 返回。
/// <para>
/// CLI 与 Studio MCP 共用该请求模型。CLI 通常只传 <see cref="ConfigPath"/> 与可选的
/// <see cref="PackagePath"/>；Studio 生成时把 <see cref="ProjectOutputPath"/> 指定为明确的 .hproj。
/// </para>
/// </summary>
public sealed class GenerationRequest
{
    /// <summary>项目配置（如 Config/vietnam-screw.json）的绝对路径。</summary>
    public string ConfigPath { get; init; } = "";

    /// <summary>
    /// 主输出路径，可为开发模式目录或 .hproj 单文件；为空时使用配置的 <c>output.projectPath</c>。
    /// </summary>
    public string? ProjectOutputPath { get; init; }

    /// <summary>额外的 .hproj 打包路径；为空时不额外打包。CLI 的 <c>--package</c> 走这里。</summary>
    public string? PackagePath { get; init; }

    /// <summary>校验清单输出路径；为空时使用配置的 <c>output.checklistPath</c>。</summary>
    public string? ChecklistPath { get; init; }

    /// <summary>可选：覆盖配置里的 <c>project.profile</c>。</summary>
    public string? ProfileName { get; init; }

    /// <summary>只解析和统计，不写任何文件。</summary>
    public bool DryRun { get; init; }

    /// <summary>是否额外提取旧 HMI 工程的可读文本（<c>--extract-text</c>）。</summary>
    public bool ExtractText { get; init; }

    /// <summary>是否输出现场地址校验清单，默认 true。</summary>
    public bool WriteChecklist { get; init; } = true;
}
