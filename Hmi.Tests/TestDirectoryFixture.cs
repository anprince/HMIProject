using Hmi.Automation;

namespace Hmi.Tests;

/// <summary>
/// 自动化文件类测试的临时目录夹具。
/// </summary>
/// <remarks>
/// 两个存储的目录覆盖都是**进程级静态状态**，而 xUnit 默认按测试类并行——
/// 因此相关测试类统一声明 <see cref="Collection"/>，彼此串行执行，避免互相改到对方的目录。
/// </remarks>
internal static class TestDirectoryFixture
{
    public const string Collection = "AutomationFiles";

    /// <summary>在临时目录中执行测试体；退出时恢复原目录并尽力清理临时文件。</summary>
    public static void WithTempDirectory(Action<string> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"hmi_auto_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);

        var previousSettings = AutomationSettingsStore.OverrideDirectoryForTest(directory);
        var previousToken = AutomationTokenFile.OverrideDirectoryForTest(directory);

        try
        {
            body(directory);
        }
        finally
        {
            AutomationSettingsStore.OverrideDirectoryForTest(previousSettings);
            AutomationTokenFile.OverrideDirectoryForTest(previousToken);

            try { Directory.Delete(directory, recursive: true); }
            catch { /* best effort：句柄未释放时留给系统临时目录清理 */ }
        }
    }
}
