using Hmi.Core;

namespace Hmi.Tests;

/// <summary>新建工程工厂——Studio 菜单与 MCP new_project 共用的数据构造</summary>
public class ProjectFactoryTests
{
    [Fact]
    public void CreateNew_ProducesBlankProjectWithThreeDefaultUsers()
    {
        var project = ProjectFactory.CreateNew("  MCP新工程  ", 1280, 800);

        Assert.Equal("MCP新工程", project.Name);
        Assert.Equal(1280, project.BaseResolution.Width);
        Assert.Equal(800, project.BaseResolution.Height);
        Assert.Single(project.Screens);
        Assert.Equal("Screen1", project.Screens[0].Name);
        Assert.Equal(1280, project.Screens[0].Width);
        Assert.Equal(800, project.Screens[0].Height);
        Assert.Equal(new[] { "admin", "eng", "operator" }, project.Users.Select(u => u.Username));
        Assert.Null(UserManager.Validate(project.Users));
        Assert.Contains(project.AlarmGroups, g => g.Name == "默认报警组");
    }

    [Fact]
    public void CreateNew_UsesDefaultResolutionConstants()
    {
        var project = ProjectFactory.CreateNew("P", ProjectFactory.DefaultWidth, ProjectFactory.DefaultHeight);

        Assert.Equal(1024, project.BaseResolution.Width);
        Assert.Equal(768, project.BaseResolution.Height);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateName_RejectsBlank(string? name)
    {
        Assert.NotNull(ProjectFactory.ValidateName(name));
    }

    [Fact]
    public void ValidateName_AcceptsNonBlank()
    {
        Assert.Null(ProjectFactory.ValidateName("工程1"));
    }

    [Theory]
    [InlineData(319, 768, false)]
    [InlineData(4097, 768, false)]
    [InlineData(1024, 239, false)]
    [InlineData(1024, 2161, false)]
    [InlineData(320, 240, true)]
    [InlineData(4096, 2160, true)]
    [InlineData(1024, 768, true)]
    public void ValidateResolution_EnforcesRange(int width, int height, bool expectedValid)
    {
        var error = ProjectFactory.ValidateResolution(width, height);
        Assert.Equal(expectedValid, error == null);
    }
}
