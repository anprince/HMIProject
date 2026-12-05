using Hmi.Studio.Services;

namespace Hmi.Tests;

public class StudioMcpProjectPathTests
{
    [Fact]
    public void Resolve_ExplicitHprojPath_UsedAsIs()
    {
        var expected = Path.GetFullPath(@"C:\HMI\越南螺丝机.hproj");

        var actual = StudioMcpWriteTools.ResolveProjectPath(expected, "其他名字", null);

        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void Resolve_DirectoryPath_AppendsProjectNameHproj()
    {
        var dir = Path.GetFullPath(@"C:\HMI\Projects");
        var expected = Path.Combine(dir, "测试工程.hproj");

        var actual = StudioMcpWriteTools.ResolveProjectPath(dir, "测试工程", null);

        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void Resolve_CurrentHproj_UsesItsDirectory()
    {
        var current = Path.GetFullPath(@"C:\HMI\现有工程.hproj");
        var expected = Path.Combine(Path.GetDirectoryName(current)!, "新工程.hproj");

        var actual = StudioMcpWriteTools.ResolveProjectPath(null, "新工程", current);

        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void Resolve_NoCurrent_UsesDocumentsHmiProjects()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "HMIProjects",
            "新工程.hproj");

        var actual = StudioMcpWriteTools.ResolveProjectPath(null, "新工程", null);

        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void Resolve_SanitizesInvalidFileNameChars()
    {
        var actual = StudioMcpWriteTools.ResolveProjectPath(@"C:\HMI", "A/B:C", null);

        Assert.Equal(Path.Combine(Path.GetFullPath(@"C:\HMI"), "A_B_C.hproj"), actual, ignoreCase: true);
    }

    [Fact]
    public void WriteTools_ExposeProjectLifecycleTools()
    {
        var names = typeof(StudioMcpWriteTools)
            .GetMethods()
            .Select(m => m.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("open_project", names);
        Assert.Contains("generate_project_from_config", names);
        Assert.Contains("save_project", names);
    }
}
