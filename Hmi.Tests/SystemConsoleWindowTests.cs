using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Runtime.Views;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 运行端「系统设置」窗口的冒烟测试：XAML 必须能在没有 App 级资源的环境下解析
/// （模板/本地样式自包含），四个页签与底部退出按钮都要真实生成。
/// </summary>
public class SystemConsoleWindowTests
{
    [Fact]
    public void SystemSettingsWindow_LoadsAndBuildsAllTabs()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var auth = new AuthService();
                var project = new Project { Name = "Smoke" };
                project.Runtime.ShowTitleBar = false;

                var dlg = new SystemConsoleWindow(
                    project,
                    new DeviceManager(),
                    new DefaultDriverFactory(),
                    new ProjectService(),
                    null,
                    auth,
                    new LocalizationService(new ResourceManager()),
                    getTitleBarVisible: () => false,
                    setTitleBarVisible: _ => { });

                var tabs = Assert.IsType<TabControl>(dlg.FindName("Tabs"));
                Assert.Equal(4, tabs.Items.Count);

                var titleBarCheck = Assert.IsType<CheckBox>(dlg.FindName("TitleBarCheck"));
                Assert.False(titleBarCheck.IsChecked ?? true);
                Assert.NotNull(dlg.FindName("ExitBtn"));
                Assert.NotNull(dlg.FindName("ApplyBtn"));

                // 走一遍布局，确保模板与资源在无 App 资源的环境下也能展开
                dlg.Measure(new Size(720, 520));
                dlg.Arrange(new Rect(0, 0, 720, 520));
                dlg.UpdateLayout();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }
}
