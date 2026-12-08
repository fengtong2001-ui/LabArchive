using System.Diagnostics;
using LabArchive.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LabArchive.App;

public sealed partial class MainWindow
{
    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(automatic: false);

    private async Task CheckForUpdatesAsync(bool automatic)
    {
        _settings.LastCheckDay = DateTime.Now.ToString("yyyy-MM-dd");
        SettingsStore.Save(_settings);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var checker = new UpdateChecker(
                http,
                Repository,
                UpdateChecker.WindowsNotesPath,
                $"LabArchive-win-{{version}}-{AppInfo.AssetArchitecture}.zip",
                AppInfo.Version,
                UpdateChecker.WindowsTagPrefix);
            AvailableUpdate? update = await checker.CheckAsync();
            if (update is null)
            {
                if (!automatic) await ShowMessageAsync("检查更新", "当前已经是最新版本。");
                return;
            }
            await ShowUpdateAsync(update);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            if (!automatic) await ShowMessageAsync("检查更新", "暂时无法检查更新。");
        }
    }

    private async Task ShowUpdateAsync(AvailableUpdate update)
    {
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock
        {
            Text = $"新版本 {update.Version}",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        foreach (string line in update.Lines)
            body.Children.Add(new TextBlock { Text = "· " + line, TextWrapping = TextWrapping.Wrap });

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "有新版本",
            Content = new ScrollViewer { Content = body, MaxHeight = 320 },
            PrimaryButtonText = "下载新版本",
            CloseButtonText = "稍后",
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            Process.Start(new ProcessStartInfo(update.Download.ToString()) { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception)
        {
            StatusText.Text = "无法打开浏览器。";
        }
    }

    /// <summary>Shows this version's notes once, the first time the upgraded build starts.</summary>
    private async Task ShowReleaseNotesOnceAsync()
    {
        if (_settings.NotesVersion == AppInfo.Version) return;
        _settings.NotesVersion = AppInfo.Version;
        SettingsStore.Save(_settings);

        string path = Path.Combine(AppContext.BaseDirectory, "RELEASENOTES.md");
        if (!File.Exists(path)) return;
        IReadOnlyList<string>? lines;
        try
        {
            lines = ReleaseNotes.Parse(File.ReadAllText(path), AppInfo.Version);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }
        if (lines is null) return;

        var body = new StackPanel { Spacing = 6 };
        foreach (string line in lines)
            body.Children.Add(new TextBlock { Text = "· " + line, TextWrapping = TextWrapping.Wrap });

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = $"实验档案 {AppInfo.Version}",
            Content = new ScrollViewer { Content = body, MaxHeight = 320 },
            CloseButtonText = "好",
        };
        await dialog.ShowAsync();
    }
}
