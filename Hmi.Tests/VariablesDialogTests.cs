using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.Views.Dialogs;

namespace Hmi.Tests;

/// <summary>
/// 变量表对话框冒烟测试：
/// 回归「DataGridComboBoxColumn 的只读单元元素是内部类 TextBlockComboBox（ComboBox 子类）」——
/// 过去把 ElementStyle 写成 TargetType="TextBlock"，布局阶段 Style.CheckTargetType 直接抛
/// 「TargetType 与元素类型不匹配」，导致菜单「变量表」一点就崩。
/// </summary>
public class VariablesDialogTests
{
    /// <summary>无副作用的消息弹窗桩。</summary>
    private sealed class StubMessageDialogService : IMessageDialogService
    {
        public void ShowInfo(string message, string title = "") { }
        public void ShowWarning(string message, string title = "") { }
        public void ShowError(string message, string title = "") { }
        public bool ShowQuestion(string message, string title = "") => true;
        public MessageDialogResult ShowYesNoCancel(string message, string title = "") => MessageDialogResult.Yes;
    }

    private static List<TagGroup> SampleGroups() => new()
    {
        new TagGroup
        {
            Name = "IO",
            Tags =
            {
                new Tag
                {
                    Name = "Start", DeviceId = "plc", Address = "M0",
                    DataType = DataType.Bool, Scan = ScanClass.Event, Access = AccessMode.ReadOnly
                },
                new Tag
                {
                    Name = "Count", DeviceId = "plc", Address = "D100",
                    DataType = DataType.Int16, Scan = ScanClass.Slow, Access = AccessMode.ReadWrite
                },
            }
        }
    };

    private static List<DeviceConfig> SampleDevices() => new()
    {
        new DeviceConfig { Id = "plc", Name = "PLC", PlcType = PlcType.Inovance, Host = "127.0.0.1", Port = 502 }
    };

    [Fact]
    public void VariablesDialog_ComboColumns_GenerateComboBoxElements()
    {
        RunInSta(() =>
        {
            var dlg = new VariablesDialog(SampleGroups(), SampleDevices(), new StubMessageDialogService())
            {
                Width = 900,
                Height = 520,
            };

            // 窗口不经 Show 时模板不会把内容接进视觉树，这里直接对 DataGrid 布局：
            // 布局即走 DataGridCell.BuildVisualTree → DataGridComboBoxColumn.GenerateElement，
            // 也就是原先的崩溃点；异常会原样冒泡让本用例失败。
            var grid = dlg.TagGrid;
            grid.Measure(new Size(880, 400));
            grid.Arrange(new Rect(0, 0, 880, 400));
            grid.UpdateLayout();

            Assert.Equal(2, dlg.Tags.Count);
            Assert.Equal(3, grid.Columns.OfType<DataGridComboBoxColumn>().Count());

            var allCells = FindVisualChildren<DataGridCell>(grid).ToList();
            var comboColumnCells = allCells.Where(c => c.Column is DataGridComboBoxColumn).ToList();
            Assert.True(comboColumnCells.Count > 0,
                $"没有生成下拉列单元（Items={grid.Items.Count}，Rows={FindVisualChildren<DataGridRow>(grid).Count()}，" +
                $"Cells={allCells.Count}，ActualHeight={grid.ActualHeight:F1}）");
            Assert.All(comboColumnCells, cell => Assert.IsAssignableFrom<ComboBox>(cell.Content));

            // 文本列不受影响：仍是 TextBlock 承载只读值
            var textCells = allCells.Where(c => c.Column is DataGridTextColumn).ToList();
            Assert.NotEmpty(textCells);
            Assert.All(textCells, cell => Assert.IsType<TextBlock>(cell.Content));
        });
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }

    /// <summary>在专用 STA 线程上执行用例（WPF FrameworkElement 要求 STA），异常回传到测试线程。</summary>
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }
}
