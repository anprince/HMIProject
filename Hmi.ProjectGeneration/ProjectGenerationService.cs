using System.IO;
using Hmi.Core;
using Hmi.ProjectGeneration.Profiles;
using Hmi.ProjectGeneration.Services;
using Hmi.Storage;

namespace Hmi.ProjectGeneration;

/// <summary>
/// 唯一的批量工程生成入口：CLI 与 Studio MCP 都调用它，避免两套生成逻辑漂移。
/// <para>
/// 生成过程只构造领域对象，不触碰任何 WPF ViewModel；保存与打包统一交给
/// <see cref="ProjectService"/>，因此仍然走临时文件 + 原子替换。
/// </para>
/// </summary>
public sealed class ProjectGenerationService
{
    public async Task<GenerationResult> GenerateAsync(GenerationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.ConfigPath))
            throw new InvalidOperationException("配置路径不能为空");

        var configPath = Path.GetFullPath(request.ConfigPath);
        if (!File.Exists(configPath))
            throw new InvalidOperationException($"配置文件不存在：{configPath}");

        var options = ImportOptions.Load(configPath);
        var configDirectory = Path.GetDirectoryName(configPath) ?? Directory.GetCurrentDirectory();
        var addressMapPath = Path.Combine(configDirectory, "address-map.json");
        var addressMap = AddressMapOptions.Load(addressMapPath);
        var alarmTexts = AlarmTextOptions.Load(options.Source.AlarmTextsJson);

        if (!Enum.TryParse<InovanceProtocol>(options.Device.Protocol, true, out var protocol))
        {
            throw new InvalidOperationException(
                $"配置 device.protocol 无法识别：{options.Device.Protocol}（可选 InovanceEasyNet / InovanceTcpNet）");
        }

        AddressMapperFactory.EnsureConsistent(addressMap.Protocol, protocol);
        var mapper = AddressMapperFactory.Create(protocol, addressMap);

        var import = new CsvTagImporter(options, addressMap, mapper, alarmTexts).Import();
        var tags = Deduplicate(import);

        var profile = ProjectGenerationProfileRegistry.Resolve(request.ProfileName ?? options.Project.Profile);
        var built = BuildProject(tags, options, protocol, profile);
        var project = built.Project;

        var projectPath = ResolveOutputPath(
            request.ProjectOutputPath,
            options.Output.ProjectPath,
            configDirectory,
            "主输出工程路径");
        var packagePath = ResolveOptionalPath(request.PackagePath, configDirectory);
        var checklistPath = ResolveOptionalPath(
            request.ChecklistPath ?? options.Output.ChecklistPath,
            configDirectory);
        var extractedTextPath = ResolveOptionalPath(options.Output.ExtractedTextPath, configDirectory);

        if (packagePath != null && !packagePath.EndsWith(".hproj", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"--package 目标必须以 .hproj 结尾：{packagePath}");

        string? writtenProjectPath = null;
        string? writtenPackagePath = null;
        string? writtenChecklistPath = null;
        string? writtenExtractedTextPath = null;

        if (!request.DryRun)
        {
            // ProjectService 对 .hproj 走临时目录打包，不会替调用方创建目标父目录；
            // 这里统一兜底，保证 CLI 和 Studio 传入新目录时都能落盘。
            var projectDirectory = Path.GetDirectoryName(projectPath);
            if (!string.IsNullOrEmpty(projectDirectory))
                Directory.CreateDirectory(projectDirectory);

            var projectService = new ProjectService();
            await projectService.SaveAsync(project, projectPath, ct);
            writtenProjectPath = projectPath;

            if (request.WriteChecklist && !string.IsNullOrWhiteSpace(checklistPath))
            {
                await ChecklistWriter.WriteAsync(checklistPath, project, import, built.MissingTags,
                    options, protocol, mapper);
                writtenChecklistPath = checklistPath;
            }

            if (request.ExtractText && !string.IsNullOrWhiteSpace(extractedTextPath))
            {
                await BinaryTextExtractor.WriteReportAsync(options.Source.HmiProjectFile, extractedTextPath);
                writtenExtractedTextPath = extractedTextPath;
            }

            if (!string.IsNullOrWhiteSpace(packagePath) &&
                !string.Equals(projectPath, packagePath, StringComparison.OrdinalIgnoreCase))
            {
                var packageDirectory = Path.GetDirectoryName(packagePath);
                if (!string.IsNullOrEmpty(packageDirectory))
                    Directory.CreateDirectory(packageDirectory);

                await projectService.SaveAsync(project, packagePath, ct);
                writtenPackagePath = packagePath;
            }
            else if (!string.IsNullOrWhiteSpace(packagePath))
            {
                writtenPackagePath = projectPath;
            }
        }

        return new GenerationResult
        {
            Project = project,
            Import = import,
            Summary = BuildSummary(project, import, built.MissingTags, built.PrunedTagCount, profile),
            MissingTags = built.MissingTags,
            Protocol = protocol,
            ProjectPath = writtenProjectPath,
            PackagePath = writtenPackagePath,
            ChecklistPath = writtenChecklistPath,
            ExtractedTextPath = writtenExtractedTextPath
        };
    }

    private static BuiltProject BuildProject(
        IReadOnlyList<ImportedTag> tags,
        ImportOptions options,
        InovanceProtocol protocol,
        IProjectGenerationProfile profile)
    {
        var project = ProjectFactory.CreateNew(options.Project.Name, options.Project.Width, options.Project.Height);
        project.Author = "Hmi.ProjectGeneration";
        project.CreatedAt = DateTime.Now;
        project.DefaultLanguage = "zh";

        // 端口缺省值由协议决定；显式配置的端口原样保留，由 InovanceProtocolResolver 校验冲突。
        var port = options.Device.Port > 0
            ? options.Device.Port
            : protocol == InovanceProtocol.InovanceEasyNet
                ? InovanceProtocolResolver.EasyPort
                : InovanceProtocolResolver.ModbusPort;

        project.Devices.Clear();
        project.Devices.Add(new DeviceConfig
        {
            Id = options.Device.Id,
            Name = options.Device.Name,
            PlcType = PlcType.Inovance,
            Host = options.Device.Host,
            Port = port,
            TimeoutMs = options.Device.TimeoutMs,
            InovanceProtocol = protocol,
            InovanceSeries = options.Device.Series,
            Options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // 显式字段是事实来源；Options 保留同值，便于旧版本 Studio/Runtime 读取。
                ["Series"] = options.Device.Series,
                ["Protocol"] = protocol.ToString()
            }
        });

        project.TagGroups.Clear();
        foreach (var group in tags.GroupBy(t => t.Group).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            project.TagGroups.Add(new TagGroup
            {
                Name = group.Key,
                Tags = group.Select(t => new Tag
                {
                    Name = t.Name,
                    DeviceId = options.Device.Id,
                    Address = t.Address,
                    DataType = t.DataType,
                    Access = AccessMode.ReadWrite,
                    Scan = ScanClass.Event,
                    Scale = 1,
                    Offset = 0,
                    Comment = t.Comment,
                    Unit = null
                }).ToList()
            });
        }
        project.FillTagGroupNames();

        var screens = profile.BuildScreens(tags, options);
        project.Screens.Clear();
        project.Screens.AddRange(screens.Screens);
        project.StartScreenId = project.FindScreen(options.Project.StartScreenId)?.Id
                                ?? ScreenBuilder.HomeId;

        project.AlarmGroups.Clear();
        if (profile.BuildAlarmGroup(tags, options) is { } alarmGroup)
            project.AlarmGroups.Add(alarmGroup);

        project.Recipes.Clear();
        if (profile.BuildRecipeGroup(tags, options) is { } recipeGroup)
            project.Recipes.Add(recipeGroup);

        project.FillTagGroupNames();

        // 裁剪必须晚于画面/报警/配方的构建（它们的引用是「保留」的唯一依据），
        // 早于扫描类划分（少遍历几万个变量，且裁剪后不再有未引用的 Slow 组）。
        var prunedCount = options.Tags.PruneUnreferenced
            ? PruneUnreferencedTags(project, options.Tags.KeepGroups)
            : 0;

        ApplyScanClasses(project, profile);
        return new BuiltProject(
            project,
            screens.MissingTags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            prunedCount);
    }

    /// <summary>
    /// 去掉没有任何引用者的变量；整组被清空的变量表一并移除。
    /// 引用口径与 <see cref="ApplyScanClasses"/> 一致（画面控件绑定 = <see cref="Screen.GetAllReferencedTagNames"/>），
    /// 另外补上报警定义、配方字段、取样组这三个不走画面绑定的引用来源。
    /// </summary>
    /// <returns>被移除的变量数量。</returns>
    private static int PruneUnreferencedTags(Project project, IReadOnlyList<string> keepGroups)
    {
        var referenced = Screen.GetAllReferencedTagNames(project.Screens);

        foreach (var alarm in project.AllAlarms)
        {
            if (!string.IsNullOrWhiteSpace(alarm.TagName))
                referenced.Add(alarm.TagName);
        }

        foreach (var recipeGroup in project.Recipes)
        {
            foreach (var recipe in recipeGroup.Recipes)
            {
                foreach (var field in recipe.Fields)
                {
                    if (!string.IsNullOrWhiteSpace(field.TagName))
                        referenced.Add(field.TagName);
                }
            }
        }

        foreach (var sampleGroup in project.SampleGroups)
        {
            foreach (var tagName in sampleGroup.TagNames)
            {
                if (!string.IsNullOrWhiteSpace(tagName))
                    referenced.Add(tagName);
            }
        }

        var keep = new HashSet<string>(
            (keepGroups ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)),
            StringComparer.Ordinal);

        var removed = 0;
        foreach (var group in project.TagGroups)
        {
            if (keep.Contains(group.Name)) continue;
            removed += group.Tags.RemoveAll(tag => !referenced.Contains(tag.FullName));
        }

        project.TagGroups.RemoveAll(group => group.Tags.Count == 0);
        return removed;
    }

    private static void ApplyScanClasses(Project project, IProjectGenerationProfile profile)
    {
        var referenced = Screen.GetAllReferencedTagNames(project.Screens);
        foreach (var alarm in project.AllAlarms)
        {
            if (!string.IsNullOrWhiteSpace(alarm.TagName))
                referenced.Add(alarm.TagName);
        }

        foreach (var tag in project.AllTags)
        {
            tag.Scan = ScanClass.Event;
            if (referenced.Contains(tag.FullName))
                tag.Scan = ScanClass.Slow;
            if (profile.IsCriticalTag(tag.Name))
                tag.Scan = ScanClass.Normal;
        }
    }

    private static GenerationSummary BuildSummary(
        Project project,
        TagImportResult import,
        IReadOnlyList<string> missingTags,
        int prunedTagCount,
        IProjectGenerationProfile profile)
    {
        var tags = project.AllTags.ToList();
        return new GenerationSummary
        {
            ProjectName = project.Name,
            ProfileName = profile.Name,
            SourceRows = import.SourceRows,
            TagCount = tags.Count,
            PrunedTagCount = prunedTagCount,
            AlarmTagCount = import.AlarmTags,
            ExpandedArrayGroups = import.ExpandedArrays,
            ExpandedWordArrayGroups = import.ExpandedWordArrays,
            ExpandedPackedBitGroups = import.ExpandedPackedBits,
            SkippedCount = import.Skipped.Count,
            MalformedRows = import.MalformedRows,
            AlarmCount = project.AllAlarms.Count(),
            RecipeGroupCount = project.Recipes.Count,
            ScreenCount = project.Screens.Count,
            NormalScanCount = tags.Count(t => t.Scan == ScanClass.Normal),
            SlowScanCount = tags.Count(t => t.Scan == ScanClass.Slow),
            EventScanCount = tags.Count(t => t.Scan == ScanClass.Event),
            MissingTagCount = missingTags.Count,
            SkippedByCategory = import.SkippedByCategory,
            AddressPrefixCounts = tags
                .GroupBy(t => PrefixOf(t.Address), StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal)
        };
    }

    private static List<ImportedTag> Deduplicate(TagImportResult import)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportedTag>();
        foreach (var tag in import.Tags)
        {
            var key = $"{tag.Group}.{tag.Name}";
            if (!seen.Add(key))
            {
                import.Skipped.Add(new SkippedVariable
                {
                    Name = tag.Name,
                    AbsoluteAddress = tag.AbsoluteAddress,
                    BitWidth = tag.BitWidth,
                    Reason = "同名变量重复，已保留第一条",
                    Category = SkipCategories.Other
                });
                continue;
            }
            result.Add(tag);
        }
        return result;
    }

    private static string ResolveOutputPath(
        string? requestedPath,
        string fallbackPath,
        string configDirectory,
        string description)
    {
        var path = string.IsNullOrWhiteSpace(requestedPath) ? fallbackPath : requestedPath;
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException($"未指定{description}（配置或请求必须提供输出路径）");

        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(configDirectory, path));
    }

    private static string? ResolveOptionalPath(string? path, string configDirectory)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(configDirectory, path));
    }

    private static string PrefixOf(string address)
    {
        var text = address.Trim();
        var index = 0;
        while (index < text.Length && char.IsLetter(text[index])) index++;
        return index > 0 ? text[..index] : text;
    }

    private sealed record BuiltProject(
        Project Project,
        IReadOnlyList<string> MissingTags,
        int PrunedTagCount);
}
