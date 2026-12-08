using System.Text;

namespace LabArchive.Core;

public sealed record TextPreview(string Text, bool Truncated);

/// <summary>
/// Byte-limited text preview. A file longer than the limit must not display half a UTF-8 scalar or
/// half a UTF-16 pair as if it were complete text, so it is trimmed back to a valid boundary.
/// </summary>
public static class TextPreviewReader
{
    public const int DefaultLimit = 1_000_000;

    private static readonly Encoding Gb18030 = CreateGb18030();

    public static TextPreview? Read(string path, int limit = DefaultLimit)
    {
        if (limit <= 0) return null;
        byte[] data;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            data = ReadUpTo(stream, (long)limit + 1);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (data.Length <= limit)
            return Decode(data) is string whole ? new TextPreview(whole, false) : null;

        byte[] prefix = data[..limit];
        bool utf16 = prefix.Length >= 2 &&
            ((prefix[0] == 0xFF && prefix[1] == 0xFE) || (prefix[0] == 0xFE && prefix[1] == 0xFF));
        int lastDrop = Math.Min(3, prefix.Length);
        for (int drop = 0; drop <= lastDrop; drop++)
        {
            byte[] part = prefix[..(prefix.Length - drop)];
            if (utf16 && part.Length < 2) break;
            string? decoded = utf16 ? DecodeUtf16(part) : TextFile.TryDecode(part, ArchiveEncoding.Utf8);
            if (decoded is not null) return new TextPreview(decoded, true);
        }
        return Decode(prefix) is string fallback ? new TextPreview(fallback, true) : null;
    }

    private static byte[] ReadUpTo(Stream stream, long count)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        while (buffer.Length < count)
        {
            int want = (int)Math.Min(chunk.Length, count - buffer.Length);
            int read = stream.Read(chunk, 0, want);
            if (read <= 0) break;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static string? Decode(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return TextFile.TryDecode(data[3..], ArchiveEncoding.Utf8);
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return TextFile.TryDecode(data[2..], ArchiveEncoding.Utf16LE);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return TextFile.TryDecode(data[2..], ArchiveEncoding.Utf16BE);
        return TextFile.TryDecode(data, ArchiveEncoding.Utf8) ?? TryGb18030(data);
    }

    private static string? DecodeUtf16(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return TextFile.TryDecode(data[2..], ArchiveEncoding.Utf16LE);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return TextFile.TryDecode(data[2..], ArchiveEncoding.Utf16BE);
        return null;
    }

    private static string? TryGb18030(byte[] data)
    {
        try
        {
            return Gb18030.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static Encoding CreateGb18030()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(54936, EncoderFallback.ReplacementFallback, DecoderFallback.ExceptionFallback);
    }
}
