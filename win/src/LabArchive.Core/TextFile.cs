using System.Text;

namespace LabArchive.Core;

public enum ArchiveEncoding
{
    Utf8,
    Utf16LE,
    Utf16BE,
}

/// <summary>
/// Editable text with its exact original encoding. The loader only accepts files it can write back
/// byte for byte, so an edit can never silently change the encoding or truncate the file.
/// </summary>
public sealed class TextFile
{
    public const int MaxBytes = 2_000_000;
    private static readonly byte[] Utf8Bom = { 0xEF, 0xBB, 0xBF };
    private static readonly byte[] Utf16LeBom = { 0xFF, 0xFE };
    private static readonly byte[] Utf16BeBom = { 0xFE, 0xFF };

    public TextFile(string value, ArchiveEncoding encoding, byte[] bom)
    {
        Value = value;
        Encoding = encoding;
        Bom = bom;
    }

    public string Value { get; }
    public ArchiveEncoding Encoding { get; }
    public byte[] Bom { get; }

    public static TextFile Load(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new ReadIssueException("文件大于 2 MB。为避免截断，请用默认应用编辑。");
        byte[] data = File.ReadAllBytes(path);
        if (data.Length > MaxBytes)
            throw new ReadIssueException("文件过大，请用默认应用编辑。");

        foreach ((byte[] prefix, ArchiveEncoding encoding) in new[]
                 {
                     (Utf8Bom, ArchiveEncoding.Utf8),
                     (Utf16LeBom, ArchiveEncoding.Utf16LE),
                     (Utf16BeBom, ArchiveEncoding.Utf16BE),
                 })
        {
            if (!data.AsSpan().StartsWith(prefix)) continue;
            byte[] body = data[prefix.Length..];
            string? value = TryDecode(body, encoding);
            if (value is null || value.Contains('\0') || !EncodeStrict(value, encoding).AsSpan().SequenceEqual(body))
                throw new ReadIssueException("文件包含无效编码或二进制内容；未进入编辑模式。");
            return new TextFile(value, encoding, prefix);
        }

        string? plain = TryDecode(data, ArchiveEncoding.Utf8);
        if (plain is not null && !plain.Contains('\0')) return new TextFile(plain, ArchiveEncoding.Utf8, Array.Empty<byte>());
        throw new ReadIssueException("只支持编辑 UTF-8 或带 BOM 的 UTF-16 文本；请用默认应用打开其它编码。");
    }

    public byte[] Encoded(string value)
    {
        if (value.Contains('\0'))
            throw new ReadIssueException("保存内容包含空字符、超过 2 MB 或无法保留原编码。");
        byte[]? body = TryEncode(value, Encoding);
        if (body is null || body.Length + Bom.Length > MaxBytes)
            throw new ReadIssueException("保存内容包含空字符、超过 2 MB 或无法保留原编码。");
        byte[] output = new byte[Bom.Length + body.Length];
        Bom.CopyTo(output, 0);
        body.CopyTo(output, Bom.Length);
        return output;
    }

    private static byte[] EncodeStrict(string value, ArchiveEncoding encoding) =>
        TryEncode(value, encoding) ?? throw new ReadIssueException("无法保留原编码。");

    public static string? TryDecode(byte[] data, ArchiveEncoding encoding)
    {
        try
        {
            return Strict(encoding).GetString(data);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    public static byte[]? TryEncode(string value, ArchiveEncoding encoding)
    {
        try
        {
            return Strict(encoding).GetBytes(value);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    private static Encoding Strict(ArchiveEncoding encoding) => encoding switch
    {
        ArchiveEncoding.Utf8 => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
        ArchiveEncoding.Utf16LE => new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true),
        ArchiveEncoding.Utf16BE => new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
    };
}
