using System.Windows;
using System.Windows.Input;

namespace Hmi.Studio.Views.Dialogs;

public partial class InputDialog : Window
{
    public string Result { get; private set; } = "";

    public InputDialog(string title, string prompt)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Ok_Click(sender, e);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = InputBox.Text.Trim();
        DialogResult = true;
        Close();
    }
}
