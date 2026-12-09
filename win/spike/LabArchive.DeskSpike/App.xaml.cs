using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace LabArchive.DeskSpike;

public sealed partial class App : Application
{
    private Window? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new Window { Title = "LabArchive 2.0 · 实验室台面" };
        var desk = new DemoView();
        _window.Content = desk;

        // Keep the 16:10 scene beneath the native caption buttons.
        _window.ExtendsContentIntoTitleBar = true;
        _window.SetTitleBar(desk.DragRegion);
        var appWindow = _window.AppWindow;
        appWindow.Resize(new SizeInt32(1440, 900));
        var titleBar = appWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        desk.SizeChanged += (_, e) =>
        {
            var size = e.NewSize;
            var scale = System.Math.Min(size.Width / DemoView.SceneWidth, size.Height / DemoView.SceneHeight);
            var topBand = (size.Height - DemoView.SceneHeight * scale) / 2;
            var sideBand = (size.Width - DemoView.SceneWidth * scale) / 2;
            var glyph = topBand >= 16 || sideBand >= 22
                ? Microsoft.UI.Colors.White
                : Windows.UI.Color.FromArgb(255, 30, 40, 50);
            titleBar.ButtonForegroundColor = glyph;
            titleBar.ButtonInactiveForegroundColor = glyph;
        };
        _window.Activate();
    }
}
