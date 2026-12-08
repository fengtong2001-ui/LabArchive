using LabArchive.Core;

namespace LabArchive.App.Models;

/// <summary>One file row. The list only reads it, so nothing here changes after construction.</summary>
public sealed class EntryItem
{
    public EntryItem(Entry entry) => Entry = entry;

    public Entry Entry { get; }
    public string Path => Entry.Path;
    public string Title => Entry.Title;
    public string KindName => Entry.KindName;
    public string Glyph => Glyphs.For(Entry.IconKey);
    public string SizeText => TextFormat.Size(Entry.Size);
    public string ModifiedText => TextFormat.When(Entry.Modified);
}

public sealed record KindOption(string Name, EntryKind? Kind)
{
    public override string ToString() => Name;
}

public sealed record SortOption(string Name, ArchiveSortOrder Order)
{
    public override string ToString() => Name;
}
