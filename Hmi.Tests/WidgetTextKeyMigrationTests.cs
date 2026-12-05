using Hmi.Controls;
using Hmi.Core;
using Hmi.Storage;

namespace Hmi.Tests;

/// <summary>
/// 旧工程 <c>@lang:</c> 文案在加载时迁移到显式 <c>*Key</c> 字段的契约：
/// 只搬有配对字段的属性、搬完清空字面量、重复执行无改动。
/// </summary>
public class WidgetTextKeyMigrationTests
{
    private static Project CreateProject(Action<Screen>? configure = null)
    {
        var project = new Project { Name = "MigrationProbe" };
        var screen = new Screen { Name = "Main", ScreenNumber = 1 };
        configure?.Invoke(screen);
        project.Screens.Add(screen);
        return project;
    }

    [Fact]
    public void Migrate_MovesPrefixIntoTextKey_AndClearsLiteral()
    {
        var label = new TextLabelWidget { Text = "@lang:Main.Label.Text" };
        var project = CreateProject(s => s.Widgets.Add(label));

        var count = WidgetTextKeyMigration.Apply(project);

        Assert.Equal(1, count);
        Assert.Equal("Main.Label.Text", label.TextKey);
        Assert.Equal("", label.Text);
    }

    [Fact]
    public void Migrate_ToggleSwitch_MapsOnOffKeys()
    {
        var toggle = new ToggleSwitchWidget
        {
            OnText = "@lang:Main.Switch.On",
            OffText = "@lang:Main.Switch.Off",
        };
        var project = CreateProject(s => s.Widgets.Add(toggle));

        Assert.Equal(2, WidgetTextKeyMigration.Apply(project));
        Assert.Equal("Main.Switch.On", toggle.OnTextKey);
        Assert.Equal("Main.Switch.Off", toggle.OffTextKey);
        Assert.Equal("", toggle.OnText);
        Assert.Equal("", toggle.OffText);
    }

    [Fact]
    public void Migrate_TooltipText_FallsBackToStrippedSuffix()
    {
        var label = new TextLabelWidget { TooltipText = "@lang:Main.Label.Tip" };
        var project = CreateProject(s => s.Widgets.Add(label));

        Assert.Equal(1, WidgetTextKeyMigration.Apply(project));
        Assert.Equal("Main.Label.Tip", label.TooltipKey);
        Assert.Equal("", label.TooltipText);
    }

    [Fact]
    public void Migrate_LeavesPropertiesWithoutKeyField_Untouched()
    {
        // 表格表头没有 *Key 字段：保留前缀，渲染端仍按 @lang: 解析（不丢数据）
        var table = new TableWidget();
        table.HeaderTexts.Add("@lang:col_name");
        var project = CreateProject(s => s.Widgets.Add(table));

        Assert.Equal(0, WidgetTextKeyMigration.Apply(project));
        Assert.Equal("@lang:col_name", table.HeaderTexts[0]);
    }

    [Fact]
    public void Migrate_IsIdempotent()
    {
        var label = new TextLabelWidget { Text = "@lang:Main.Label.Text" };
        var project = CreateProject(s => s.Widgets.Add(label));

        Assert.Equal(1, WidgetTextKeyMigration.Apply(project));
        Assert.Equal(0, WidgetTextKeyMigration.Apply(project));
    }

    [Fact]
    public void Migrate_KeepsExistingKey()
    {
        var label = new TextLabelWidget { Text = "@lang:Legacy.Key", TextKey = "Main.Label.Text" };
        var project = CreateProject(s => s.Widgets.Add(label));

        Assert.Equal(0, WidgetTextKeyMigration.Apply(project));
        Assert.Equal("Main.Label.Text", label.TextKey);
        Assert.Equal("@lang:Legacy.Key", label.Text);
    }

    [Fact]
    public void Migrate_NewlyCoveredWidgets_MoveLabelTitleUnitAndCenterTitle()
    {
        var jump = new ScreenJumpWidget { Label = "@lang:Main.Nav.Next" };
        var popup = new PopupWindowWidget
        {
            Title = "@lang:Main.Popup.Title",
            Label = "@lang:Main.Popup.Open",
        };
        var panel = new PanelWidget { Title = "@lang:Main.Panel.Title" };
        var numeric = new NumericWidget { Unit = "@lang:Main.Num.Unit" };
        var gauge = new GaugeWidget
        {
            Unit = "@lang:Main.Gauge.Unit",
            CenterTitle = "@lang:Main.Gauge.Title",
        };
        var bitset = new BitStateSetWidget { Label = "@lang:Main.Bit.Label" };

        var project = CreateProject(s =>
        {
            s.Widgets.Add(jump);
            s.Widgets.Add(popup);
            s.Widgets.Add(panel);
            s.Widgets.Add(numeric);
            s.Widgets.Add(gauge);
            s.Widgets.Add(bitset);
        });

        Assert.Equal(8, WidgetTextKeyMigration.Apply(project));
        Assert.Equal("Main.Nav.Next", jump.LabelKey);
        Assert.Equal("Main.Popup.Title", popup.TitleKey);
        Assert.Equal("Main.Popup.Open", popup.LabelKey);
        Assert.Equal("Main.Panel.Title", panel.TitleKey);
        Assert.Equal("Main.Num.Unit", numeric.UnitKey);
        Assert.Equal("Main.Gauge.Unit", gauge.UnitKey);
        Assert.Equal("Main.Gauge.Title", gauge.CenterTitleKey);
        Assert.Equal("Main.Bit.Label", bitset.LabelKey);
    }

    [Fact]
    public async Task Load_MigratesLegacyProject_AndSecondLoadHasNothingToDo()
    {
        var project = CreateProject(s =>
        {
            s.Widgets.Add(new TextLabelWidget { Text = "@lang:Main.Label.Text" });
            s.Widgets.Add(new ButtonWidget { Text = "@lang:Main.Btn.Text" });
        });

        var dir = Path.Combine(Path.GetTempPath(), $"hmi_i18n_{Guid.NewGuid():N}");
        try
        {
            var service = new ProjectService();
            await service.SaveAsync(project, dir);

            var first = await service.TryLoadAsync(dir);
            Assert.NotNull(first.Project);
            Assert.Equal(2, first.MigratedTextKeys);

            var label = Assert.IsType<TextLabelWidget>(first.Project!.Screens[0].Widgets[0]);
            Assert.Equal("Main.Label.Text", label.TextKey);
            Assert.Equal("", label.Text);

            // 保存迁移结果后再读：字段已落地，第二次不应再有改动
            await service.SaveAsync(first.Project, dir);
            var second = await service.TryLoadAsync(dir);
            Assert.NotNull(second.Project);
            Assert.Equal(0, second.MigratedTextKeys);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
