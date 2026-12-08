namespace LabArchive.App;

/// <summary>
/// Maps the semantic icon keys from the core to Segoe Fluent glyphs. Keys without a distinct
/// glyph fall back to the document glyph; the kind name next to it still tells them apart.
/// </summary>
public static class Glyphs
{
    private static readonly string Document = From(0xE8A5);
    private static readonly string Picture = From(0xE91B);
    private static readonly string Grid = From(0xE8FD);
    private static readonly string Slides = From(0xE786);

    public static string For(string iconKey) => iconKey switch
    {
        "image" => Picture,
        "table" => Grid,
        "slides" => Slides,
        _ => Document,
    };

    private static string From(int codePoint) => char.ConvertFromUtf32(codePoint);
}
