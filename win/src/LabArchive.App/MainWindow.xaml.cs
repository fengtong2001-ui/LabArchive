using Microsoft.UI.Xaml;

namespace LabArchive.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"版本 {AppInfo.Version}";
    }
}
