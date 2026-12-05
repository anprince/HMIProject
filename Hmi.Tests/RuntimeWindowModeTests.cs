using Hmi.Core;
using Hmi.Storage;
using Hmi.Studio.ViewModels;

namespace Hmi.Tests;

/// <summary>
/// 运行端标题栏开关（RuntimeSettings.ShowTitleBar）的存取契约：
/// 默认 true 保持旧工程行为；关掉后必须能随工程保存/加载，并且 Studio 系统设置不能漏掉该字段。
/// </summary>
public class RuntimeWindowModeTests
{
    [Fact]
    public void RuntimeSettings_ShowTitleBar_DefaultsToTrue()
    {
        Assert.True(new RuntimeSettings().ShowTitleBar);
    }

    [Fact]
    public async Task Project_ShowTitleBar_RoundTripsThroughFolderMode()
    {
        var project = new Project { Name = "WindowMode" };
        project.Runtime.ShowTitleBar = false;

        var service = new ProjectService();
        var dir = Path.Combine(Path.GetTempPath(), $"HmiTest_{Guid.NewGuid():N}");

        try
        {
            await service.SaveAsync(project, dir);

            var json = await File.ReadAllTextAsync(Path.Combine(dir, "project.json"));
            Assert.Contains("\"showTitleBar\": false", json, StringComparison.Ordinal);

            var loaded = await service.LoadAsync(dir);
            Assert.False(loaded.Runtime.ShowTitleBar);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SystemSettingsViewModel_PreservesShowTitleBar()
    {
        var original = new RuntimeSettings
        {
            ShowTitleBar = false,
            ModbusPro = new ModbusProSettings(),
        };

        var vm = new SystemSettingsViewModel();
        vm.LoadFrom(original, "P", null);
        Assert.False(vm.ShowTitleBar);

        var built = vm.BuildRuntimeSettings();
        Assert.False(built.ShowTitleBar);
    }
}
