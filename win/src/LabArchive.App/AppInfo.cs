using System.Reflection;

namespace LabArchive.App;

/// <summary>Version shown in the window and used by the updater to compare releases.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0").Split('+')[0];
}
