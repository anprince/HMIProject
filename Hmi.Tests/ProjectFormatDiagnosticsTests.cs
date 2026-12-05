using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 严格加载与结构化诊断的回归。这里断言的不是"能不能打开"，而是
/// **打不开时能不能说清楚**——诊断里的 code / jsonPath 是升级工具与 AI 的唯一输入。
/// </summary>
public class ProjectFormatDiagnosticsTests
{
    private static async Task<(string Dir, string JsonPath)> SaveProbeAsync(Action<Project>? configure = null)
    {
        var project = new Project { Name = "DiagProbe" };
        var screen = new Screen { Name = "Main", ScreenNumber = 1 };
        screen.Widgets.Add(new TextLabelWidget { Name = "T1", Text = "Hello", X = 10, Y = 20 });
        project.Screens.Add(screen);

        configure?.Invoke(project);

        var dir = Path.Combine(Path.GetTempPath(), $"hmidiag_{Guid.NewGuid():N}");
        await new ProjectService().SaveAsync(project, dir);
        return (dir, Path.Combine(dir, "project.json"));
    }

    private static async Task<string> PatchAsync(string jsonPath, string from, string to)
    {
        var json = await File.ReadAllTextAsync(jsonPath);
        var patched = json.Replace(from, to);
        Assert.NotEqual(json, patched);   // 防止注入点失效后用例变成空跑
        await File.WriteAllTextAsync(jsonPath, patched);
        return patched;
    }

