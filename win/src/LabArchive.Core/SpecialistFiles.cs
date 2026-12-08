using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LabArchive.Core;

/// <summary>
/// No-follow file access for specialist formats. Windows opens the entry itself (not its reparse
/// target) and compares handle identity before and after reading. The portable fallback is used by
/// tests on non-Windows hosts and checks links on both sides of the read.
/// </summary>
internal static class SpecialistFiles
{
    internal static byte[] ReadAll(string path, int maximum)
    {
        using (var input = Open(path))
        {
            if (input.Stamp.Size < 0 || input.Stamp.Size > maximum)
                throw new ReadIssueException("文件超过读取上限。");
            using var data = new MemoryStream();
            var buffer = new byte[65536];
            while (data.Length < input.Stamp.Size)
            {
                int count = input.Stream.Read(buffer, 0, (int)Math.Min(buffer.Length, input.Stamp.Size - data.Length));
                if (count == 0) throw new ReadIssueException("文件在读取期间被截断，未采用部分数据。");
                data.Write(buffer, 0, count);
            }
            if (input.Stream.ReadByte() >= 0 || data.Length != input.Stamp.Size)
                throw new ReadIssueException("文件在读取期间变化，未采用部分数据。");
            input.Verify();
            input.VerifyPath();
            byte[] result = data.ToArray();
            input.Dispose();
            return result;
        }
    }

    internal static SpecialistInput Open(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            SourceStamp stamp = SourceStamps.Read(path);
            FileStream portable = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (SourceStamps.TryRead(path) != stamp)
            {
                portable.Dispose();
                throw new ReadIssueException("读取期间文件发生变化。请重新打开。");
            }
            return new SpecialistInput(path, portable, stamp, null);
        }

        const uint GenericRead = 0x80000000, OpenExisting = 3, FileShareAll = 7, OpenReparsePoint = 0x00200000;
        SafeFileHandle handle = Native.CreateFileW(path, GenericRead, FileShareAll, IntPtr.Zero,
            OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new ReadIssueException("无法读取原文件；不读取符号链接或重解析点。");
        FileStream? stream = null;
        try
        {
            if (!Native.Information(handle, out WindowsFile.Information info))
                throw new ReadIssueException("无法检查原文件身份。");
            if ((info.FileAttributes & (uint)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new ReadIssueException("只读取普通文件，不读取符号链接或重解析点。");
            SourceStamp expected = new(info.VolumeSerialNumber, info.Index, info.Size, info.LastWrite,
                (FileAttributes)info.FileAttributes, info.NumberOfLinks);
            if (SourceStamps.TryRead(path) != expected)
                throw new ReadIssueException("读取期间文件发生变化。请重新打开。");
            stream = new FileStream(handle, FileAccess.Read);
            return new SpecialistInput(path, stream, expected, info, handle);
        }
        catch
        {
            stream?.Dispose();
            handle.Dispose();
            throw;
        }
    }

    internal static bool PathMatches(string path, SourceStamp expected)
    {
        const uint OpenExisting = 3, FileShareAll = 7, OpenReparsePoint = 0x00200000;
        using SafeFileHandle handle = Native.CreateFileW(path, 0, FileShareAll, IntPtr.Zero,
            OpenExisting, OpenReparsePoint, IntPtr.Zero);
        return !handle.IsInvalid && Native.GetFileInformationByHandle(handle, out WindowsFile.Information info) &&
            (info.FileAttributes & (uint)FileAttributes.ReparsePoint) == 0 &&
            info.VolumeSerialNumber == expected.Volume && info.Index == expected.Index &&
            info.Size == expected.Size && info.LastWrite == expected.LastWrite &&
            (FileAttributes)info.FileAttributes == expected.Attributes && info.NumberOfLinks == expected.Links;
    }

    internal static bool HandleInformation(SafeFileHandle handle, out WindowsFile.Information info) =>
        Native.GetFileInformationByHandle(handle, out info);

    private static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool GetFileInformationByHandle(SafeFileHandle handle, out WindowsFile.Information info);

        internal static bool Information(SafeFileHandle handle, out WindowsFile.Information info) =>
            GetFileInformationByHandle(handle, out info);
    }
}

internal sealed class SpecialistInput : IDisposable
{
    private readonly SafeFileHandle? _handle;
    private readonly WindowsFile.Information? _opened;
    private bool _disposed;

    internal SpecialistInput(string path, FileStream stream, SourceStamp stamp, WindowsFile.Information? opened, SafeFileHandle? handle = null)
    {
        Path = path;
        Stream = stream;
        Stamp = stamp;
        _opened = opened;
        _handle = handle;
    }

    internal string Path { get; }
    internal FileStream Stream { get; }
    internal SourceStamp Stamp { get; }

    internal void Verify()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_handle is not null)
        {
            if (!SpecialistFiles.HandleInformation(_handle, out WindowsFile.Information now) || now.Index != _opened!.Value.Index ||
                now.VolumeSerialNumber != _opened.Value.VolumeSerialNumber || now.Size != Stamp.Size ||
                now.LastWrite != Stamp.LastWrite || now.FileAttributes != _opened.Value.FileAttributes ||
                now.NumberOfLinks != Stamp.Links)
                throw new ReadIssueException("读取期间文件被替换或修改。请重新打开。");
        }
        else if (SourceStamps.TryRead(Path) != Stamp)
            throw new ReadIssueException("读取期间文件发生变化。请重新打开。");
    }

    internal void VerifyPath()
    {
        bool current = OperatingSystem.IsWindows()
            ? SpecialistFiles.PathMatches(Path, Stamp)
            : SourceStamps.TryRead(Path) == Stamp;
        if (!current) throw new ReadIssueException("读取期间文件被移动或替换。请重新打开。");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stream.Dispose();
    }
}
