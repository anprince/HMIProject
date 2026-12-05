using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;
using Hmi.Runtime.Views.Controls;
using Hmi.Studio.ViewModels;

namespace Hmi.Tests;

public class KeypadCustomTests
{
    [Fact]
    public void StandardTemplate_HasDisplayAndAllKeys()
    {
        var screen = StandardKeypadTemplate.CreateScreen();
        var keys = screen.Widgets.OfType<FunctionKeyWidget>().ToList();

        Assert.Single(screen.Widgets.OfType<KeypadDisplayWidget>());
        Assert.Equal(18, keys.Count);
        Assert.Equal(10, keys.Count(k => k.Action == FunctionKeyAction.Digit));
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.Commit);
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.Cancel);
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.Backspace);
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.Clear);
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.CaretLeft);
        Assert.Contains(keys, k => k.Action == FunctionKeyAction.CaretRight);
    }

    [Fact]
    public void NewWidgets_And_KeypadScreenId_RoundTrip()
    {
        _ = WidgetRegistry.Default;

        var project = new Project { Name = "P" };
        var keypad = StandardKeypadTemplate.CreateScreen();
        project.Screens.Add(keypad);
        var main = new Screen { Name = "Main" };
        main.Widgets.Add(new NumericWidget { Name = "Speed", KeypadScreenId = keypad.Id });
        project.Screens.Add(main);
        project.Runtime.DefaultKeypadScreenId = keypad.Id;

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new WidgetJsonConverter());
        options.Converters.Add(new ColorArgbJsonConverter());

        var json = JsonSerializer.Serialize(project, options);
        var restored = JsonSerializer.Deserialize<Project>(json, options)!;

        var restoredKeypad = restored.Screens.Single(s => s.Id == keypad.Id);
        Assert.Equal(19, restoredKeypad.Widgets.Count);
        Assert.Equal(18, restoredKeypad.Widgets.OfType<FunctionKeyWidget>().Count());

        var numeric = restored.Screens.Single(s => s.Name == "Main").Widgets.OfType<NumericWidget>().Single();
        Assert.Equal(keypad.Id, numeric.KeypadScreenId);
        Assert.Equal(keypad.Id, restored.Runtime.DefaultKeypadScreenId);
    }

    [Fact]
    public void SystemSettings_PreservesUntouchedRuntimeFields()
    {
        var original = new RuntimeSettings
        {
            AddressMergeGap = 9,
            SampleRetentionDays = 7,
            DefaultKeypadScreenId = "keypad-1",
            ShowTitleBar = false,
            ModbusPro = new ModbusProSettings(),
        };
        var vm = new SystemSettingsViewModel();
        vm.LoadFrom(original, "P", null, new[]
        {
            new Screen { Id = "keypad-1", Name = "数字键盘", ScreenNumber = 5 },
        });

        vm.ScreenSaverMinutes = "3";
        var built = vm.BuildRuntimeSettings();

        Assert.Equal(9, built.AddressMergeGap);
        Assert.Equal(7, built.SampleRetentionDays);
        Assert.Equal("keypad-1", built.DefaultKeypadScreenId);
        Assert.False(built.ShowTitleBar);
        Assert.Equal(3, built.ScreenSaverMinutes);
        Assert.Same(original.ModbusPro, built.ModbusPro);
        Assert.Contains(vm.Screens, s => s.Id == "keypad-1");
    }

    [Fact]
    public void ProjectChecker_WarnsMissingKeypadScreen()
    {
        var project = new Project { Name = "P" };
        var screen = new Screen { Name = "Main" };
        screen.Widgets.Add(new NumericWidget { Name = "Speed", KeypadScreenId = "missing" });
        project.Screens.Add(screen);

        var report = ProjectChecker.Check(project);
        Assert.Contains(report.Items, i => i.Message.Contains("数字键盘画面", StringComparison.Ordinal));
    }

    [Fact]
    public void FunctionKey_IsClickableForAutomation()
    {
        Assert.True(WidgetClickPlanner.IsClickable(new FunctionKeyWidget()));
    }

    [Fact]
    public void Factory_ResolvesWidgetThenProjectThenSystem()
    {
        RunSta(() =>
        {
            var system = new NumericKeypadView();
            var renderer = new ScreenRenderer();
            var project = new Project { Name = "P" };
            var keypad = StandardKeypadTemplate.CreateScreen();
            keypad.Id = "k1";
            project.Screens.Add(keypad);
            project.Runtime.DefaultKeypadScreenId = "k1";

            var factory = new ProjectKeypadSurfaceFactory(system, () => project, renderer);
            var widget = new NumericWidget { KeypadScreenId = "missing" };

            var result = factory.Create(widget, out var reason);
            // 控件配置不存在 → 回退工程默认（k1），但仍要报告控件级悬空
            Assert.IsType<ScreenKeypadSurface>(result);
            Assert.Contains("不存在", reason);

            widget.KeypadScreenId = "";
            result = factory.Create(widget, out reason);
            Assert.IsType<ScreenKeypadSurface>(result);
            Assert.Null(reason);

            project.Runtime.DefaultKeypadScreenId = "missing";
            result = factory.Create(widget, out reason);
            Assert.Same(system, result);
            Assert.Contains("不存在", reason);
        });
    }

    [Fact]
    public void CustomSurface_DigitThenCommit_UpdatesDisplayAndCommits()
    {
        RunSta(() =>
        {
            var screen = StandardKeypadTemplate.CreateScreen();
            var renderer = new ScreenRenderer();
            var surface = new ScreenKeypadSurface(screen, renderer);

            var root = new Canvas { Width = 1024, Height = 768 };
            var host = new Canvas { Width = 1024, Height = 768 };
            var screenHost = new Canvas { Width = 1024, Height = 768 };
            var owner = new Border { Width = 200, Height = 60 };
            root.Children.Add(host);
            root.Children.Add(screenHost);
            root.Children.Add(owner);
            root.Measure(new Size(1024, 768));
            root.Arrange(new Rect(0, 0, 1024, 768));
            root.UpdateLayout();

            var presenter = new NumericKeypadPresenter(
                host, screenHost, new StubFactory(surface), _ => { }, new FontFamily("Segoe UI"));
            var widget = new NumericWidget { Width = 200, Height = 60, Decimals = 1, Min = 0, Max = 100 };
            double committed = -1;

            presenter.Show(widget, owner, 12.3, "数值输入", value => committed = value);
            Assert.True(presenter.IsOpen);
            Assert.Equal("12.3", surface.DisplayText);

            ClickKey(surface, "5");
            Assert.Equal("5", surface.DisplayText);

            ClickKey(surface, "确认");
            Assert.False(presenter.IsOpen);
            Assert.Equal(5, committed, 3);
        });
    }

    private static void ClickKey(ScreenKeypadSurface surface, string label)
    {
        var button = FindButton(surface.ContentRoot!, label);
        Assert.NotNull(button);
        button!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static Button? FindButton(DependencyObject root, string label)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button { Tag: FunctionKeyWidget key } button
                && string.Equals(key.Label, label, StringComparison.Ordinal))
            {
                return button;
            }

            var found = FindButton(child, label);
            if (found != null) return found;
        }
        return null;
    }

    private sealed class StubFactory : IKeypadSurfaceFactory
    {
        private readonly IKeypadSurface _surface;
        public StubFactory(IKeypadSurface surface) => _surface = surface;

        public IKeypadSurface Create(NumericWidget widget, out string? fallbackReason)
        {
            fallbackReason = null;
            return _surface;
        }
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null) throw new InvalidOperationException(error.ToString(), error);
    }
}
