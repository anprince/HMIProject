using Hmi.Core;
using Hmi.Studio.ViewModels;

namespace Hmi.Tests;

/// <summary>
/// 「文件 → 最近打开方案」子菜单的投影规则：顺序、命名、当前工程打勾。
/// 这些规则直接决定菜单里点哪一条、哪一条打勾，错了就是打开到别的工程。
/// </summary>
public class RecentProjectMenuTests
{
    private static RecentProjectInfo Recent(string filePath, string name = "")
        => new() { FilePath = filePath, Name = name, LastOpened = DateTime.Now };

    [Fact]
    public void Build_MarksCurrentProject_IgnoringCaseAndTrailingSeparator()
    {
        var items = RecentProjectMenuBuilder.Build(
            new[] { Recent(@"C:\Proj\A.hproj"), Recent(@"C:\Proj\B.hproj") },
            @"c:\proj\a.hproj");

        Assert.True(items[0].IsCurrent);
        Assert.False(items[1].IsCurrent);
    }

    [Fact]
    public void Build_MatchesDirectoryProjectAndTrimsTrailingSeparator()
    {
        // 开发模式工程是个目录：记录里可能带着尾分隔符，也要认成同一个工程
        var items = RecentProjectMenuBuilder.Build(
            new[] { Recent(@"C:\Proj\DevProject\") },
            @"C:\Proj\DevProject");

        Assert.Single(items);
        Assert.True(items[0].IsCurrent);
        Assert.Equal(@"C:\Proj\DevProject", items[0].FilePath);
    }

    [Fact]
    public void Build_WithoutCurrentPath_MarksNothing()
    {
        var items = RecentProjectMenuBuilder.Build(
            new[] { Recent(@"C:\Proj\A.hproj") },
            null);

        Assert.Single(items);
        Assert.All(items, i => Assert.False(i.IsCurrent));
    }

    [Fact]
    public void Build_KeepsRepositoryOrder_AndDerivesNameFromPath()
    {
        // 仓库已按最近打开倒序给出；显示名一律现算，落盘的 Name 只作兜底（工程改名后不会不同步）
        var items = RecentProjectMenuBuilder.Build(
            new[]
            {
                Recent(@"C:\Proj\Newest.hproj", "StaleName"),
                Recent(@"C:\Proj\Older.hproj"),
            },
            null);

        Assert.Equal(new[] { "Newest", "Older" }, items.Select(i => i.Name));
    }

    [Fact]
    public void Build_SkipsEntriesWithoutPath()
    {
        var items = RecentProjectMenuBuilder.Build(
            new[] { Recent(""), Recent("   "), null!, Recent(@"C:\Proj\A.hproj") },
            null);

        Assert.Single(items);
        Assert.Equal("A", items[0].Name);
    }

    [Fact]
    public void Build_NullInput_ReturnsEmpty()
    {
        Assert.Empty(RecentProjectMenuBuilder.Build(null, @"C:\Proj\A.hproj"));
    }
}
