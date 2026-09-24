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
    /// 兼容性回归：工程级"默认底层/上层画面"字段已删除，但**老工程文件里还留着它**
    /// （真机工程与本机 MCP 验证工程都是当轮写的）。反序列化必须忽略这些已不存在的成员，
    /// 否则老工程会直接打不开——这类"删字段=破坏旧文件"的坑只能靠读写往返测试兜住。
    /// </summary>
    [Fact]
    public async Task LoadAsync_Folder_IgnoresRemovedProjectDefaultLayerFields()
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

            var loaded = await ProjectFileLoader.LoadAsync(dir);

            Assert.Single(Assert.Single(loaded.Screens).Widgets);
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
