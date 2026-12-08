using LabArchive.Core;

namespace LabArchive.Core.Tests;

public class IndexerTests
{
    private static string Canon(string path) => ArchivePath.Canonical(path);

    [Fact]
    public void Index_groups_files_per_folder_and_orders_names_naturally()
    {
        using var dir = new TempDir();
        dir.File("项目甲/结果草表.csv", "编号,均值\n0007,12\n");
        dir.File("项目甲/图 2.png", "x");
        dir.File("项目甲/图 10.png", "x");
        dir.File("项目甲/子/笔记.md", "# 笔记");
        dir.File("项目乙/结果草表.csv", "编号,均值\n0008,95\n");
        dir.File(".hidden.txt", "x");

        FolderSnapshot snapshot = FolderArchive.Index(dir.Path);

        Assert.Equal(3, snapshot.PopulatedFolders.Count);
        Assert.False(snapshot.Capped);
        Assert.Equal(0, snapshot.Blocked);

        string first = Canon(Path.Combine(dir.Path, "项目甲"));
        IReadOnlyList<Entry> entries = snapshot.Section(first);
        Assert.Equal(new[] { "图 2.png", "图 10.png", "结果草表.csv" }, entries.Select(e => e.Title));
        Assert.All(entries, e => Assert.Equal("项目甲", e.Detail));

        Entry image = entries.Single(e => e.Title == "图 2.png");
        Assert.Equal(EntryKind.Image, image.Kind);
        Assert.Equal("图片", image.KindName);
        Assert.Equal("image", image.IconKey);

        Entry table = entries.Single(e => e.Title == "结果草表.csv");
        Assert.Equal(EntryKind.Table, table.Kind);
        Assert.Equal("数据表", table.KindName);
    }

    [Fact]
    public void Multiword_search_matches_path_and_name_separately()
    {
        using var dir = new TempDir();
        dir.File("项目甲/结果草表.csv", "a");
        dir.File("项目乙/结果草表.csv", "a");
        dir.File("项目乙/说明.md", "a");

        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root);

        var groups = snapshot.MatchingSections(root, descendants: true, query: "项目乙 草表", kind: null);
        Assert.Single(groups);
        Assert.Equal(Path.Combine(root, "项目乙"), groups[0].Folder);
        Assert.Equal("结果草表.csv", Assert.Single(groups[0].Entries).Title);

