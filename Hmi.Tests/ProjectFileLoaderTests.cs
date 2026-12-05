using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

public class ProjectFileLoaderTests
{
    private static Project NewProjectWithWidget()
    {
        var project = new Project { Name = "LoaderProbe" };
        var screen = new Screen { Name = "Main", ScreenNumber = 1 };
        screen.Widgets.Add(new TextLabelWidget { Name = "标题", Text = "Hello", X = 10, Y = 20 });
        project.Screens.Add(screen);
        return project;
    }

    [Fact]
    public async Task LoadAsync_Folder_RestoresWidgetsWithConcreteType()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmiload_{Guid.NewGuid():N}");
        try
        {
            await new ProjectService().SaveAsync(NewProjectWithWidget(), dir);

            var loaded = await ProjectFileLoader.LoadAsync(dir);

            var screen = Assert.Single(loaded.Screens);
            var label = Assert.IsType<TextLabelWidget>(Assert.Single(screen.Widgets));
            Assert.Equal("Hello", label.Text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task LoadAsync_HprojPackage_RestoresWidgets()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmiload_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "probe.hproj");
        try
        {
            await new ProjectService().SaveAsync(NewProjectWithWidget(), file);

            var loaded = await ProjectFileLoader.LoadAsync(file);

            Assert.Single(Assert.Single(loaded.Screens).Widgets);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    /// <summary>
    /// 严格加载的核心行为：工程里出现当前模型不认识的字段（例如已删除的"默认底层/上层画面"）
    /// 必须**拒绝打开**并指出确切位置，而不是静默丢弃后返回一个缺字段的工程。
    /// 旧格式的转换职责在离线工具 Hmi.ProjectDoctor，运行时不保留兼容分支。
    /// </summary>
    [Fact]
    public async Task LoadAsync_Folder_RejectsRemovedProjectDefaultLayerFields()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmiload_{Guid.NewGuid():N}");
        try
        {
            await new ProjectService().SaveAsync(NewProjectWithWidget(), dir);

            // 伪造旧版工程文件：往 runtime 里塞回两个已删除的字段
            var jsonPath = Path.Combine(dir, "project.json");
            var json = await File.ReadAllTextAsync(jsonPath);
            var patched = json.Replace("\"runtime\": {",
                "\"runtime\": {\n    \"defaultBottomScreenId\": \"nav\",\n    \"defaultTopScreenId\": null,");
            Assert.NotEqual(json, patched);   // 防止注入点失效导致用例变成空跑
            await File.WriteAllTextAsync(jsonPath, patched);

            var ex = await Assert.ThrowsAsync<ProjectFormatException>(
                () => new ProjectService().LoadAsync(dir));

            Assert.True(ex.Report.HasBlocking);
            Assert.Contains(ex.Report.Issues,
                i => i.Code == ProjectFormatCodes.UnmappedProperty && i.JsonPath == "runtime.defaultBottomScreenId");
            Assert.Contains(ex.Report.Issues,
                i => i.Code == ProjectFormatCodes.UnmappedProperty && i.JsonPath == "runtime.defaultTopScreenId");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    /// <summary>
    /// 版本号只警告不拦截：结构兼容时，schemaVersion 落后也应照常打开，
    /// 只留一条 SCHEMA_VERSION_MISMATCH 警告（保存时自动升级版本号）。
    /// </summary>
    [Fact]
    public async Task LoadAsync_Folder_OldSchemaVersionButCompatible_LoadsWithWarning()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmiload_{Guid.NewGuid():N}");
        try
        {
            await new ProjectService().SaveAsync(NewProjectWithWidget(), dir);

            var jsonPath = Path.Combine(dir, "project.json");
            var json = await File.ReadAllTextAsync(jsonPath);
            var patched = json.Replace(
                $"\"schemaVersion\": {Project.CurrentFormatVersion}",
                "\"schemaVersion\": 1");
            Assert.NotEqual(json, patched);
            await File.WriteAllTextAsync(jsonPath, patched);

            var result = await new ProjectService().TryLoadAsync(dir);

            Assert.True(result.Success);
            Assert.False(result.HasBlocking);
            var warning = Assert.Single(result.Report!.Issues);
            Assert.Equal(ProjectFormatCodes.SchemaVersionMismatch, warning.Code);
            Assert.Equal(IssueSeverity.Warning, warning.Severity);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task LoadAsync_MissingPath_ThrowsFileNotFound()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"nope_{Guid.NewGuid():N}");
        await Assert.ThrowsAsync<FileNotFoundException>(() => ProjectFileLoader.LoadAsync(missing));
    }

    [Fact]
    public async Task LoadAsync_EmptyPath_ThrowsArgument()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ProjectFileLoader.LoadAsync("   "));
    }
}
