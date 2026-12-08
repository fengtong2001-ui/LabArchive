using System.Text;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "labarchive-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string text) =>
        File(relative, new UTF8Encoding(false).GetBytes(text));

    public string File(string relative, byte[] bytes)
    {
        string full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, bytes);
        return full;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class DelimitedTests
{
    [Theory]
    [InlineData("semicolon.csv", "\"样本,编号\";结果\r\nS01;10,5\r\n", ';')]
    [InlineData("multiline.csv", "\"样本\r\n,编号\";结果\r\nS01;10,5\r\n", ';')]
    [InlineData("comma.csv", "\"样本;编号\",结果\r\nS01,\"10,5\"\r\n", ',')]
    [InlineData("forced.tsv", "样本,编号\t结果\r\nS01\t10,5\r\n", '\t')]
    public void Dialect_quotedFirstRecord_selects_separator(string name, string text, char separator)
    {
        using var dir = new TempDir();
        string path = dir.File(name, text);

        DelimitedTable opened = DelimitedTable.Load(path);
        Assert.Equal(separator, opened.Separator);
        Assert.Equal("10,5", opened.Cells["B2"]);

        File.WriteAllBytes(path, opened.Encoded(new Dictionary<string, string> { ["B2"] = "11,5" }));
        Assert.Equal("11,5", DelimitedTable.Load(path).Cells["B2"]);
    }

    [Fact]
    public void Raw_preservation_keeps_untouched_bytes_terminators_and_utf16be_bom()
    {
        const string raw = "\"样本\";说明\r\nS01;\"一行\n第二行\"\nS02;保留 ";
        var source = new TextFile(raw, ArchiveEncoding.Utf16BE, new byte[] { 0xFE, 0xFF });
        DelimitedTable model = DelimitedTable.Parse(source, ';');

        Assert.Equal(source.Encoded(raw), model.Encoded(new Dictionary<string, string>()));

        Assert.Equal(
            source.Encoded("\"样本\";说明\r\nS-02;\"一行\n第二行\"\nS02;保留 "),
            model.Encoded(new Dictionary<string, string> { ["A2"] = "S-02" }));

        Assert.Equal(
            source.Encoded(raw + "\r\nS03"),
            model.Encoded(new Dictionary<string, string> { ["A4"] = "S03" }));
    }

    [Theory]
    [InlineData("标识\nS01", "A2", "标识\n\"\"")]
    [InlineData("S01", "A1", "\"\"")]
    [InlineData("A\r\nB\r\n", "A2", "A\r\n\r\n")]
    [InlineData("A", "A3", "A\n\n\"\"")]
    public void Empty_record_clearing_keeps_position(string original, string address, string expected)
    {
        var source = new TextFile(original, ArchiveEncoding.Utf8, Array.Empty<byte>());
        byte[] bytes = DelimitedTable.Parse(source, ',').Encoded(new Dictionary<string, string> { [address] = "" });
        Assert.Equal(new UTF8Encoding(false).GetBytes(expected), bytes);

        DelimitedTable roundtrip = DelimitedTable.Parse(
            new TextFile(Encoding.UTF8.GetString(bytes), ArchiveEncoding.Utf8, Array.Empty<byte>()), ',');
        DelimitedTable target = DelimitedTable.Parse(
            new TextFile(expected, ArchiveEncoding.Utf8, Array.Empty<byte>()), ',');
        Assert.Equal(Rows(target), Rows(roundtrip));
    }

    [Fact]
    public void Clearing_the_last_two_cells_keeps_one_empty_record()
    {
        var source = new TextFile("A\nB,C", ArchiveEncoding.Utf8, Array.Empty<byte>());
        byte[] bytes = DelimitedTable.Parse(source, ',').Encoded(
            new Dictionary<string, string> { ["A2"] = "", ["B2"] = "" });
        Assert.Equal(new UTF8Encoding(false).GetBytes("A\n,"), bytes);
    }

    [Fact]
    public void Empty_file_stays_empty()
    {
        var source = new TextFile("", ArchiveEncoding.Utf8, Array.Empty<byte>());
        Assert.Empty(DelimitedTable.Parse(source, ',').Encoded(new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("CSV", "\"样本,号\";测量\r\nS01;12,5\r\n")]
    [InlineData("csv", "\"样本\n,号\";测量\nS01;12,5")]
    [InlineData("tsv", "标识,替代\t测量\r\nS01\t12,5")]
    [InlineData("csv", "样本\n\"\"")]
    [InlineData("csv", "\"\"")]
    public void Preview_and_editor_agree_on_terminal_blank_records(string extension, string text)
    {
        char separator = DelimitedTable.DelimiterFor(extension, text);
        DelimitedTable editor = DelimitedTable.Parse(new TextFile(text, ArchiveEncoding.Utf8, Array.Empty<byte>()), separator);
        List<List<string>> preview = DelimitedPreview.Parse(text, separator);
        List<IReadOnlyList<string>> rows = Rows(editor);
        Assert.Equal(rows.Count, preview.Count);
        for (int r = 0; r < preview.Count; r++)
            Assert.Equal(rows[r], preview[r]);
    }

    internal static List<IReadOnlyList<string>> Rows(DelimitedTable table) =>
        table.Rows.Select(r => (IReadOnlyList<string>)r.ToList()).ToList();
}

public class TextFileTests
{
    public static IEnumerable<object[]> MalformedFiles => new[]
    {
        new object[] { new byte[] { 0xEF, 0xBB, 0xBF, 65, 0, 66 } },
        new object[] { new byte[] { 0xFF, 0xFE, 65, 0, 0, 0 } },
        new object[] { new byte[] { 0xFE, 0xFF, 0, 65, 0 } },
        new object[] { new byte[] { 0xEF, 0xBB, 0xBF, 0xC0, 0 } },
    };

    [Theory]
    [MemberData(nameof(MalformedFiles))]
    public void Malformed_or_binary_files_are_rejected(byte[] bytes)
    {
        using var dir = new TempDir();
        string path = dir.File("file.txt", bytes);
        Assert.Throws<ReadIssueException>(() => TextFile.Load(path));
    }

    [Theory]
    [InlineData(ArchiveEncoding.Utf8, new byte[] { 0xEF, 0xBB, 0xBF })]
    [InlineData(ArchiveEncoding.Utf16LE, new byte[] { 0xFF, 0xFE })]
    [InlineData(ArchiveEncoding.Utf16BE, new byte[] { 0xFE, 0xFF })]
    public void Bom_encoding_survives_a_roundtrip(ArchiveEncoding encoding, byte[] bom)
    {
        using var dir = new TempDir();
        string path = dir.File("file.txt", Array.Empty<byte>());
        const string sample = "UTF: 文本 \U0001D11E\r\n";
        var document = new TextFile(sample, encoding, bom);
        File.WriteAllBytes(path, document.Encoded(sample));

        TextFile loaded = TextFile.Load(path);
        Assert.Equal(encoding, loaded.Encoding);
        Assert.Equal(bom, loaded.Bom);
        Assert.Equal(sample, loaded.Value);
    }

    [Fact]
    public void Encoder_refuses_nul_and_enforces_the_exact_byte_limit()
    {
        var utf8 = new TextFile("", ArchiveEncoding.Utf8, new byte[] { 0xEF, 0xBB, 0xBF });
        Assert.Throws<ReadIssueException>(() => utf8.Encoded("A\0B"));
        Assert.Equal(2_000_000, utf8.Encoded(new string('x', 1_999_997)).Length);
        Assert.Throws<ReadIssueException>(() => utf8.Encoded(new string('x', 1_999_998)));
    }

    [Fact]
    public void Gb18030_text_previews_without_a_bom()
    {
        using var dir = new TempDir();
        string path = dir.File("gb.csv", new byte[] { 0xB1, 0xE0, 0xBA, 0xC5, 0x2C, 0x41 });
        TextPreview? preview = TextPreviewReader.Read(path, 100);
        Assert.NotNull(preview);
        Assert.Equal("编号,A", preview!.Text);
        Assert.False(preview.Truncated);
        Assert.Throws<ReadIssueException>(() => TextFile.Load(path));
    }

    [Fact]
    public void Limited_preview_hides_a_truncated_scalar_and_keeps_intact_rows()
    {
        using var dir = new TempDir();
        const string prefix = "编号,说明\r\nS01,完成\r\nS02,\"第一行\n";
        string path = dir.File("cut.csv", prefix + "玻璃仪器\"\r\n");

        TextPreview? utf8 = TextPreviewReader.Read(path, Encoding.UTF8.GetByteCount(prefix) + 1);
        Assert.NotNull(utf8);
        Assert.Equal(prefix, utf8!.Text);
        Assert.True(utf8.Truncated);
        var list = DelimitedPreview.Parse(utf8.Text, ',', truncated: utf8.Truncated);
        Assert.Equal(2, list.Count);
        Assert.Equal(new[] { "编号", "说明" }, list[0]);
        Assert.Equal(new[] { "S01", "完成" }, list[1]);

        const string wide = "编号\r\n\U0001D11E音乐\n";
        byte[] complete = new byte[] { 0xFF, 0xFE }.Concat(new UnicodeEncoding(false, false).GetBytes(wide)).ToArray();
        string widePath = dir.File("wide.txt", complete);
        TextPreview? utf16 = TextPreviewReader.Read(widePath, 2 + Encoding.Unicode.GetByteCount("编号\r\n") + 3);
        Assert.NotNull(utf16);
        Assert.Equal("编号\r\n", utf16!.Text);
        Assert.True(utf16.Truncated);

        string plainPath = dir.File("plain.csv", "A,B\n1,2");
        TextPreview? full = TextPreviewReader.Read(plainPath, 20);
        Assert.NotNull(full);
        Assert.False(full!.Truncated);
        Assert.Equal(2, DelimitedPreview.Parse(full.Text, ',').Count);
    }
}
