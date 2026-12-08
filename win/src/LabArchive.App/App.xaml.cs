using Microsoft.UI.Xaml;

namespace LabArchive.App;

public partial class App : Application
{
    private Window _window;

    public App()
    {
        InitializeComponent();
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "LabArchive-exceptions.log"),
                    DateTime.Now.ToString("O") + " " + e.Exception + Environment.NewLine);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        };
        UnhandledException += (_, e) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "LabArchive-unhandled.log"),
                    e.Exception + Environment.NewLine + e.Message + Environment.NewLine);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
