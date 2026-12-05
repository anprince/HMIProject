using System.Text;
using System.Text.Json;
using Hmi.Controls;
using Hmi.Core;
using Hmi.ProjectGeneration;
using Hmi.ProjectGeneration.Profiles;
using Hmi.ProjectGeneration.Services;
using Hmi.Storage;
using Hmi.Studio.Services;

namespace Hmi.Tests;

/// <summary>
/// 生成库的端到端测试：用最小 CSV/配置生成工程、打包 .hproj，再通过 ProjectService 读回。
/// 不依赖现场 PLC 表和 D:\WorkNow 资料。
/// </summary>
public sealed class ProjectGenerationTests : IDisposable
{
    private readonly string _root;
    private readonly string _configPath;
    private readonly string _csvPath;
    private readonly string _packagePath;
    private readonly string _folderPath;
    private readonly string _checklistPath;

    public ProjectGenerationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"HmiGenerationTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);

        _csvPath = Path.Combine(_root, "tags.tsv");
        _configPath = Path.Combine(_root, "generation.json");
        _packagePath = Path.Combine(_root, "out", "测试 HMI.hproj");
        _folderPath = Path.Combine(_root, "out-folder");
        _checklistPath = Path.Combine(_root, "out", "address-checklist.md");

        File.WriteAllText(_csvPath, string.Join(Environment.NewLine, new[]
        {
            "StartButton_HMI\t0X100000\t启动按钮\t1",
            "AutoMode\t0X100001\t自动模式\t1",
            "总颗数\t0X405DC0\t总颗数\t16",
            "Alarm_0\t0X100010\t气缸报警\t100",
        }), new UTF8Encoding(false));

