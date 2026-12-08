using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LabArchive.Core;

/// <summary>
/// Metadata of one entry as Windows reports it. Directory identity and the save stamp both need
/// this handle-based query, because path text alone cannot tell a replaced entry from the
/// original one.
/// </summary>
internal static class WindowsFile
{
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint OpenExisting = 3;
    private const uint FileShareAll = 0x7;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Information
    {
        public uint FileAttributes;
        public uint CreationTimeLow, CreationTimeHigh;
        public uint LastAccessTimeLow, LastAccessTimeHigh;
        public uint LastWriteTimeLow, LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;

        public readonly ulong Index => ((ulong)FileIndexHigh << 32) | FileIndexLow;

        public readonly long Size => ((long)FileSizeHigh << 32) | FileSizeLow;

        /// <summary>Last write time as a Windows FILETIME, so it compares directly with the stamp.</summary>
        public readonly long LastWrite => ((long)LastWriteTimeHigh << 32) | LastWriteTimeLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle handle, out Information information);

    /// <summary>Reads the entry itself and never a link target; null when it cannot be opened.</summary>
    internal static Information? TryRead(string fullPath)
    {
        using SafeFileHandle handle = CreateFileW(
            fullPath, 0, FileShareAll, IntPtr.Zero, OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandle(handle, out Information info)) return null;
        return info;
    }
}
