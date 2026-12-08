using System.Reflection;
using System.Runtime.InteropServices;

namespace LabArchive.App;

/// <summary>Version shown in the window and used by the updater to compare releases.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0").Split('+')[0];

    /// <summary>Architecture token of the release asset this build downloads.</summary>
    public static string AssetArchitecture { get; } =
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
}
