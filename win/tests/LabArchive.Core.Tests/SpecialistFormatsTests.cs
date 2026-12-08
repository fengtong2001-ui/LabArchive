using System.Text;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

public class SpecialistFormatsTests
{
    private const string Header = "Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n";
    private const string PrismFixture = """
<?xml version="1.0" encoding="UTF-8"?>
<GraphPadPrismFile PrismXMLVersion="5.00">
  <TableSequence><Ref ID="Table0" /></TableSequence>
  <Table ID="Table0" TableType="OneWay" YFormat="replicates" Replicates="1">
    <Title>原始实验</Title><YColumn><Title>对照</Title><Subcolumn><d>4</d><d>8</d><d Excluded="1">13</d></Subcolumn></YColumn>
    <YColumn><Title>处理</Title><Subcolumn><d>5</d><d>9</d></Subcolumn></YColumn>
  </Table><Template>opaqueDontRewrite</Template>
</GraphPadPrismFile>
""";

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
    private static string Text(string path) => File.ReadAllText(path);

    private static string FcsFixture(byte[] text)
    {
        int end = 57 + text.Length;
        string header = "FCS3.1    " + 58.ToString("D8") + end.ToString("D8") + new string(' ', 32);
        Assert.Equal(58, header.Length);
        return header + Encoding.ASCII.GetString(text);
    }

