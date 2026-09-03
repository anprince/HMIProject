using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>变量分组容器（TagGroup）+ Project.AllTags 展平 + CSV 分组导入导出的测试</summary>
public class TagGroupTests
{
    private static TagGroup CreateGroup(string name, params (string Name, string Device)[] tags) =>
        new()
        {
            Name = name,
            Tags = tags.Select(t => new Tag { Name = t.Name, DeviceId = t.Device, Address = "D0", DataType = DataType.Int16 }).ToList()
        };

    [Fact]
    public void TagGroup_Container_HoldsTags()
    {
        var group = CreateGroup("开关量", ("Motor_Run", "PLC1"), ("Motor_Stop", "PLC1"));

        Assert.Equal("开关量", group.Name);
        Assert.Equal(2, group.Tags.Count);
        Assert.Equal("Motor_Run", group.Tags[0].Name);
    }

    [Fact]
    public void AllTags_Flattens_AcrossGroups()
    {
        var project = new Project();
        project.TagGroups.Add(CreateGroup("A", ("T1", "D1"), ("T2", "D1")));
        project.TagGroups.Add(CreateGroup("B", ("T3", "D2")));

        var all = project.AllTags.ToList();
        Assert.Equal(3, all.Count);
        Assert.Equal(new[] { "T1", "T2", "T3" }, all.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void AllTags_EmptyGroups_YieldsEmpty()
    {
        var project = new Project();
        Assert.Empty(project.AllTags);
    }

    [Fact]
    public void FillTagGroupNames_SetsGroupName_And_FullName()
    {
        var project = new Project();
        project.TagGroups.Add(CreateGroup("IO", ("Start", "D1"), ("Stop", "D1")));
        project.TagGroups.Add(CreateGroup("MOTOR", ("Start", "D2"))); // 跨组同名允许

        project.FillTagGroupNames();

        var ioStart = project.TagGroups[0].Tags[0];
        Assert.Equal("IO", ioStart.GroupName);
        Assert.Equal("IO.Start", ioStart.FullName);

        var motorStart = project.TagGroups[1].Tags[0];
        Assert.Equal("MOTOR", motorStart.GroupName);
        Assert.Equal("MOTOR.Start", motorStart.FullName);

        // 跨组同名 → FullName 仍然全局唯一
        Assert.NotEqual(ioStart.FullName, motorStart.FullName);
    }

    [Fact]
    public void FillTagGroupNames_Is_Idempotent()
    {
        var project = new Project();
        project.TagGroups.Add(CreateGroup("G", ("T1", "D1")));

        project.FillTagGroupNames();
        project.FillTagGroupNames();

        Assert.Equal("G", project.TagGroups[0].Tags[0].GroupName);
        Assert.Equal("G.T1", project.TagGroups[0].Tags[0].FullName);
    }

    [Fact]
    public void TagItem_FromGroup_Produces_FullName()
    {
        var group = CreateGroup("IO", ("Start", "D1"), ("Stop", "D1"));
        var items = TagItem.FromGroup(group).ToList();

        Assert.Equal(2, items.Count);
        Assert.Equal("IO.Start", items[0].FullName);
        Assert.Equal("IO.Start", items[0].DisplayName);
        Assert.Equal("IO.Stop", items[1].FullName);
    }

    [Fact]
    public void TagItem_FindByFullName_Locates_MatchingItem()
    {
        var group = CreateGroup("IO", ("Start", "D1"), ("Stop", "D1"));
        var items = TagItem.FromGroup(group).ToList();

        var found = TagItem.FindByFullName(items, "IO.Start");
        Assert.NotNull(found);
        Assert.Equal("Start", found!.TagName);

        Assert.Null(TagItem.FindByFullName(items, "MOTOR.Start"));
        Assert.Null(TagItem.FindByFullName(items, null));
    }

    [Fact]
    public void ExportTagsToCsv_IncludesGroupNameColumn()
    {
        var groups = new List<TagGroup>
        {
            CreateGroup("过程量", ("Temp", "PLC1"), ("Pressure", "PLC1")),
            CreateGroup("开关量", ("Run", "PLC2"))
        };

        var csv = ExcelExportService.ExportTagsToCsv(groups);
        var lines = csv.Trim().Split('\n');

        Assert.True(lines[0].StartsWith("GroupName,"), "表头应包含 GroupName 列");
        Assert.Equal(4, lines.Length); // header + 3 tag rows
        Assert.Contains("过程量", csv);
        Assert.Contains("开关量", csv);
    }

    [Fact]
    public void ImportTagsFromCsv_GroupsByGroupName()
    {
        var csv = "GroupName,Name,DeviceId,DataType,Address,Scan,Scale,Offset,Unit,Comment\n" +
                  "\"过程量\",\"Temp\",\"PLC1\",Double,D0,Normal,1,0,\"°C\",\"温度\"\n" +
                  "\"开关量\",\"Run\",\"PLC2\",Bool,M0.0,Fast,1,0,,\n";

        var groups = ExcelExportService.ImportTagsFromCsv(csv);

        Assert.Equal(2, groups.Count);
        var process = groups.Single(g => g.Name == "过程量");
        Assert.Single(process.Tags);
        Assert.Equal("Temp", process.Tags[0].Name);
        Assert.Equal("°C", process.Tags[0].Unit);
        Assert.Single(groups.Single(g => g.Name == "开关量").Tags);
    }

    [Fact]
    public void ImportTagsFromCsv_EmptyGroupName_GoesToDefaultGroup()
    {
        // 兼容旧格式：无 GroupName 列（parts[0]=Name）
        var csv = "Name,DeviceId,DataType,Address,Scan,Scale,Offset,Unit,Comment\n" +
                  "\"T1\",\"PLC1\",Int16,D100,Normal,1,0,,\n";

        var groups = ExcelExportService.ImportTagsFromCsv(csv);

        var group = Assert.Single(groups);
        Assert.Equal(ExcelExportService.DefaultGroupName, group.Name);
        Assert.Equal("T1", group.Tags[0].Name);
    }

    [Fact]
    public void ImportExport_RoundTrip_PreservesGroups()
    {
        var original = new List<TagGroup>
        {
            CreateGroup("过程量", ("Temp", "PLC1"), ("Pressure", "PLC1")),
            CreateGroup("开关量", ("Run", "PLC2"))
        };

        var csv = ExcelExportService.ExportTagsToCsv(original);
        var restored = ExcelExportService.ImportTagsFromCsv(csv);

        Assert.Equal(original.Count, restored.Count);
        var process = restored.Single(g => g.Name == "过程量");
        Assert.Equal(2, process.Tags.Count);
        Assert.Equal(new[] { "Temp", "Pressure" }, process.Tags.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void SaveTagsToCsv_WritesGroupedCsv_ToFile()
    {
        var groups = new List<TagGroup> { CreateGroup("默认分组", ("T1", "D1")) };
        var dir = Path.Combine(Path.GetTempPath(), $"HmiTagGroup_{Guid.NewGuid():N}");

        try
        {
            var path = ExcelExportService.SaveTagsToCsv(groups, dir);
            Assert.True(File.Exists(path));
            var content = File.ReadAllText(path);
            Assert.Contains("默认分组", content);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
