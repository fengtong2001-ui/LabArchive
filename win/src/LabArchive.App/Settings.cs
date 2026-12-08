using System.Text.Json;

namespace LabArchive.App;

/// <summary>
/// Preferences kept outside the archive folder. An unpackaged app has no package settings store,
/// so this is a small JSON file under the local application data folder.
/// </summary>
public sealed class AppSettings
{
    public string Root { get; set; } = "";
    public bool AutoCheckUpdates { get; set; } = true;
    public string LastCheckDay { get; set; } = "";
    public string NotesVersion { get; set; } = "";
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LabArchive", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Preferences are a convenience; losing the write must never break the session.
        }
    }
}