    [Fact]
    public void Prism_roundtrip_replaces_only_numeric_text_and_preserves_opaque_bytes()
    {
        using var dir = new TempDir();
        string source = dir.File("分组.pzfx", PrismFixture);
        string original = File.ReadAllText(source);
        PrismBook book = PrismBook.Load(source);
        PrismSheet sheet = Assert.Single(book.Sheets);
        Assert.Equal(4, sheet.EditableCells.Count);
        Assert.Equal("5", sheet.Cells["B2"]);
        Assert.Equal("对照", sheet.Cells["A1"]);
        Assert.Equal("13", sheet.Cells["A4"]);
        Assert.True(book.CanWrite);
        string output = Path.Combine(dir.Path, "分组副本.pzfx");
        book.Write(output, new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["Table0"] = new Dictionary<string, string> { ["A2"] = "44", ["B3"] = "9" }
        });
        Assert.Equal(original.Replace("<d>4</d>", "<d>44</d>"), File.ReadAllText(output));
        Assert.Equal(original, File.ReadAllText(source));
        Assert.Equal("44", PrismBook.Load(output).Sheets[0].Cells["A2"]);
        Assert.Throws<IOException>(() => book.Write(output, new Dictionary<string, IReadOnlyDictionary<string, string>>()));
    }

    [Fact]
    public void Prism_preserves_bom_and_refuses_protected_cells_or_non_pzfx_output()
    {
        using var dir = new TempDir();
        string source = dir.File("bom.pzfx", "");
        File.WriteAllBytes(source, Utf8("\uFEFF" + PrismFixture));
        PrismBook book = PrismBook.Load(source);
        Assert.Throws<ReadIssueException>(() => book.Validate("Table0", new Dictionary<string, string> { ["A4"] = "100" }));
        Assert.Throws<ReadIssueException>(() => book.Validate("Table0", new Dictionary<string, string> { ["A1"] = "标题" }));
        Assert.Throws<ReadIssueException>(() => book.Validate("Table0", new Dictionary<string, string> { ["B2"] = "1;delete" }));
        Assert.Throws<ReadIssueException>(() => book.Validate("Table0", new Dictionary<string, string> { ["B2"] = "1e309" }));
        Assert.Throws<ReadIssueException>(() => book.Validate("missing", new Dictionary<string, string>()));
        Assert.Throws<ReadIssueException>(() => book.Write(Path.Combine(dir.Path, "copy.xml"), new Dictionary<string, IReadOnlyDictionary<string, string>>()));
        string output = Path.Combine(dir.Path, "copy.pzfx");
        book.Write(output, new Dictionary<string, IReadOnlyDictionary<string, string>> { ["Table0"] = new Dictionary<string, string> { ["B2"] = " 1.25e2 " } });
        Assert.True(File.ReadAllBytes(output).AsSpan().StartsWith(Utf8("\uFEFF")));
        Assert.Contains("<d>1.25e2</d>", File.ReadAllText(output));
    }

    [Fact]
    public void Prism_readonly_tables_and_script_templates_never_offer_text_replacement()
    {
        using var dir = new TempDir();
        string scripted = PrismFixture.Replace("<Template>", "<Script>return 1</Script><Template>");
        PrismBook book = PrismBook.Load(dir.File("script.pzfx", scripted));
        Assert.False(book.CanWrite);
        Assert.Empty(Assert.Single(book.Sheets).EditableCells);
        string textTable = PrismFixture.Replace("TableType=\"OneWay\"", "TableType=\"OneWay\" XFormat=\"text\"")
            .Replace("YColumn", "XColumn");
        PrismBook readOnly = PrismBook.Load(dir.File("text.pzfx", textTable));
        Assert.False(readOnly.CanWrite);
        Assert.NotEmpty(Assert.Single(readOnly.Sheets).Cells);
    }

    [Theory]
    [InlineData("<!DOCTYPE GraphPadPrismFile [<!ENTITY x SYSTEM 'file:///C:/secret'>]><GraphPadPrismFile><Table ID='t'><YColumn><Subcolumn><d>&x;</d></Subcolumn></YColumn></Table></GraphPadPrismFile>")]
    [InlineData("<GraphPadPrismFile><Table ID='t'><YColumn><Subcolumn><d>1</d></Subcolumn></YColumn></Table></GraphPadPrismFile><!-- <!ENTITY x> -->")]
    public void Prism_rejects_entity_declarations_before_external_content_can_be_loaded(string xml)
    {
        using var dir = new TempDir();
        Assert.Throws<ReadIssueException>(() => PrismBook.Load(dir.File("bad.pzfx", xml)));
    }

    [Fact]
    public void Xml_limits_reject_excessive_depth_and_oversized_files()
    {
        using var dir = new TempDir();
        string deep = "<GraphPadPrismFile>" + new string('<', 1).Replace("<", "<A>") + new string('>', 1).Replace(">", "</A>") + "</GraphPadPrismFile>";
        for (int i = 0; i < 90; i++) deep = deep.Replace("</GraphPadPrismFile>", "<A></A></GraphPadPrismFile>");
        Assert.Throws<ReadIssueException>(() => PrismBook.Load(dir.File("deep.pzfx", deep)));
        string huge = dir.File("huge.pzfx", "");
        using (var stream = new FileStream(huge, FileMode.Create)) stream.SetLength(12_000_001);
        Assert.Throws<ReadIssueException>(() => PrismBook.Load(huge));
    }

    [Fact]
    public void Fcs_reads_only_first_text_segment_with_escaped_delimiters_and_duplicate_keys()
    {
        using var dir = new TempDir();
        byte[] text = Utf8("|$TOT|2|$PAR|2|$P1N|FSC-A|$P2N|FL1||A|$P2S|FITC|$P1R|1024|$TOT|999|");
        string file = dir.File("测试.fcs", FcsFixture(text) + "EVENT_BYTES_ARE_NOT_METADATA");
        AssaySummary summary = AssayPreview.Fcs(file);
        Assert.Equal(new[] { "2", "FL1|A", "FITC", "" }, summary.Rows[1]);
        Assert.Equal("FSC-A", summary.Rows[0][1]);
        Assert.Contains("2 个事件", summary.Heading);
        Assert.Equal(58 + text.Length, new FileInfo(file).Length - "EVENT_BYTES_ARE_NOT_METADATA".Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Fcs_rejects_bad_offsets_or_incomplete_text(int variant)
    {
        using var dir = new TempDir();
        byte[] text = Utf8("|$TOT|2|$PAR|2|");
        string content = FcsFixture(text);
        if (variant == 0) content = "FCS3.1    " + (58 + text.Length + 100).ToString("D8") + (57 + text.Length).ToString("D8") + new string(' ', 32);
        else content = content[..^1];
        string file = dir.File("bad.fcs", content);
        Assert.Throws<ReadIssueException>(() => AssayPreview.Fcs(file));
    }

    [Fact]
    public void Workspace_checks_local_references_but_never_accepts_remote_or_outside_paths()
    {
        using var dir = new TempDir();
        string root = dir.Path;
        dir.File("实验/测试.fcs", "payload");
        using var outside = new TempDir();
        string foreign = outside.File("foreign.fcs", "x");
        string xml = $"""
            <Workspace><SampleList>
            <Sample><DataSet uri="测试.fcs"/></Sample>
            <Sample><DataSet URI="../缺失.fcs"/></Sample>
            <Sample><DataSet uri="https://example.com/remote.fcs"/></Sample>
            <Sample><DataSet uri="{XmlEscape(foreign)}"/></Sample>
            <Sample><DataSet path="测试.fcs"/></Sample>
            </SampleList></Workspace>
            """;
        AssaySummary summary = AssayPreview.Workspace(dir.File("实验/样本.wsp", xml), root);
        Assert.Equal(5, summary.Rows.Count);
        Assert.Equal("档案内可找到", summary.Rows[0][2]);
        Assert.Equal("未确认在档案内", summary.Rows[1][2]);
        Assert.Equal("未确认在档案内", summary.Rows[2][2]);
        Assert.Equal("未确认在档案内", summary.Rows[3][2]);
        Assert.Equal("档案内可找到", summary.Rows[4][2]);
    }

    [Fact]
    public void ImageJ_receipt_publishes_verified_csv_once_and_refuses_changed_source()
    {
        using var dir = new TempDir();
        string root = dir.Path;
        string image = dir.File("实验/图.tif", "image");
        string spool = Path.Combine(root, "spool"); Directory.CreateDirectory(spool);
        string csv = Path.Combine(spool, "measurement-123-4.csv");
        File.WriteAllText(csv, Header + "图.tif,whole-plane,1,1,1,pixel,4,10,8,12,1\n");
        ImageJReceipt receipt = ImageJReceipt.Create(image, root);
        string output = receipt.Publish(csv);
        Assert.Equal(Path.Combine(root, "实验", "图-测量-123-4.csv"), output);
        Assert.True(File.Exists(csv));
        Assert.Contains(",10,8,12,1", File.ReadAllText(output));
        File.WriteAllText(image, "changed");
        Assert.False(receipt.IsCurrent);
        ReadIssueException error = Assert.Throws<ReadIssueException>(() => receipt.Publish(csv));
        Assert.Contains("原图已经", error.Message);
        Assert.Single(Directory.GetFiles(Path.Combine(root, "实验"), "*.csv"));
    }

    [Fact]
    public void ImageJ_receipt_refuses_replaced_directory_and_never_replaces_same_name_result()
    {
        using var dir = new TempDir();
        string root = dir.Path, experiment = Path.Combine(root, "实验");
        string image = dir.File("实验/图.tif", "image");
        string csv = dir.File("result.csv", Header + "图.tif,area-roi,2,3,4,um,1,10,10,10,0\n");
        ImageJReceipt receipt = ImageJReceipt.Create(image, root);
        string first = receipt.Publish(csv);
        string second = receipt.Publish(csv);
        Assert.NotEqual(first, second);
        Assert.Matches(@"^图-测量-[0-9a-f]{12}\.csv$", Path.GetFileName(second));
        Directory.Move(experiment, Path.Combine(root, "moved"));
        Directory.CreateDirectory(experiment);
        File.WriteAllText(image, "new");
        Assert.Throws<ReadIssueException>(() => receipt.Publish(csv));
        Assert.False(Directory.GetFiles(experiment, "*.csv").Any());
    }

    [Theory]
    [InlineData("another.tif", "whole-plane", "1", "1", "1", "4", "10", "8", "12", "1")]
    [InlineData("图.tif", "line", "1", "1", "1", "4", "10", "8", "12", "1")]
    [InlineData("图.tif", "whole-plane", "0", "1", "1", "4", "10", "8", "12", "1")]
    [InlineData("图.tif", "whole-plane", "1", "1", "1", "0", "10", "8", "12", "1")]
    [InlineData("图.tif", "whole-plane", "1", "1", "1", "4", "NaN", "8", "12", "1")]
    [InlineData("图.tif", "whole-plane", "1", "1", "1", "4", "20", "8", "12", "1")]
    [InlineData("图.tif", "whole-plane", "1", "1", "1", "4", "10", "8", "12", "-1")]
    public void ImageJ_schema_rejects_foreign_or_incoherent_measurements(params string[] fields)
    {
        Assert.Throws<ReadIssueException>(() => ImageJReceipt.Verify(Header + string.Join(',', fields) + "\n", "图.tif"));
    }

    [Fact]
    public void ImageJ_schema_accepts_quoted_unicode_and_rounded_mean()
    {
        ImageJReceipt.Verify(Header + "\"图,像.tif\",area-roi,2,3,4,um,1,0.9999999999999,1,1,0\n", "图,像.tif");
    }

    [Fact]
    public void Spool_ignores_partial_refuses_link_and_publishes_valid_results_exactly_once()
    {
        using var dir = new TempDir();
        string image = dir.File("实验/图.tif", "image");
        ImageJResultSpool spool = ImageJResultSpool.Create(dir.Path, ImageJReceipt.Create(image, dir.Path));
        File.WriteAllText(Path.Combine(spool.Folder, "measurement-early.part"), "unfinished");
        string good = Path.Combine(spool.Folder, "measurement-1.csv");
        File.WriteAllText(good, Header + "图.tif,whole-plane,1,1,1,pixel,4,10,10,10,0\n");
        string bad = Path.Combine(spool.Folder, "measurement-2.csv");
        File.WriteAllText(bad, Header + "other.tif,whole-plane,1,1,1,pixel,4,10,10,10,0\n");
        string link = Path.Combine(spool.Folder, "measurement-3.csv");
        try { File.CreateSymbolicLink(link, image); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        ImageJDrainResult first = spool.Drain();
        Assert.Single(first.Files); Assert.Equal(2, first.Pending.Count);
        ImageJDrainResult second = spool.Drain();
        Assert.Empty(second.Files); Assert.Empty(second.Pending);
        Assert.True(File.Exists(bad)); Assert.False(File.Exists(good));
        if (File.Exists(link)) Assert.True(System.IO.File.ResolveLinkTarget(link, false) is not null);
        Assert.Single(Directory.GetFiles(Path.Combine(dir.Path, "实验"), "*.csv"));
        spool.RemoveIfEmpty();
        Assert.True(Directory.Exists(spool.Folder));
    }

    [Fact]
    public void Spool_drains_bounded_batches_and_retains_invalid_file()
    {
        using var dir = new TempDir();
        string image = dir.File("实验/图.tif", "image");
        ImageJResultSpool spool = ImageJResultSpool.Create(dir.Path, ImageJReceipt.Create(image, dir.Path));
        for (int i = 1; i <= 10; i++) File.WriteAllText(Path.Combine(spool.Folder, $"measurement-{i}.csv"),
            Header + $"图.tif,whole-plane,1,1,1,pixel,4,{i},{i},{i},0\n");
        File.WriteAllText(Path.Combine(spool.Folder, "measurement-0.csv"), "Incomplete");
        ImageJDrainResult first = spool.Drain(3), second = spool.Drain(3), third = spool.Drain(3), fourth = spool.Drain(3);
        Assert.Equal(2, first.Files.Count); Assert.Single(first.Pending); Assert.True(first.More);
        Assert.Equal(3, second.Files.Count); Assert.Equal(3, third.Files.Count); Assert.Equal(2, fourth.Files.Count); Assert.False(fourth.More);
        Assert.True(File.Exists(Path.Combine(spool.Folder, "measurement-0.csv")));
        Assert.Equal(10, Directory.GetFiles(Path.Combine(dir.Path, "实验"), "*.csv").Length);
    }

    [Fact]
    public void Spool_cleanup_is_empty_only_and_replacement_is_not_processed()
    {
        using var dir = new TempDir();
        string image = dir.File("图.tif", "image");
        ImageJReceipt receipt = ImageJReceipt.Create(image, dir.Path);
        ImageJResultSpool empty = ImageJResultSpool.Create(dir.Path, receipt);
        ImageJResultSpool waiting = ImageJResultSpool.Create(dir.Path, receipt);
        string part = Path.Combine(waiting.Folder, "measurement-1.csv.part"); File.WriteAllText(part, "keep");
        string unknown = Path.Combine(waiting.Folder, "other"); Directory.CreateDirectory(unknown);
        File.WriteAllText(Path.Combine(unknown, "keep.txt"), "keep");
        empty.RemoveIfEmpty(); waiting.RemoveIfEmpty();
        Assert.False(Directory.Exists(empty.Folder)); Assert.Equal("keep", File.ReadAllText(part)); Assert.True(File.Exists(Path.Combine(unknown, "keep.txt")));
        string moved = Path.Combine(dir.Path, "moved"); Directory.Move(waiting.Folder, moved); Directory.CreateDirectory(waiting.Folder);
        Assert.Throws<ReadIssueException>(() => waiting.Drain());
        Assert.Throws<ReadIssueException>(() => waiting.RemoveIfEmpty());
    }

    [Fact]
    public void Recovery_is_read_only_and_excludes_unknown_names_and_links()
    {
        using var dir = new TempDir();
        Assert.Equal(0, ImageJRecovery.Read(dir.Path).Csv);
        string session = Path.Combine(dir.Path, "ImageJ-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(session);
        string csv = Path.Combine(session, "measurement-1.csv"); File.WriteAllText(csv, "raw");
        File.WriteAllText(Path.Combine(session, "measurement-2.csv.part"), "raw");
        File.WriteAllText(Path.Combine(session, "unknown.csv"), "raw");
        try { File.CreateSymbolicLink(Path.Combine(session, "measurement-3.csv"), csv); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        ImageJRecoveryInventory inventory = ImageJRecovery.Read(dir.Path);
        Assert.Equal(1, inventory.Csv); Assert.Equal(1, inventory.Partial); Assert.Equal(session, Assert.Single(inventory.Sessions));
        Assert.Equal("raw", File.ReadAllText(csv));
    }

    [Fact]
    public void External_handoff_does_not_require_an_installed_application_and_uses_no_shell_arguments()
    {
        using var dir = new TempDir();
        string image = dir.File("实验/图.tif", "image");
        ImageJHandoffPlan plan = ImageJHandoff.Prepare(image, dir.Path);
        Assert.Null(plan.Request.ApplicationPath); Assert.True(plan.Request.UseShellExecute);
        Assert.Equal(Path.GetFullPath(image), plan.Request.Arguments); Assert.Equal(plan.Receipt.File, plan.Request.Arguments);
        Assert.Equal(Path.GetDirectoryName(image), plan.Request.WorkingDirectory);
        string exe = dir.File("ImageJ.exe", "not a real executable");
        ImageJHandoffPlan explicitPlan = ImageJHandoff.Prepare(image, dir.Path, exe);
        Assert.Equal(exe, explicitPlan.Request.ApplicationPath);
        Assert.Throws<ReadIssueException>(() => ImageJHandoff.Prepare(image, dir.Path, image));
        Assert.Throws<ReadIssueException>(() => ImageJHandoff.Prepare(image, dir.Path, Path.Combine(dir.Path, "missing.exe")));
    }

    [Fact]
    public void Output_names_preserve_unicode_boundaries_and_reject_dangerous_windows_names()
    {
        string name = ImageJReceipt.OutputName(Path.Combine("x", new string('染', 100) + ".tif"), Path.Combine("x", "measurement-123-4.csv"));
        Assert.EndsWith("-测量-123-4.csv", name); Assert.True(Encoding.UTF8.GetByteCount(name) <= 255);
        Assert.Equal("测", ExperimentDestination.BoundedStem("测🙂量", 6));
        Assert.Equal("图像-测量-123-4.csv", ImageJReceipt.OutputName(".hidden.tif", "measurement-123-4.csv"));
        Assert.Matches("^x-测量-[0-9a-f]{12}\\.csv$", ImageJReceipt.OutputName("x.tif", "other.csv"));
    }

    private static string XmlEscape(string value) => System.Security.SecurityElement.Escape(value)!;

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LabArchive-specialist-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public string File(string relative, string content)
        {
            string full = System.IO.Path.Combine(Path, relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            System.IO.File.WriteAllText(full, content, new UTF8Encoding(false));
            return full;
        }
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
