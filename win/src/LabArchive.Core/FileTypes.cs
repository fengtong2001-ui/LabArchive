namespace LabArchive.Core;

public enum SpecialistApp
{
    Prism,
    Illustrator,
    FlowJo,
}

/// <summary>File categories shown as the filter chips in the list header.</summary>
public enum EntryKind
{
    Prism,
    Vector,
    Flow,
    Image,
    Table,
    Document,
    Instrument,
    Other,
}

public static class FileTypes
{
    public static readonly IReadOnlySet<string> Image =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "tif", "tiff", "gif", "heic", "bmp", "webp" };
    public static readonly IReadOnlySet<string> Text =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "txt", "md", "log", "json", "xml", "yaml", "yml", "rtf" };
    public static readonly IReadOnlySet<string> Sheet =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "csv", "tsv", "xlsx" };
    public static readonly IReadOnlySet<string> Instrument =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "czi", "nd2", "lif", "lsm", "oib", "oif" };

    public static SpecialistApp? Specialist(string extension) => extension.ToLowerInvariant() switch
    {
        "prism" or "pzfx" or "pzf" => SpecialistApp.Prism,
        "ai" or "ait" or "eps" or "svg" => SpecialistApp.Illustrator,
        "wsp" or "jo" or "acs" or "fcs" or "wspt" or "lmd" => SpecialistApp.FlowJo,
        _ => null,
    };

    public static string DisplayName(SpecialistApp app) => app switch
    {
        SpecialistApp.Prism => "Prism",
        SpecialistApp.Illustrator => "矢量设计",
        SpecialistApp.FlowJo => "流式数据",
        _ => "其他",
    };

    /// <summary>Semantic icon key; the WinUI layer maps it to a Segoe Fluent glyph.</summary>
    public static string IconKey(SpecialistApp? app, string extension, EntryKind kind) => app switch
    {
        SpecialistApp.Prism => "chart",
        SpecialistApp.Illustrator => "bezier",
        SpecialistApp.FlowJo => "flow",
        _ => extension.ToLowerInvariant() switch
        {
            "pptx" => "slides",
            "pdf" or "docx" => "doc",
            _ when Image.Contains(extension) => "image",
            _ when Sheet.Contains(extension) => "table",
            _ when Instrument.Contains(extension) => "instrument",
            _ => kind == EntryKind.Document ? "doc" : "file",
        },
    };

    public static string KindName(EntryKind kind) => kind switch
    {
        EntryKind.Prism => "Prism",
        EntryKind.Vector => "矢量设计",
        EntryKind.Flow => "流式数据",
        EntryKind.Image => "图片",
        EntryKind.Table => "数据表",
        EntryKind.Document => "文档",
        EntryKind.Instrument => "仪器原件",
        _ => "其他",
    };

    public static EntryKind Classify(string extension)
    {
        SpecialistApp? app = Specialist(extension);
        if (app is not null) return app switch
        {
            SpecialistApp.Prism => EntryKind.Prism,
            SpecialistApp.Illustrator => EntryKind.Vector,
            _ => EntryKind.Flow,
        };
        if (Image.Contains(extension)) return EntryKind.Image;
        if (Sheet.Contains(extension) || extension is "xls" or "et" or "numbers") return EntryKind.Table;
        if (Instrument.Contains(extension)) return EntryKind.Instrument;
        if (extension is "pdf" or "docx" or "pptx" or "doc" or "wps" or "ppt" or "dps" || Text.Contains(extension))
            return EntryKind.Document;
        return EntryKind.Other;
    }
}
