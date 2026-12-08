using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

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
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint OpenExisting = 3;
    private const uint FileShareAll = 0x7;

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow, CreationTimeHigh;
        public uint LastAccessTimeLow, LastAccessTimeHigh;
        public uint LastWriteTimeLow, LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle handle, out ByHandleFileInformation information);

    public static DirectoryIdentity? TryGet(string fullPath)
    {
        using SafeFileHandle handle = CreateFileW(
            fullPath, 0, FileShareAll, IntPtr.Zero, OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation info)) return null;
        if ((info.FileAttributes & (uint)FileAttributes.Directory) == 0) return null;
        if ((info.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0) return null;
        ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
        return new DirectoryIdentity(info.VolumeSerialNumber, index);
    }
}