        var images = snapshot.MatchingSections(root, descendants: true, query: "项目甲", kind: EntryKind.Image);
        Assert.Empty(images);
    }

    [Fact]
    public void Single_folder_scope_ignores_descendants()
    {
        using var dir = new TempDir();
        dir.File("项目甲/结果草表.csv", "a");
        dir.File("项目甲/子/笔记.md", "a");

        string root = Canon(dir.Path);
        string parent = Path.Combine(root, "项目甲");
        FolderSnapshot snapshot = FolderArchive.Index(root);

        var scoped = snapshot.MatchingSections(parent, descendants: false, query: "", kind: null);
        Assert.Single(scoped);
        Assert.Equal("结果草表.csv", Assert.Single(scoped[0].Entries).Title);

        var deep = snapshot.MatchingSections(parent, descendants: true, query: "", kind: null);
        Assert.Equal(2, deep.Count);
    }

    [Fact]
    public void Visible_entry_follows_scope_query_and_kind()
    {
        using var dir = new TempDir();
        string csv = dir.File("项目甲/结果草表.csv", "a");
        dir.File("项目甲/子/笔记.md", "a");

        string root = Canon(dir.Path);
        string parent = Path.Combine(root, "项目甲");
        FolderSnapshot snapshot = FolderArchive.Index(root);
        string selected = Canon(csv);

        Assert.NotNull(snapshot.VisibleEntry(selected, parent, descendants: false, query: "", kind: null));
        Assert.NotNull(snapshot.VisibleEntry(selected, parent, descendants: false, query: "草表", kind: EntryKind.Table));
        Assert.Null(snapshot.VisibleEntry(selected, parent, descendants: false, query: "草表", kind: EntryKind.Image));
        Assert.Null(snapshot.VisibleEntry(selected, parent, descendants: false, query: "不存在", kind: null));
        Assert.Null(snapshot.VisibleEntry(selected, Path.Combine(root, "项目乙"), descendants: false, query: "", kind: null));
    }

    [Fact]
    public void Ancestors_walk_up_to_the_root()
    {
        using var dir = new TempDir();
        dir.File("甲/乙/笔记.md", "a");

        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root);
        string leaf = Path.Combine(root, "甲", "乙");

        Assert.Equal(new[] { Path.Combine(root, "甲"), root }, snapshot.AncestorsOf(leaf));
        Assert.Empty(snapshot.AncestorsOf(root));
    }

    [Fact]
    public void Restored_folder_falls_back_to_root_when_missing()
    {
        using var dir = new TempDir();
        dir.File("甲/笔记.md", "a");
        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root);

        Assert.Equal(Path.Combine(root, "甲"), snapshot.RestoredFolder(root, Path.Combine(root, "甲")));
        Assert.Equal(root, snapshot.RestoredFolder(root, Path.Combine(root, "已删除")));
        Assert.Equal(root, snapshot.RestoredFolder(root, root));
    }

    [Fact]
    public void Empty_root_is_a_valid_archive()
    {
        using var dir = new TempDir();
        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root);
        Assert.Empty(snapshot.PopulatedFolders);
        Assert.Empty(snapshot.Section(root));
        Assert.Empty(snapshot.MatchingSections(root, descendants: true, query: "", kind: null));
    }

    [Fact]
    public void Hidden_names_are_skipped()
    {
        using var dir = new TempDir();
        dir.File("项目/结果.csv", "a");
        dir.File("项目/.DS_Store", "a");
        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root);
        Assert.Equal(new[] { "结果.csv" }, snapshot.Section(Path.Combine(root, "项目")).Select(e => e.Title));
    }

    [Fact]
    public void File_budget_caps_the_scan_without_losing_the_snapshot()
    {
        using var dir = new TempDir();
        dir.File("项目/a.csv", "a");
        dir.File("项目/b.csv", "a");
        string root = Canon(dir.Path);
        FolderSnapshot snapshot = FolderArchive.Index(root, fileBudget: 1);
        Assert.True(snapshot.Capped);
        Assert.Single(snapshot.Section(Path.Combine(root, "项目")));
    }

    [Fact]
    public void Root_replaced_during_scan_is_refused()
    {
        using var dir = new TempDir();
        dir.File("项目/a.csv", "a");
        string root = Canon(dir.Path);
        int rootReads = 0;
        var identities = new ScriptedIdentities(path =>
            string.Equals(path, root, ArchivePath.Comparison)
                ? (rootReads++ < 2 ? new DirectoryIdentity(1, 1) : new DirectoryIdentity(2, 2))
                : new DirectoryIdentity(1, 1));

        Assert.Throws<ReadIssueException>(() => FolderArchive.Index(root, identities: identities));
    }

    [Fact]
    public void Folder_replaced_during_scan_is_dropped_and_counted()
    {
        using var dir = new TempDir();
        dir.File("项目/a.csv", "a");
        dir.File("其他/b.csv", "a");
        string root = Canon(dir.Path);
        string project = Path.Combine(root, "项目");
        int projectReads = 0;
        var identities = new ScriptedIdentities(path =>
            string.Equals(path, project, ArchivePath.Comparison)
                ? (projectReads++ == 0 ? new DirectoryIdentity(5, 5) : new DirectoryIdentity(6, 6))
                : new DirectoryIdentity(1, 1));

        FolderSnapshot snapshot = FolderArchive.Index(root, identities: identities);
        Assert.Empty(snapshot.Section(project));
        Assert.Equal(1, snapshot.Blocked);
        Assert.Single(snapshot.Section(Path.Combine(root, "其他")));
    }
}

/// <summary>Deterministic identities so replacement timing can be tested without touching a disk.</summary>
internal sealed class ScriptedIdentities : IDirectoryIdentitySource
{
    private readonly Func<string, DirectoryIdentity> _rule;

    public ScriptedIdentities(Func<string, DirectoryIdentity> rule) => _rule = rule;

    public DirectoryIdentity? TryGet(string fullPath) => _rule(fullPath);
}

public class NaturalComparerTests
{
    [Theory]
    [InlineData("图 2.png", "图 10.png")]
    [InlineData("A2", "A10")]
    [InlineData("a2", "a10")]
    public void Digit_runs_compare_by_value(string smaller, string larger)
    {
        Assert.True(NaturalComparer.Instance.Compare(smaller, larger) < 0);
        Assert.True(NaturalComparer.Instance.Compare(larger, smaller) > 0);
    }

    [Fact]
    public void Case_is_ignored_and_equal_values_are_stable()
    {
        Assert.Equal(0, NaturalComparer.Instance.Compare("ABC", "abc"));
        Assert.True(NaturalComparer.Instance.Compare("a2", "a02") < 0);
    }
}
