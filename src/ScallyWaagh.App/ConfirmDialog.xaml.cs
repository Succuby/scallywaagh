using System.Windows;

namespace ScallyWaagh.App;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, IReadOnlyList<string> lines, string ok, string cancel)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        OkButton.Content = ok;
        CancelButton.Content = cancel;
        Lines.ItemsSource = lines;
        LinesBorder.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
