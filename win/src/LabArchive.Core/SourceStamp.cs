namespace LabArchive.Core;

/// <summary>
/// Identity and mutable facts of one file, taken when it is opened. A save only proceeds while the
/// file still matches its stamp, so an edit made by another application is never overwritten.
/// </summary>
/// <param name="Volume">Volume the file lives on, so a same-looking file elsewhere never matches.</param>
/// <param name="Index">File index on that volume; a replacement at the same path gets a new one.</param>
/// <param name="Size">Length in bytes.</param>
/// <param name="LastWrite">Last write time as a Windows FILETIME (100 ns since 1601-01-01 UTC).</param>
/// <param name="Attributes">Attributes at the time of reading.</param>
/// <param name="Links">Hard link count; anything but one means the content is shared.</param>
public readonly record struct SourceStamp(
    ulong Volume, ulong Index, long Size, long LastWrite, FileAttributes Attributes, uint Links);

public static class SourceStamps
{
    /// <summary>Reads the stamp of a plain file, refusing links and anything unreadable.</summary>
    public static SourceStamp Read(string path) =>
        TryRead(path) ?? throw new ReadIssueException("原文件已移动或无法读取。");

    public static SourceStamp? TryRead(string path) =>
        OperatingSystem.IsWindows() ? Windows(path) : Portable(path);

    private static SourceStamp? Windows(string path)
    {
        WindowsFile.Information? info = WindowsFile.TryRead(path);
        if (info is null) return null;
        WindowsFile.Information value = info.Value;
        if ((value.FileAttributes & (uint)FileAttributes.Directory) != 0 ||
            (value.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0)
        {
            throw new ReadIssueException("只编辑普通文件，不会通过符号链接写入。");
        }
        return new SourceStamp(
            value.VolumeSerialNumber, value.Index, value.Size, value.LastWrite,
            (FileAttributes)value.FileAttributes, value.NumberOfLinks);
    }

    // The Windows app never takes this branch. It keeps the cross-platform test suite meaningful
    // without a POSIX stat layout: a replacement changes the creation time, and a rename changes
    // the path hash, so both still break the stamp.
    private static SourceStamp? Portable(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new ReadIssueException("只编辑普通文件，不会通过符号链接写入。");

        ulong hash = 14695981039346656037UL;
        foreach (char c in Path.GetFullPath(path))
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return new SourceStamp(
            (ulong)info.CreationTimeUtc.Ticks, hash, info.Length,
            info.LastWriteTimeUtc.ToFileTimeUtc(), info.Attributes, 1);
    }
}
