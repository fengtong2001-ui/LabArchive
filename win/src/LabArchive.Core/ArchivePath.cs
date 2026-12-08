namespace LabArchive.Core;

/// <summary>
/// Path rules shared by the indexer, the snapshot and the write targets. Windows paths are
/// case-insensitive; the comparison mode is fixed once per process so dictionary keys stay stable.
/// </summary>
public static class ArchivePath
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Absolute path with symbolic links and reparse points resolved.</summary>
    public static string Canonical(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return ResolveLinks(full);
    }

    private static string ResolveLinks(string full, int budget = 32)
    {
        string current = full;
        for (int hop = 0; hop < budget; hop++)
        {
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists) return current;
            if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return current;
            FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is null) return current;
            string next = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.FullName));
            if (string.Equals(next, current, Comparison)) return current;
            current = next;
        }
        return current;
    }

    /// <summary>True when <paramref name="child"/> is <paramref name="root"/> or sits below it.</summary>
    public static bool Inside(string child, string root)
    {
        string[] c = Split(Path.GetFullPath(child));
        string[] r = Split(Path.GetFullPath(root));
        if (c.Length < r.Length) return false;
        for (int i = 0; i < r.Length; i++)
            if (!string.Equals(c[i], r[i], Comparison)) return false;
        return true;
    }

    /// <summary>Folder path below the archive root, joined with " / " like the macOS build.</summary>
    public static string Relative(string child, string root)
    {
        if (!Inside(child, root)) return Path.GetFileName(child);
        string[] c = Split(Path.GetFullPath(child));
        string[] r = Split(Path.GetFullPath(root));
        return string.Join(" / ", c.Skip(r.Length));
    }

    /// <summary>Replaces the last path segment, mirroring deletingLastPathComponent().</summary>
    public static string Parent(string path) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? path;

    private static string[] Split(string full)
    {
        string root = Path.GetPathRoot(full) ?? "";
        string rest = full[root.Length..];
        return new[] { root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) }
            .Concat(rest.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                               StringSplitOptions.RemoveEmptyEntries))
            .ToArray();
    }
}
