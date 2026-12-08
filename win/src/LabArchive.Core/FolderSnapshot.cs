namespace LabArchive.Core;

/// <summary>
/// A completed scan: the sidebar tree, one entry list per directory and the identities that
/// were observed. The UI only reads this object; every lookup is scoped to the scanned root.
/// </summary>
public sealed class FolderSnapshot
{
    private readonly Dictionary<string, IReadOnlyList<Entry>> _sections;

    public FolderSnapshot(
        FolderNode tree,
        Dictionary<string, IReadOnlyList<Entry>> sections,
        IReadOnlyList<string> populatedFolders,
        Dictionary<string, DirectoryIdentity> directoryIds,
        int blocked,
        bool capped)
    {
        Tree = tree;
        _sections = new Dictionary<string, IReadOnlyList<Entry>>(sections, ArchivePath.Comparer);
        PopulatedFolders = populatedFolders;
        DirectoryIds = new Dictionary<string, DirectoryIdentity>(directoryIds, ArchivePath.Comparer);
        Blocked = blocked;
        Capped = capped;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public FolderNode Tree { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<Entry>> Sections => _sections;
    public IReadOnlyList<string> PopulatedFolders { get; }
    public IReadOnlyDictionary<string, DirectoryIdentity> DirectoryIds { get; }
    public int Blocked { get; }
    public bool Capped { get; }

    public IReadOnlyList<Entry> Section(string folder) =>
        _sections.TryGetValue(folder, out IReadOnlyList<Entry>? entries) ? entries : Array.Empty<Entry>();

    public DirectoryIdentity? IdentityOf(string folder) =>
        DirectoryIds.TryGetValue(folder, out DirectoryIdentity id) ? id : null;

    /// <summary>Folders from the root down to (but excluding) <paramref name="folder"/>.</summary>
    public IReadOnlyList<string> AncestorsOf(string folder)
    {
        if (!_sections.ContainsKey(folder) || !ArchivePath.Inside(folder, Tree.Path))
            return Array.Empty<string>();
        var ancestors = new List<string>();
        string cursor = folder;
        while (!string.Equals(cursor, Tree.Path, ArchivePath.Comparison))
        {
            string parent = ArchivePath.Parent(cursor);
            if (string.Equals(parent, cursor, ArchivePath.Comparison) || !_sections.ContainsKey(parent))
                return Array.Empty<string>();
            ancestors.Add(parent);
            cursor = parent;
        }
        return ancestors;
    }

    /// <summary>Restores the remembered folder, falling back to the root when it no longer exists.</summary>
    public string RestoredFolder(string root, string folder)
    {
        if (folder.Length == 0) return Tree.Path;
        if (!string.Equals(root, Tree.Path, ArchivePath.Comparison)) return Tree.Path;
        string candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!ArchivePath.Inside(candidate, Tree.Path) || !_sections.ContainsKey(candidate)) return Tree.Path;
        return candidate;
    }

    public IReadOnlyList<(string Folder, IReadOnlyList<Entry> Entries)> MatchingSections(
        string folder, bool descendants, string query, EntryKind? kind, CancellationToken ct = default)
    {
        if (!_sections.TryGetValue(folder, out IReadOnlyList<Entry>? direct)) return Array.Empty<(string, IReadOnlyList<Entry>)>();
        string[] terms = SplitTerms(query);
        var groups = new List<(string, IReadOnlyList<Entry>)>();

        void Append(string url, IReadOnlyList<Entry> entries)
        {
            if (entries.Count == 0) return;
            // Every entry of a section shares the folder path, so the terms it already matched
            // only have to match the file name.
            string[] nameTerms = TermsNotIn(terms, entries[0].Detail);
            if (nameTerms.Length == 0 && kind is null)
            {
                groups.Add((url, entries));
                return;
            }
            var visible = new List<Entry>();
            foreach (Entry entry in entries)
            {
                if (ct.IsCancellationRequested) return;
                if (Matches(entry, nameTerms, kind)) visible.Add(entry);
            }
            if (visible.Count != 0) groups.Add((url, visible));
        }

        Append(folder, direct);
        if (descendants)
        {
            bool atRoot = string.Equals(folder, Tree.Path, ArchivePath.Comparison);
            foreach (string url in PopulatedFolders)
            {
                if (ct.IsCancellationRequested) return Array.Empty<(string, IReadOnlyList<Entry>)>();
                if (string.Equals(url, folder, ArchivePath.Comparison)) continue;
                if ((atRoot || ArchivePath.Inside(url, folder)) && _sections.TryGetValue(url, out IReadOnlyList<Entry>? entries))
                    Append(url, entries);
            }
        }
        return groups;
    }

    public Entry? VisibleEntry(string? selected, string folder, bool descendants, string query, EntryKind? kind)
    {
        if (selected is null) return null;
        string parent = ArchivePath.Parent(selected);
        if (!Includes(parent, folder, descendants)) return null;
        string[] terms = SplitTerms(query);
        if (!_sections.TryGetValue(parent, out IReadOnlyList<Entry>? entries)) return null;
        foreach (Entry entry in entries)
        {
            if (!string.Equals(entry.Path, selected, ArchivePath.Comparison)) continue;
            return Matches(entry, TermsNotIn(terms, entry.Detail), kind) ? entry : null;
        }
        return null;
    }

    /// <summary>Selection to restore after a reload; null when the file is no longer visible.</summary>
    public string? SelectionAfterReload(string? candidate, string folder, bool descendants, string query, EntryKind? kind) =>
        VisibleEntry(candidate, folder, descendants, query, kind)?.Path;

    private static bool Includes(string candidate, string folder, bool descendants) =>
        string.Equals(candidate, folder, ArchivePath.Comparison) ||
        (descendants && ArchivePath.Inside(candidate, folder));

    private static string[] SplitTerms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static string[] TermsNotIn(string[] terms, string folderPath) =>
        terms.Where(t => folderPath.IndexOf(t, StringComparison.CurrentCultureIgnoreCase) < 0).ToArray();

    private static bool Matches(Entry item, string[] nameTerms, EntryKind? kind)
    {
        foreach (string term in nameTerms)
            if (item.Title.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
        return kind is null || item.Kind == kind;
    }
}
