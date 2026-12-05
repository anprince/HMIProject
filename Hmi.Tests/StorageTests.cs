using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

public class StorageTests
{
    [Fact]
    public async Task RoundTrip_Folder_SavesAndLoadsProject()
    {
        var project = CreateSampleProject();
        var service = new ProjectService();
        var dir = Path.Combine(Path.GetTempPath(), $"HmiTest_{Guid.NewGuid():N}");

        try
        {
            await service.SaveAsync(project, dir);
            Assert.True(File.Exists(Path.Combine(dir, "project.json")));

            var loaded = await service.LoadAsync(dir);
            Assert.Equal("TestProj", loaded.Name);
            Assert.Equal(Project.CurrentFormatVersion, loaded.SchemaVersion);
            Assert.Single(loaded.TagGroups);
            Assert.Single(loaded.AllTags);
            Assert.Single(loaded.Devices);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task RoundTrip_Hproj_SavesAndLoadsPackage()
    {
        var project = CreateSampleProject();
        var service = new ProjectService();
        var file = Path.Combine(Path.GetTempPath(), $"HmiTest_{Guid.NewGuid():N}.hproj");

        try
        {
            await service.SaveAsync(project, file);
            Assert.True(File.Exists(file));

            var loaded = await service.LoadAsync(file);
            Assert.Equal("TestProj", loaded.Name);
            Assert.Equal(Project.CurrentFormatVersion, loaded.SchemaVersion);
        }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }



    [Fact]
    public async Task RoundTrip_ComplexProject_PreservesObjectGraph()
    {
        var project = CreateComplexProject();
        var service = new ProjectService();
        var dir = Path.Combine(Path.GetTempPath(), $"HmiTest_{Guid.NewGuid():N}");

        try
        {
            // Save as folder
            await service.SaveAsync(project, dir);

            // Save as hproj
            var hproj = dir + ".hproj";
            await service.SaveAsync(project, hproj);

            // Load from folder
            var fromFolder = await service.LoadAsync(dir);
            AssertComplexProject(fromFolder);

            // Load from hproj
            var fromHproj = await service.LoadAsync(hproj);
            AssertComplexProject(fromHproj);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static Project CreateComplexProject()
    {
        return new Project
        {
            Name = "ComplexProj",
            Author = "Test Author",
            BaseResolution = new SizeD(1280, 800),
            DefaultLanguage = "en",
            Devices =
            {
                new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp, Host = "192.168.1.10", Port = 502, TimeoutMs = 5000 },
                new DeviceConfig { Id = "PLC2", PlcType = PlcType.Siemens, Host = "192.168.1.20", TimeoutMs = 3000 }
            },
            TagGroups =
            {
                new TagGroup
                {
                    Name = "过程量",
                    Tags =
                    {
                        new Tag { Name = "Temp", DeviceId = "PLC1", Address = "D0", DataType = DataType.Double, Access = AccessMode.ReadOnly, Scan = ScanClass.Fast, Scale = 0.1, Offset = 0, Unit = "°C", Comment = "温度传感器" },
                        new Tag { Name = "Pressure", DeviceId = "PLC1", Address = "D2", DataType = DataType.Double, Scan = ScanClass.Normal }
                    }
                },
                new TagGroup
                {
                    Name = "开关量",
                    Tags =
                    {
                        new Tag { Name = "Motor_Run", DeviceId = "PLC2", Address = "M0.0", DataType = DataType.Bool, Scan = ScanClass.Fast }
                    }
                }
            },
            Screens =
            {
                new Screen { Name = "Main", Width = 1280, Height = 800 },
                new Screen { Name = "Alarms", Width = 800, Height = 600 }
            },
            AlarmGroups =
            {
                new AlarmGroup
                {
                    Name = "默认报警组",
                    Alarms =
                    {
                        new AlarmDef { Id = "A1", TagName = "Temp", Condition = CompareOp.Greater, Threshold = 80, Message = "Over temperature", Priority = 5 }
                    }
                }
            }
        };
    }

    private static void AssertComplexProject(Project p)
    {
        Assert.Equal("ComplexProj", p.Name);
        Assert.Equal("Test Author", p.Author);
        Assert.Equal(new SizeD(1280, 800), p.BaseResolution);
        Assert.Equal("en", p.DefaultLanguage);
        Assert.Equal(2, p.Devices.Count);
        Assert.Equal(2, p.TagGroups.Count);
        Assert.Equal(3, p.AllTags.Count());
        Assert.Equal(2, p.Screens.Count);
        Assert.Equal("Main", p.Screens[0].Name);
        Assert.Equal(1280, p.Screens[0].Width);
        Assert.Equal(800, p.Screens[0].Height);
        Assert.Equal("Alarms", p.Screens[1].Name);
        Assert.Single(p.AllAlarms);
        Assert.Equal(Project.CurrentFormatVersion, p.SchemaVersion); // current schema version
    }

    private static Project CreateSampleProject()
    {
        return new Project
        {
            Name = "TestProj",
            Author = "Test",
            Devices =
            {
                new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp, Host = "192.168.1.10" }
            },
            TagGroups =
            {
                new TagGroup
                {
                    Name = "默认分组",
                    Tags =
                    {
                        new Tag { Name = "Motor_Run", DeviceId = "PLC1", Address = "D100", DataType = DataType.Int16 }
                    }
                }
            }
        };
    }
}
