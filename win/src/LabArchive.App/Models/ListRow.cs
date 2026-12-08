using Microsoft.UI.Xaml;

namespace LabArchive.App.Models;

/// <summary>
/// One row of the file list: either a folder heading or a file. Keeping both in a single flat
/// list keeps selection and virtualization simple.
/// </summary>
public sealed class ListRow
{
    private ListRow(bool header, string headerTitle, string headerSummary, EntryItem? entry)
    {
        IsHeader = header;
        HeaderTitle = headerTitle;
        HeaderSummary = headerSummary;
        Entry = entry;
    }

    public static ListRow Header(string title, string summary) => new(true, title, summary, null);

    public static ListRow File(EntryItem entry) => new(false, "", "", entry);

    public bool IsHeader { get; }
    public string HeaderTitle { get; }
    public string HeaderSummary { get; }
    public EntryItem? Entry { get; }

    public Visibility HeaderVisibility => IsHeader ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EntryVisibility => IsHeader ? Visibility.Collapsed : Visibility.Visible;

    public string Path => Entry?.Path ?? "";
    public string Title => Entry?.Title ?? "";
    public string KindName => Entry?.KindName ?? "";
    public string Glyph => Entry?.Glyph ?? "";
    public string SizeText => Entry?.SizeText ?? "";
}
