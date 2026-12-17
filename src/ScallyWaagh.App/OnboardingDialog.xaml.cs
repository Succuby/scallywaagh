using System.Windows;

namespace ScallyWaagh.App;

public partial class OnboardingDialog : Window
{
    public OnboardingDialog(bool cleanup, bool adaptive)
    {
        InitializeComponent();
        CleanupBox.IsChecked = cleanup;   // both off unless already chosen: opt-in only
        AdaptiveBox.IsChecked = adaptive;
    }

    public bool CleanupEnabled => CleanupBox.IsChecked == true;
    public bool AdaptiveEnabled => AdaptiveBox.IsChecked == true;
    public bool CleanImage => CleanImageBox.IsChecked == true;

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    void Skip_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
