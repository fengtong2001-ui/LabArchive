namespace LabArchive.Core;

/// <summary>
/// Identity of a directory across a picker or a long write. Replacing a folder with another one
/// at the same path must be detectable, so path text alone is never enough.
/// </summary>
public readonly record struct DirectoryIdentity(ulong Volume, ulong Index);

/// <summary>Source of directory identities; tests substitute a deterministic implementation.</summary>
public interface IDirectoryIdentitySource
{
    DirectoryIdentity? TryGet(string fullPath);
}

public static class DirectoryIdentitySource
{
    public static IDirectoryIdentitySource Default { get; } = new PlatformIdentitySource();
}

internal sealed class PlatformIdentitySource : IDirectoryIdentitySource
{
    public DirectoryIdentity? TryGet(string fullPath)
    {
        if (OperatingSystem.IsWindows()) return WindowsIdentity.TryGet(fullPath);
        return FallbackIdentity(fullPath);
    }

    // The Windows app never takes this branch. It keeps the cross-platform test suite runnable
    // without a POSIX stat layout, and it is deliberately conservative: any replacement that
    // creates a new directory changes the creation timestamp and therefore the identity.
    private static DirectoryIdentity? FallbackIdentity(string fullPath)
    {
        var info = new DirectoryInfo(fullPath);
        if (!info.Exists) return null;
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        ulong stamp = (ulong)info.CreationTimeUtc.Ticks;
        ulong hash = 14695981039346656037UL;
        foreach (char c in Path.GetFullPath(fullPath))
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return new DirectoryIdentity(stamp, hash);
    }
}

internal static class WindowsIdentity
{
    public static DirectoryIdentity? TryGet(string fullPath)
    {
        WindowsFile.Information? info = WindowsFile.TryRead(fullPath);
        if (info is null) return null;
        if ((info.Value.FileAttributes & (uint)FileAttributes.Directory) == 0) return null;
        if ((info.Value.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0) return null;
        return new DirectoryIdentity(info.Value.VolumeSerialNumber, info.Value.Index);
    }
}
