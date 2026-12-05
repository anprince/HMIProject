using Hmi.Controls;
using Hmi.Core;
using Hmi.ProjectDoctor;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 离线升级工具（Hmi.ProjectDoctor）的确定性规则回归。
/// 这些用例保证"兼容知识搬进工具"之后确实还能用，而不是搬丢了。
/// </summary>
public class ProjectDoctorTests
{
    private static async Task<string> CreateProbeFolderAsync(Action<Project>? configure = null)
    {
        var project = new Project { Name = "DoctorProbe" };
        var screen = new Screen { Name = "Main", ScreenNumber = 1 };
        screen.Widgets.Add(new ScrollLabelWidget { Name = "S1", Text = "滚动" });
        project.Screens.Add(screen);
        project.Devices.Add(new DeviceConfig
        {
            Id = "plc-easy",
            Name = "汇川 Easy",
            PlcType = PlcType.Inovance,
            Port = 12939,
        });

        configure?.Invoke(project);

        var dir = Path.Combine(Path.GetTempPath(), $"hmidoctor_{Guid.NewGuid():N}");
        await new ProjectService().SaveAsync(project, dir);
        return dir;
    }

    private static async Task PatchAsync(string jsonPath, string from, string to)
    {
        var json = await File.ReadAllTextAsync(jsonPath);
        var patched = json.Replace(from, to);
        Assert.NotEqual(json, patched);
        await File.WriteAllTextAsync(jsonPath, patched);
    }

    [Fact]
    public async Task Fix_RenamesLegacyWidgetType_AndDropsObsoleteField()
    {
        var dir = await CreateProbeFolderAsync();
        var output = Path.Combine(dir, "upgraded.hproj");
        try
        {
            var jsonPath = Path.Combine(dir, ProjectPackage.ProjectEntry);

            // 伪造旧格式：控件用旧鉴别名 + 设备带已删除字段 + 旧 options 键
            var json = await File.ReadAllTextAsync(jsonPath);
            var patched = json
                .Replace("\"$type\": \"ScrollLabel\"", "\"$type\": \"ScrollText\"")
                .Replace("\"plcType\": 1,", "\"plcType\": 1,\n    \"retryCount\": 3,");
            Assert.NotEqual(json, patched);
            await File.WriteAllTextAsync(jsonPath, patched);

            var outcome = await ProjectDiagnoser.FixAsync(dir, output, inPlace: false);

            Assert.True(outcome.Written, outcome.Error);
            Assert.True(File.Exists(output));
            Assert.Contains(outcome.Changes, c => c.Contains("ScrollText") && c.Contains("ScrollLabel"));
            Assert.Contains(outcome.Changes, c => c.Contains("retryCount"));

            // 产物必须能被严格加载
            var reloaded = await new ProjectService().TryLoadAsync(output);
            Assert.True(reloaded.Success, reloaded.Report?.ToSummaryText());
            var widget = Assert.Single(reloaded.Project!.Screens[0].Widgets);
            Assert.IsType<ScrollLabelWidget>(widget);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Fix_MigratesInovanceLegacyOptions_ToTypedFields()
    {
        var dir = await CreateProbeFolderAsync(project =>
        {
            // 真实旧工程就是这个形态：协议/系列只写在 options 自由字段里
            project.Devices[0].Options["Series"] = "Easy";
            project.Devices[0].Options["Protocol"] = "InovanceEasyNet";
        });
        var output = Path.Combine(dir, "upgraded.hproj");
        try
        {
            var outcome = await ProjectDiagnoser.FixAsync(dir, output, inPlace: false);

            Assert.True(outcome.Written, outcome.Error);
            var reloaded = await new ProjectService().TryLoadAsync(output);
            Assert.True(reloaded.Success, reloaded.Report?.ToSummaryText());

            var device = Assert.Single(reloaded.Project!.Devices);
            Assert.Equal(InovanceProtocol.InovanceEasyNet, device.InovanceProtocol);
            Assert.Equal("Easy", device.InovanceSeries);
            Assert.False(device.Options.ContainsKey("Series"));
            Assert.False(device.Options.ContainsKey("Protocol"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Fix_RefusesToWrite_WhenBlockingIssuesRemain()
    {
        var dir = await CreateProbeFolderAsync();
        var output = Path.Combine(dir, "upgraded.hproj");
        try
        {
            var jsonPath = Path.Combine(dir, ProjectPackage.ProjectEntry);
            await PatchAsync(jsonPath,
                "\"$type\": \"ScrollLabel\",",
                "\"$type\": \"ScrollLabel\",\n    \"bogusField\": 42,");

            var outcome = await ProjectDiagnoser.FixAsync(dir, output, inPlace: false);

            Assert.False(outcome.Written);
            Assert.NotNull(outcome.Error);
            Assert.False(File.Exists(output));   // 一个字节都不许写出去
            Assert.Contains(outcome.Report.Issues, i => i.Code == ProjectFormatCodes.UnmappedProperty);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Fix_InPlace_KeepsBackupOfOriginal()
    {
        var dir = await CreateProbeFolderAsync();
        var package = Path.Combine(dir, "probe.hproj");
        try
        {
            var jsonPath = Path.Combine(dir, ProjectPackage.ProjectEntry);
            // 版本号取常量，格式升版时不会静默失效
            await PatchAsync(jsonPath, $"\"schemaVersion\": {Project.CurrentFormatVersion}", "\"schemaVersion\": 1");

            await ProjectPackage.PackDirectoryAsync(dir, package);
            File.Delete(Path.Combine(dir, ProjectPackage.ProjectEntry));

            var outcome = await ProjectDiagnoser.FixAsync(package, null, inPlace: true);

            Assert.True(outcome.Written, outcome.Error);
            Assert.True(File.Exists(package + ".bak"));
            Assert.Equal(package, outcome.OutputPath);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
