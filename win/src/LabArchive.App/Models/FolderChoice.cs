namespace LabArchive.App.Models;

/// <summary>A folder shown in the sidebar tree. The tree renders the name through ToString().</summary>
public sealed record FolderChoice(string Name, string Path)
{
    public override string ToString() => Name;
}
