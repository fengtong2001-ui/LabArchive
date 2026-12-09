using System;
using System.Linq;
using Microsoft.UI.Xaml;

namespace LabArchive.StackDemo;

public sealed partial class App : Application
{
    private Window? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow();
        _window = window;
        window.Activate();

        // Self-driving capture run used for the acceptance screenshots.
        if (Environment.GetCommandLineArgs().Contains("--shots"))
        {
            _ = ShotRunner.RunAsync(window);
        }
    }
}
