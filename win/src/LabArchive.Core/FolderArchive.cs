namespace LabArchive.Core;

/// <summary>
/// Scans an archive root once and returns an immutable snapshot. Budgets and re-checks mirror the
/// macOS build: a folder that is swapped mid-scan is dropped instead of mixed into the result.
/// </summary>
public static class FolderArchive
{
    public const int FileLimit = 60_000;
    public const int FolderLimit = 15_000;
    public const int MaxDepth = 48;

    public static FolderSnapshot Index(
        string picked,
        CancellationToken ct = default,
        int fileBudget = FileLimit,
        int folderBudget = FolderLimit,
        IDirectoryIdentitySource? identities = null)
    {
        IDirectoryIdentitySource source = identities ?? DirectoryIdentitySource.Default;
        ct.ThrowIfCancellationRequested();

        string root = ArchivePath.Canonical(picked);
        DirectoryIdentity rootId = source.TryGet(root)
            ?? throw new ReadIssueException("档案目录已移动、不可读或变成链接。");

        var sections = new Dictionary<string, IReadOnlyList<Entry>>(ArchivePath.Comparer);
        var directoryIds = new Dictionary<string, DirectoryIdentity>(ArchivePath.Comparer);
        int blocked = 0, folders = 0, total = 0;
        bool capped = false;

        FolderNode? Walk(string dir, int depth)
        {
            ct.ThrowIfCancellationRequested();
            DirectoryIdentity? identity = source.TryGet(dir);
            if (identity is null) { blocked++; return null; }

            FolderNode? DiscardMovedFolder()
            {
                foreach (string key in sections.Keys.Where(k => ArchivePath.Inside(k, dir)).ToArray())
                {
                    sections.Remove(key);
                    directoryIds.Remove(key);
                }
                blocked++;
                return null;
            }

            folders++;
            string[] items;
            try
            {
                items = Directory.EnumerateFileSystemEntries(dir).ToArray();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (depth == 0)
                    throw new ReadIssueException($"无法读取所选文件夹：{error.Message}");
                blocked++;
                return null;
            }
            Array.Sort(items, (a, b) => NaturalComparer.Instance.Compare(Path.GetFileName(a), Path.GetFileName(b)));

            var entries = new List<Entry>();
            var children = new List<FolderNode>();
            string detail = ArchivePath.Relative(dir, root);

            foreach (string item in items)
            {
                ct.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(item);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    blocked++;
                    continue;
                }
                string name = Path.GetFileName(item);
                if (name.StartsWith('.') || attributes.HasFlag(FileAttributes.Hidden)) continue;
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item));

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    if (depth >= MaxDepth || folders >= Math.Max(1, folderBudget)) capped = true;
                    else if (Walk(full, depth + 1) is FolderNode child) children.Add(child);
                }
                else
                {
                    if (total >= Math.Max(0, fileBudget)) { capped = true; continue; }
                    total++;
                    var info = new FileInfo(full);
                    entries.Add(new Entry(full, detail, info.Length, info.LastWriteTimeUtc));
                }
            }

            if (source.TryGet(dir) != identity) return DiscardMovedFolder();
            sections[dir] = entries;
            directoryIds[dir] = identity.Value;
            return new FolderNode(dir, children.Count == 0 ? null : children);
        }

        FolderNode? tree = Walk(root, 0);
        ct.ThrowIfCancellationRequested();
        if (tree is null || source.TryGet(root) != rootId)
            throw new ReadIssueException("扫描期间档案根目录被移动或替换，请重新选择。");

        IReadOnlyList<string> populated = sections
            .Where(pair => pair.Value.Count != 0)
            .Select(pair => pair.Key)
            .OrderBy(path => path, NaturalComparer.Instance)
            .ToArray();

        return new FolderSnapshot(tree, sections, populated, directoryIds, blocked, capped);
    }

    /// <summary>Resolves a remembered folder, refusing links and paths outside the root.</summary>
    public static string ValidatedTarget(string target, string root)
    {
        string realRoot = ArchivePath.Canonical(root);
        string expected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        string real = ArchivePath.Canonical(expected);
        if (!ArchivePath.Inside(expected, realRoot) ||
            !string.Equals(expected, real, ArchivePath.Comparison) ||
            !Directory.Exists(real))
        {
            throw new ReadIssueException("目标文件夹已移动、是链接，或不在当前档案目录内。请刷新后再选。");
        }
        return real;
    }

    public static bool Exists(string path) =>
        File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
}
