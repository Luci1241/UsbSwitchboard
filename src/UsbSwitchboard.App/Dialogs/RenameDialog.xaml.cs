using System.Windows;

namespace UsbSwitchboard.App.Dialogs;

public partial class RenameDialog : Window
{
    public string DeviceName => NameBox.Text;

    public RenameDialog(string current)
    {
        InitializeComponent();
        NameBox.Text = current;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
