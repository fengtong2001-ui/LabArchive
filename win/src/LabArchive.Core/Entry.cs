namespace LabArchive.Core;

/// <summary>One file in a folder section. All entries in a section share <see cref="Detail"/>.</summary>
public sealed class Entry : IEquatable<Entry>
{
    public Entry(string path, string detail, long size, DateTime modified)
    {
        Path = path;
        Detail = detail;
        Size = size;
        Modified = modified;
        Title = System.IO.Path.GetFileName(path);
        Extension = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        SpecialistApp? app = FileTypes.Specialist(Extension);
        Kind = FileTypes.Classify(Extension);
        KindName = FileTypes.KindName(Kind);
        IconKey = FileTypes.IconKey(app, Extension, Kind);
        Specialist = app;
    }

    public string Path { get; }
    public string Title { get; }
    public string Detail { get; }
    public long Size { get; }
    public DateTime Modified { get; }
    public string Extension { get; }
    public EntryKind Kind { get; }
    public string KindName { get; }
    public string IconKey { get; }
    public SpecialistApp? Specialist { get; }

    public bool Equals(Entry? other) =>
        other is not null && string.Equals(Path, other.Path, ArchivePath.Comparison);

    public override bool Equals(object? obj) => Equals(obj as Entry);

    public override int GetHashCode() =>
        (OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).GetHashCode(Path);
}

/// <summary>A directory node of the sidebar tree.</summary>
public sealed class FolderNode
{
    public FolderNode(string path, IReadOnlyList<FolderNode>? children)
    {
        Path = path;
        Children = children;
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));
    public IReadOnlyList<FolderNode>? Children { get; }
}

public enum ArchiveSortOrder
{
    Name,
    Newest,
}

public static class ArchiveOrdering
{
    public static IReadOnlyList<Entry> Sort(IReadOnlyList<Entry> entries, ArchiveSortOrder order)
    {
        if (order != ArchiveSortOrder.Newest) return entries;
        var copy = entries.ToList();
        copy.Sort((a, b) =>
        {
            int byDate = b.Modified.CompareTo(a.Modified);
            return byDate != 0 ? byDate : NaturalComparer.Instance.Compare(a.Title, b.Title);
        });
        return copy;
    }
}