        WriteConfig();
        WriteAddressMap();
    }

    [Fact]
    public async Task DryRun_DoesNotWriteAndReturnsSummary()
    {
        var result = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _packagePath,
            DryRun = true
        });

        Assert.Null(result.ProjectPath);
        Assert.False(File.Exists(_packagePath));
        Assert.True(result.Summary.SourceRows >= 4);
        Assert.True(result.Summary.TagCount >= 100);
        Assert.True(result.Summary.ScreenCount > 0);
        Assert.Equal(VietnamScrewProfile.ProfileName, result.Summary.ProfileName);
    }

    [Fact]
    public async Task Generate_WritesHprojAndRoundTrips()
    {
        var result = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _packagePath,
            ChecklistPath = _checklistPath
        });

        Assert.True(File.Exists(_packagePath));
        Assert.True(File.Exists(_checklistPath));
        Assert.Equal(result.Summary.TagCount, result.Project.AllTags.Count());
        Assert.Equal(result.Summary.ScreenCount, result.Project.Screens.Count);
        Assert.Contains("测试 HMI 地址校验清单", File.ReadAllText(_checklistPath));

        var loaded = await new ProjectService().LoadAsync(_packagePath);
        Assert.Equal(result.Project.Name, loaded.Name);
        Assert.Equal(result.Project.Screens.Count, loaded.Screens.Count);
        Assert.Equal(result.Project.AllTags.Count(), loaded.AllTags.Count());
        Assert.Equal("scr-home", loaded.StartScreenId);
        Assert.Equal(result.Project.AllAlarms.Count(), loaded.AllAlarms.Count());
    }

    [Fact]
    public async Task Generate_WritesFolderAndPackageTogether()
    {
        var result = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _folderPath,
            PackagePath = _packagePath,
            WriteChecklist = false
        });

        Assert.True(File.Exists(Path.Combine(_folderPath, "project.json")));
        Assert.True(File.Exists(_packagePath));
        Assert.Equal(_folderPath, result.ProjectPath);
        Assert.Equal(_packagePath, result.PackagePath);
    }

    [Fact]
    public async Task Generate_StatusBarIsOneTopLayerScreenSharedByContentPages()
    {
        var result = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _packagePath
        });

        var screens = result.Project.Screens;
        Assert.Equal(21, screens.Count);

        var bar = Assert.Single(screens, s => s.Id == ScreenBuilder.CommonStatusBarId);
        Assert.Equal("公共状态条", bar.Name);
        Assert.Equal(90, bar.ScreenNumber);
        Assert.Null(bar.BackgroundColor); // 顶层画面必须透明，否则整块盖住主画面
        Assert.Null(bar.BottomScreenId);
        Assert.Null(bar.MiddleScreenId);
        Assert.Null(bar.TopScreenId);

        Assert.Contains(bar.Widgets, w => w.Name == "状态条-主画面");
        Assert.Contains(bar.Widgets, w => w.Name == "状态条-报警");
        Assert.Contains(bar.Widgets, w => w.Name == "状态条-登录");
        Assert.Contains(bar.Widgets, w => w is ClockWidget);

        // 16 张内容页共用这一条；首页自带抬头，91–93 只作中层被引用
        var content = screens.Where(s => s.ScreenNumber is >= 2 and <= 17).ToList();
        Assert.Equal(16, content.Count);
        Assert.All(content, s => Assert.Equal(ScreenBuilder.CommonStatusBarId, s.TopScreenId));
        Assert.Null(Assert.Single(screens, s => s.ScreenNumber == 1).TopScreenId);
        Assert.All(screens.Where(s => s.ScreenNumber is >= 91 and <= 93),
            s => Assert.Null(s.TopScreenId));

        // 状态条控件只存在于公共画面一份（页面内不再各画一条）
        var owners = screens
            .Where(s => s.Widgets.Any(w => w.Name == "状态条-主画面"))
            .Select(s => s.Id)
            .ToList();
        Assert.Equal(new[] { ScreenBuilder.CommonStatusBarId }, owners);
    }

    [Fact]
    public async Task PruneUnreferenced_KeepsOnlyReferencedTags()
    {
        // 追加一条肯定没人引用的变量，确保裁剪确实生效（其余变量被越南螺丝机画面引用）
        File.AppendAllText(_csvPath,
            Environment.NewLine + "BackupCounter\t0X405DD0\t仅用于裁剪测试的未引用变量\t16",
            new UTF8Encoding(false));

        WriteConfig(pruneUnreferenced: false);
        var full = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _packagePath,
            DryRun = true
        });
        Assert.Equal(0, full.Summary.PrunedTagCount);

        WriteConfig(pruneUnreferenced: true);
        var pruned = await new ProjectGenerationService().GenerateAsync(new GenerationRequest
        {
            ConfigPath = _configPath,
            ProjectOutputPath = _packagePath,
            DryRun = true
        });

        Assert.True(pruned.Summary.PrunedTagCount >= 1,
            $"裁剪应至少移除追加的未引用变量（实际 {pruned.Summary.PrunedTagCount}）");
        Assert.Equal(full.Summary.TagCount - pruned.Summary.PrunedTagCount, pruned.Summary.TagCount);
        Assert.Equal(pruned.Summary.TagCount, pruned.Project.AllTags.Count());
        Assert.DoesNotContain(pruned.Project.TagGroups, g => g.Tags.Count == 0);
        // 画面/报警/配方不因裁剪而变化
        Assert.Equal(full.Summary.ScreenCount, pruned.Summary.ScreenCount);
        Assert.Equal(full.Summary.AlarmCount, pruned.Summary.AlarmCount);
        Assert.Equal(full.Summary.RecipeGroupCount, pruned.Summary.RecipeGroupCount);

        // 裁剪后不应再有任何「四类引用都没有」的变量
        var referenced = Screen.GetAllReferencedTagNames(pruned.Project.Screens);
        foreach (var alarm in pruned.Project.AllAlarms)
            if (!string.IsNullOrWhiteSpace(alarm.TagName)) referenced.Add(alarm.TagName);
        foreach (var recipeGroup in pruned.Project.Recipes)
            foreach (var recipe in recipeGroup.Recipes)
                foreach (var field in recipe.Fields)
                    if (!string.IsNullOrWhiteSpace(field.TagName)) referenced.Add(field.TagName);
        foreach (var sampleGroup in pruned.Project.SampleGroups)
            foreach (var tagName in sampleGroup.TagNames)
                if (!string.IsNullOrWhiteSpace(tagName)) referenced.Add(tagName);

        var orphans = pruned.Project.AllTags
            .Where(t => !referenced.Contains(t.FullName))
            .Select(t => t.FullName)
            .ToList();
        Assert.Empty(orphans);
        Assert.DoesNotContain(pruned.Project.AllTags, t => t.Name == "BackupCounter");
    }

    [Fact]
    public void UnknownProfile_IsRejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ProjectGenerationProfileRegistry.Resolve("does-not-exist"));
        Assert.Contains("未知的工程生成 profile", error.Message);
    }

    [Fact]
    public void ResolveGeneratedProjectPath_UsesConfiguredOutputDirectoryAndProjectName()
    {
        var resolved = StudioMcpWriteTools.ResolveGeneratedProjectPath(null, _configPath);

        Assert.Equal(Path.Combine(_root, "out", "测试 HMI.hproj"), resolved);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private void WriteConfig(bool pruneUnreferenced = false)
    {
        var config = new
        {
            source = new
            {
                plcVariableCsv = "tags.tsv",
                hmiVariableCsv = "",
                plcConfigIni = "",
                hmiProjectFile = "",
                alarmTextsJson = ""
            },
            output = new
            {
                projectPath = "out",
                checklistPath = "out/address-checklist.md",
                extractedTextPath = ""
            },
            device = new
            {
                id = "plc-test",
                name = "测试 PLC",
                host = "127.0.0.1",
                port = 502,
                timeoutMs = 3000,
                protocol = "InovanceEasyNet",
                series = "Easy"
            },
            project = new
            {
                name = "测试 HMI",
                width = 1024,
                height = 600,
                startScreenId = "scr-home",
                hmiIp = "127.0.0.1",
                profile = VietnamScrewProfile.ProfileName
            },
            scan = new { @default = "Event", referenced = "Slow", critical = "Normal" },
            alarm = new { expandAlarmArrays = true, includeAxisAlarms = true, maxPerGroup = 100 },
            tags = new { pruneUnreferenced, keepGroups = Array.Empty<string>() },
            axes = Array.Empty<object>(),
            ioComments = new Dictionary<string, string>()
        };

        File.WriteAllText(_configPath,
            JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    private void WriteAddressMap()
    {
        var addressMap = new
        {
            protocol = "InovanceEasyNet",
            bitPrefix = "UB",
            wordPrefix = "UW",
            hexPad = 7,
            manualOverrides = new Dictionary<string, string>(),
            skipAggregatesOverBits = 256,
            expandAlarmArrayElements = 100,
            regions = Array.Empty<object>(),
            arrayTypes = new Dictionary<string, string>(),
            defaultWordArrayType = "Int16",
            expandWordArrays = true,
            maxWordArrayElements = 200,
            expandPackedBits = true,
            maxPackedBitElements = 64
        };

        File.WriteAllText(Path.Combine(_root, "address-map.json"),
            JsonSerializer.Serialize(addressMap, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }
}
