using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace Hmi.Runtime.Views;

public partial class StartupWindow : Window
{
    /// <summary>用户选择的工程路径（null=Demo模式）</summary>
    public string? SelectedProjectPath { get; private set; }
    /// <summary>是否为 Demo 模式</summary>
    public bool IsDemoMode { get; private set; }

    public StartupWindow()
    {
        InitializeComponent();

        // 显示版本号
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version != null
            ? $"v{version.Major}.{version.Minor}.{version.Build}"
            : "v1.0.0";
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "打开 HMI 工程",
            Filter = "HMI 工程文件 (*.hproj)|*.hproj",
            DefaultExt = ".hproj"
        };

        if (dlg.ShowDialog() == true)
        {
            SelectedProjectPath = dlg.FileName;
            IsDemoMode = false;
            DialogResult = true;  // 设置后 WPF 自动关闭模态窗口
        }
    }

    private void StartDemo_Click(object sender, RoutedEventArgs e)
    {
        SelectedProjectPath = null;
        IsDemoMode = true;
        DialogResult = true;  // 设置后 WPF 自动关闭模态窗口
    }
}