    [Fact]
    public async Task UnknownWidgetType_IsRejectedWithExactPath()
    {
        var (dir, jsonPath) = await SaveProbeAsync();
        try
        {
            await PatchAsync(jsonPath, "\"$type\": \"TextLabel\"", "\"$type\": \"BogusWidget\"");

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.False(result.Success);
            var issue = Assert.Single(result.Report!.Issues.Where(i => i.Code == ProjectFormatCodes.UnknownWidgetType));
            Assert.Equal("screens[0].widgets[0].$type", issue.JsonPath);
            Assert.Equal("BogusWidget", issue.Actual);
            Assert.Equal(IssueSeverity.Error, issue.Severity);
            Assert.Equal(IssueFixKind.NeedsAiRewrite, issue.FixKind);
            Assert.False(string.IsNullOrEmpty(issue.ScreenId));   // 画面归属必须带出来
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task UnmappedProperty_IsRejectedWithExactPath()
    {
        var (dir, jsonPath) = await SaveProbeAsync();
        try
        {
            await PatchAsync(jsonPath,
                "\"$type\": \"TextLabel\",",
                "\"$type\": \"TextLabel\",\n    \"bogusField\": 42,");

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.False(result.Success);
            Assert.Contains(result.Report!.Issues,
                i => i.Code == ProjectFormatCodes.UnmappedProperty
                     && i.JsonPath == "screens[0].widgets[0].bogusField");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task MissingTypeDiscriminator_IsRejected()
    {
        var (dir, jsonPath) = await SaveProbeAsync();
        try
        {
            await PatchAsync(jsonPath, "\"$type\": \"TextLabel\",", "");

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.False(result.Success);
            Assert.Contains(result.Report!.Issues,
                i => i.Code == ProjectFormatCodes.MissingTypeDiscriminator
                     && i.JsonPath == "screens[0].widgets[0].$type");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task TruncatedJson_ReportsInvalidJson()
    {
        var (dir, jsonPath) = await SaveProbeAsync();
        try
        {
            var json = await File.ReadAllTextAsync(jsonPath);
            await File.WriteAllTextAsync(jsonPath, json[..(json.Length / 2)]);

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.False(result.Success);
            Assert.Contains(result.Report!.Issues, i => i.Code == ProjectFormatCodes.InvalidJson);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task NullWidgetList_IsRejectedAsMissingRequired()
    {
        var (dir, jsonPath) = await SaveProbeAsync(p => p.Screens[0].Widgets.Clear());
        try
        {
            // 显式 null 不会触发"未知成员"，但加载后必然空引用——必须补一道不变量检查
            await PatchAsync(jsonPath, "\"widgets\": []", "\"widgets\": null");

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.False(result.Success);
            Assert.Contains(result.Report!.Issues,
                i => i.Code == ProjectFormatCodes.MissingRequired && i.JsonPath.StartsWith("screens[0].widgets"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task HprojPackage_IsDiagnosedTheSameWayAsFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmidiag_{Guid.NewGuid():N}");
        var file = Path.Combine(dir, "probe.hproj");
        try
        {
            var project = new Project { Name = "PkgProbe" };
            var screen = new Screen { Name = "Main", ScreenNumber = 1 };
            screen.Widgets.Add(new TextLabelWidget { Text = "Hello" });
            project.Screens.Add(screen);
            await new ProjectService().SaveAsync(project, file);

            // 直接改包内 project.json：解包 → 改 → 重打包
            var work = ProjectPackage.CreateTempDirectory("HmiTest_Patch");
            try
            {
                ProjectPackage.ExtractToDirectory(file, work);
                var jsonPath = Path.Combine(work, ProjectPackage.ProjectEntry);
                var json = await File.ReadAllTextAsync(jsonPath);
                await File.WriteAllTextAsync(jsonPath,
                    json.Replace("\"$type\": \"TextLabel\"", "\"$type\": \"GhostWidget\""));
                File.Delete(file);
                await ProjectPackage.PackDirectoryAsync(work, file);
            }
            finally { try { Directory.Delete(work, true); } catch { } }

            var result = await new ProjectService().TryLoadAsync(file);

            Assert.False(result.Success);
            Assert.Contains(result.Report!.Issues, i => i.Code == ProjectFormatCodes.UnknownWidgetType);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RoundTrip_TupleFieldsAndColors_SurviveStrictLoad()
    {
        // 元组字段（ValueTuple 的 Item1..3 是 public field，靠 IncludeFields 才能往返）
        // 与自定义 ColorArgb 转换器在严格模式下都不能被误判
        var project = new Project { Name = "StrictRoundTrip" };
        var screen = new Screen { Name = "Main", ScreenNumber = 1 };
        var lamp = new NumStateLampWidget();
        lamp.Thresholds.Add((0, 50, ColorArgb.Red));
        lamp.Thresholds.Add((50, 100, ColorArgb.Green));
        screen.Widgets.Add(lamp);
        var stateImage = new StateImageWidget();
        stateImage.States.Add((1, "a.png"));
        screen.Widgets.Add(stateImage);
        project.Screens.Add(screen);

        var dir = Path.Combine(Path.GetTempPath(), $"hmiround_{Guid.NewGuid():N}");
        try
        {
            var service = new ProjectService();
            await service.SaveAsync(project, dir);

            var result = await service.TryLoadAsync(dir);
            Assert.True(result.Success, result.Report?.ToSummaryText() ?? "加载失败");
            var loaded = result.Project!;

            var loadedLamp = Assert.IsType<NumStateLampWidget>(loaded.Screens[0].Widgets[0]);
            Assert.Equal(2, loadedLamp.Thresholds.Count);
            Assert.Equal(50, loadedLamp.Thresholds[0].Max);
            Assert.Equal(ColorArgb.Red, loadedLamp.Thresholds[0].Color);
            Assert.Equal(ColorArgb.Green, loadedLamp.Thresholds[1].Color);

            var loadedState = Assert.IsType<StateImageWidget>(loaded.Screens[0].Widgets[1]);
            Assert.Single(loadedState.States);
            Assert.Equal("a.png", loadedState.States[0].Image);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void RedactJson_MasksApiKey()
    {
        const string json = """
            {"runtime":{"agentSettings":{"endpoint":"https://example/v1","apiKey":"sk-should-not-leak"}}}
            """;

        var redacted = ProjectRedaction.RedactJson(json);

        Assert.DoesNotContain("sk-should-not-leak", redacted);
        Assert.Contains(ProjectRedaction.Mask, redacted);
        Assert.Contains("https://example/v1", redacted);   // 非敏感值保持不变
    }

    [Fact]
    public void ReportRedacted_MasksSensitiveIssueValues()
    {
        var report = new ProjectFormatReport { ProjectPath = @"C:\secret\dir\proj.hproj" };
        report.Add(new ProjectFormatIssue
        {
            Code = ProjectFormatCodes.UnmappedProperty,
            Severity = IssueSeverity.Error,
            JsonPath = "runtime.agentSettings.apiKey",
            Actual = "sk-should-not-leak",
            Message = "字段不属于当前模型",
        });

        var redacted = report.Redacted();

        Assert.Equal("proj.hproj", redacted.ProjectPath);   // 只留文件名
        Assert.Equal(ProjectRedaction.Mask, redacted.Issues[0].Actual);
        Assert.DoesNotContain("sk-should-not-leak", redacted.ToJson());
    }
}
