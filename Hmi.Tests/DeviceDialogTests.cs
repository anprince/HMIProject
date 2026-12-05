using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.Views.Dialogs;

namespace Hmi.Tests;

/// <summary>
/// 设备配置对话框布局回归：
/// 1) 所有单元格文字水平+垂直居中（表头同样居中）；
/// 2) 协议/系列两列的下拉框显示 Display 文案，而不是记录对象的 ToString
///    （共享 ComboBox 模板不会为 DisplayMemberPath 生成 SelectionBoxItemTemplate，
///     单元格里会显示 "InovanceProtocolOption { Value = ..., Display = ... }"）。
/// </summary>
public class DeviceDialogTests
{
    private sealed class StubMessageDialogService : IMessageDialogService
    {
        public void ShowInfo(string message, string title = "") { }
        public void ShowWarning(string message, string title = "") { }
        public void ShowError(string message, string title = "") { }
        public bool ShowQuestion(string message, string title = "") => true;
        public MessageDialogResult ShowYesNoCancel(string message, string title = "") => MessageDialogResult.Yes;
    }

    private static IEnumerable<DeviceConfig> SampleDevices() => new[]
    {
        new DeviceConfig
        {
            Id = "plc-easy-52",
            Name = "越南螺丝机 Easy 原生",
            PlcType = PlcType.Inovance,
            Host = "192.168.1.88",
            Port = 502,
            TimeoutMs = 3000,
            InovanceProtocol = InovanceProtocol.InovanceEasyNet,
            InovanceSeries = "Easy"
        }
    };

    [Fact]
    public void DeviceGrid_Cells_TextCentered_And_ComboShowsDisplayText()
    {
        RunInSta(() =>
        {
            var dlg = new DeviceDialog(SampleDevices(), new StubMessageDialogService())
            {
                Width = 900,
                Height = 520
            };

            var grid = dlg.DeviceGrid;
            grid.Measure(new Size(880, 400));
            grid.Arrange(new Rect(0, 0, 880, 400));
            grid.UpdateLayout();

            var cells = FindVisualChildren<DataGridCell>(grid).ToList();
            Assert.Equal(8, cells.Count);

            // 文本列：承载值的 TextBlock 必须水平+垂直居中
            foreach (var cell in cells.Where(c => c.Column is not DataGridTemplateColumn ||
                                                  c.Content is ContentPresenter { Content: TextBlock }))
            {
                var header = cell.Column?.Header?.ToString() ?? "";
                var text = FindVisualChildren<TextBlock>(cell).FirstOrDefault(t => t.Text.Length > 0);
                Assert.True(text != null, $"列「{header}」没有找到承载文字的 TextBlock");
                Assert.Equal(TextAlignment.Center, text!.TextAlignment);
                Assert.Equal(VerticalAlignment.Center, text.VerticalAlignment);
            }

            // 下拉列：内容居中，且选中项渲染 Display 文案而不是 ToString
            var combos = cells.SelectMany(c => FindVisualChildren<ComboBox>(c)).ToList();
            Assert.Equal(2, combos.Count);
            Assert.All(combos, cb => Assert.Equal(HorizontalAlignment.Center, cb.HorizontalContentAlignment));
            Assert.Equal("Easy 原生", SelectionText(combos[0]));
            Assert.Equal("Easy", SelectionText(combos[1]));
        });
    }

    /// <summary>下拉框选中项实际渲染出来的文案（ToString 回归点）。</summary>
    private static string SelectionText(ComboBox combo)
        => FindVisualChildren<TextBlock>(combo).First(t => t.Text.Length > 0).Text;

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
