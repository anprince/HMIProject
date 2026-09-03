using System.Windows;
using System.Windows.Input;
using Hmi.Core;

namespace Hmi.Studio.Views.Dialogs;

public partial class NewProjectDialog : Window
{
    public string ProjectName { get; private set; } = "NewProject";
    public SizeD Resolution { get; private set; } = new(1024, 768);

    /// <summary>预定义分辨率列表（W,H 与 ComboBox 顺序一致）</summary>
    private static readonly (int Width, int Height)[] Resolutions =
    [
        (640, 480),
        (800, 600),
        (1024, 768),
        (1280, 800),
        (1280, 1024),
        (1366, 768),
        (1440, 900),
        (1600, 900),
        (1680, 1050),
        (1920, 1080)
    ];

    public NewProjectDialog()
    {
        InitializeComponent();
        ProjectNameBox.Focus();
        ProjectNameBox.SelectAll();
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Ok_Click(sender, e);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ProjectName = ProjectNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(ProjectName))
            ProjectName = "NewProject";

        var idx = ResolutionCombo.SelectedIndex;
        if (idx >= 0 && idx < Resolutions.Length)
        {
            var (w, h) = Resolutions[idx];
            Resolution = new SizeD(w, h);
        }

        DialogResult = true;
        Close();
    }
}
