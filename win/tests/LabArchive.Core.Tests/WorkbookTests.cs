using System.IO.Compression;
using System.Text;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

/// <summary>Builds small workbooks in memory so the reader and the writer can be pinned down.</summary>
internal sealed class XlsxBuilder
{
    private readonly Dictionary<string, string> _parts = new(StringComparer.Ordinal);

    public XlsxBuilder Add(string name, string xml)
    {
        _parts[name] = xml;
        return this;
    }

    public byte[] Build()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string xml) in _parts)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using Stream stream = entry.Open();
                byte[] bytes = new UTF8Encoding(false).GetBytes(xml);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        return buffer.ToArray();
    }

    public const string ContentTypes = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
        <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
        <Default Extension="xml" ContentType="application/xml"/>
        <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
        </Types>
        """;

    public const string RootRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
        <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    public const string Workbook = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
        <sheets><sheet name="数据" sheetId="1" r:id="rId1"/></sheets>
        </workbook>
        """;

    public const string WorkbookRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
        <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
        </Relationships>
        """;

    public const string Sheet = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
        <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="inlineStr"><is><t>内联</t></is></c></row>
        <row r="2"><c r="A2" s="1"><v>12.5</v></c><c r="B2" t="b"><v>1</v></c><c r="C2"><f>SUM(A2:A2)</f><v>12.5</v></c><c r="D2" t="e"><v>#DIV/0!</v></c></row>
        </sheetData></worksheet>
        """;

    public const string SharedStrings = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="1" uniqueCount="1"><si><t>共享</t></si></sst>
        """;

    public const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <fonts count="2"><font/><font><b/><color rgb="FF112233"/></font></fonts>
        <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFAABBCC"/></patternFill></fill></fills>
        <cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0"/><xf numFmtId="2" fontId="1" fillId="1"/></cellXfs>
        </styleSheet>
        """;

    public static byte[] Standard() => new XlsxBuilder()
        .Add("[Content_Types].xml", ContentTypes)
        .Add("_rels/.rels", RootRels)
        .Add("xl/workbook.xml", Workbook)
        .Add("xl/_rels/workbook.xml.rels", WorkbookRels)
        .Add("xl/worksheets/sheet1.xml", Sheet)
        .Add("xl/sharedStrings.xml", SharedStrings)
        .Add("xl/styles.xml", Styles)
        .Build();
}

public class WorkbookTests
{
    private static Dictionary<string, byte[]> Entries(byte[] archive)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using Stream stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            result[entry.FullName] = buffer.ToArray();
        }
        return result;
    }

    [Fact]
    public void Every_cell_kind_is_read()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        WorkbookSheet sheet = Assert.Single(book.Sheets);

        Assert.Equal("数据", sheet.Name);
        Assert.Equal("共享", sheet.Cells["A1"]);
        Assert.Equal("内联", sheet.Cells["B1"]);
        Assert.Equal("12.5", sheet.Cells["A2"]);
        Assert.Equal("TRUE", sheet.Cells["B2"]);
        Assert.Equal("#DIV/0!", sheet.Cells["D2"]);
        Assert.Contains("C2", sheet.Formulas);
        Assert.Contains("D2", sheet.Errors);
        Assert.Equal(2, sheet.RowCount);
        Assert.Equal(4, sheet.ColumnCount);
    }

    [Fact]
    public void Styles_are_read_for_display()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        SheetLook look = book.LookOf(book.Sheets[0].Id, "A2");

        Assert.True(look.Bold);
        Assert.Equal(2, look.NumberFormat);
        Assert.Equal("FF112233", look.Foreground);
        Assert.Equal("FFAABBCC", look.Background);
        Assert.Equal("12.50", look.Render("12.5"));
        Assert.Equal("文字", look.Render("文字"));
    }

    [Fact]
    public void An_untouched_workbook_is_returned_as_is()
    {
        byte[] archive = XlsxBuilder.Standard();
        Workbook book = Workbook.Parse(archive);

        Assert.Same(archive, book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>()));
    }

    [Fact]
    public void Editing_a_number_keeps_every_other_part_byte_for_byte()
    {
        byte[] archive = XlsxBuilder.Standard();
        Workbook book = Workbook.Parse(archive);
        string sheetId = book.Sheets[0].Id;

        byte[] edited = book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [sheetId] = new Dictionary<string, string> { ["A2"] = "20" },
        });

        Workbook reread = Workbook.Parse(edited);
        Assert.Equal("20", reread.Sheets[0].Cells["A2"]);
        Assert.Equal("共享", reread.Sheets[0].Cells["A1"]);
        Assert.Equal("12.5", reread.Sheets[0].Cells["C2"]);

        Dictionary<string, byte[]> before = Entries(archive);
        Dictionary<string, byte[]> after = Entries(edited);
        foreach (string name in before.Keys.Where(n => n != "xl/worksheets/sheet1.xml"))
            Assert.Equal(before[name], after[name]);
    }

    [Fact]
    public void A_string_edit_becomes_inline_and_leaves_the_shared_table_alone()
    {
        byte[] archive = XlsxBuilder.Standard();
        Workbook book = Workbook.Parse(archive);
        string sheetId = book.Sheets[0].Id;

        byte[] edited = book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [sheetId] = new Dictionary<string, string> { ["A1"] = "新的文字" },
        });

        Workbook reread = Workbook.Parse(edited);
        Assert.Equal("新的文字", reread.Sheets[0].Cells["A1"]);
        Assert.Equal(Entries(archive)["xl/sharedStrings.xml"], Entries(edited)["xl/sharedStrings.xml"]);
    }

    [Fact]
    public void A_cell_that_did_not_change_is_not_rewritten()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        string sheetId = book.Sheets[0].Id;

        byte[] edited = book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [sheetId] = new Dictionary<string, string> { ["A2"] = "12.5" },
        });

        Assert.Same(book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>()), edited);
    }

    [Fact]
    public void Editing_the_second_sheet_keeps_the_first_sheet_and_styles_byte_for_byte()
    {
        string twoSheets = XlsxBuilder.Workbook.Replace("</sheets>",
            "<sheet name=\"备注\" sheetId=\"2\" r:id=\"rId2\"/></sheets>");
        string relationships = XlsxBuilder.WorkbookRels.Replace("</Relationships>",
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/></Relationships>");
        const string second = """
            <?xml version="1.0" encoding="UTF-8"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
            <row r="1"><c r="A1" t="inlineStr"><is><t>操作员</t></is></c></row>
            <row r="2"><c r="A2" t="inlineStr"><is><t>FT</t></is></c></row>
            </sheetData></worksheet>
            """;
        byte[] archive = new XlsxBuilder()
            .Add("[Content_Types].xml", XlsxBuilder.ContentTypes)
            .Add("_rels/.rels", XlsxBuilder.RootRels)
            .Add("xl/workbook.xml", twoSheets)
            .Add("xl/_rels/workbook.xml.rels", relationships)
            .Add("xl/worksheets/sheet1.xml", XlsxBuilder.Sheet)
            .Add("xl/worksheets/sheet2.xml", second)
            .Add("xl/sharedStrings.xml", XlsxBuilder.SharedStrings)
            .Add("xl/styles.xml", XlsxBuilder.Styles)
            .Build();
        Workbook book = Workbook.Parse(archive);

        byte[] edited = book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [book.Sheets[1].Id] = new Dictionary<string, string> { ["A2"] = "复核正常" },
        });

        Workbook reread = Workbook.Parse(edited);
        Assert.Equal("复核正常", reread.Sheets[1].Cells["A2"]);
        Assert.Equal("共享", reread.Sheets[0].Cells["A1"]);
        Assert.Contains("C2", reread.Sheets[0].Formulas);
        Dictionary<string, byte[]> before = Entries(archive);
        Dictionary<string, byte[]> after = Entries(edited);
        Assert.Equal(before["xl/worksheets/sheet1.xml"], after["xl/worksheets/sheet1.xml"]);
        Assert.Equal(before["xl/styles.xml"], after["xl/styles.xml"]);
        Assert.Equal(2, reread.LookOf(reread.Sheets[0].Id, "A2").NumberFormat);
    }

    [Fact]
    public void A_formula_cell_cannot_be_edited()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        string sheetId = book.Sheets[0].Id;

        ReadIssueException error = Assert.Throws<ReadIssueException>(() =>
            book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                [sheetId] = new Dictionary<string, string> { ["C2"] = "1" },
            }));
        Assert.Contains("C2", error.Message);
    }

    [Fact]
    public void An_error_cell_cannot_be_edited()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        string sheetId = book.Sheets[0].Id;

        Assert.Throws<ReadIssueException>(() =>
            book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                [sheetId] = new Dictionary<string, string> { ["D2"] = "1" },
            }));
    }

    [Fact]
    public void A_cell_that_does_not_exist_cannot_be_edited()
    {
        Workbook book = Workbook.Parse(XlsxBuilder.Standard());
        string sheetId = book.Sheets[0].Id;

        Assert.Throws<ReadIssueException>(() =>
            book.Encoded(new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                [sheetId] = new Dictionary<string, string> { ["Z9"] = "1" },
            }));
    }

    [Fact]
    public void A_workbook_with_macros_is_refused()
    {
        byte[] archive = new XlsxBuilder()
            .Add("[Content_Types].xml", XlsxBuilder.ContentTypes)
            .Add("_rels/.rels", XlsxBuilder.RootRels)
            .Add("xl/workbook.xml", XlsxBuilder.Workbook)
            .Add("xl/_rels/workbook.xml.rels", XlsxBuilder.WorkbookRels)
            .Add("xl/worksheets/sheet1.xml", XlsxBuilder.Sheet)
            .Add("xl/vbaProject.bin", "binary")
            .Build();

        Assert.Throws<ReadIssueException>(() => Workbook.Parse(archive));
    }

    [Fact]
    public void A_protected_workbook_is_refused()
    {
        const string protectedBook = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
            <workbookProtection workbookPassword="hash"/>
            <sheets><sheet name="数据" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """;
        byte[] archive = new XlsxBuilder()
            .Add("[Content_Types].xml", XlsxBuilder.ContentTypes)
            .Add("_rels/.rels", XlsxBuilder.RootRels)
            .Add("xl/workbook.xml", protectedBook)
            .Add("xl/_rels/workbook.xml.rels", XlsxBuilder.WorkbookRels)
            .Add("xl/worksheets/sheet1.xml", XlsxBuilder.Sheet)
            .Build();

        Assert.Throws<ReadIssueException>(() => Workbook.Parse(archive));
    }

    [Fact]
    public void An_external_link_is_refused()
    {
        const string rels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            <Relationship Id="rId9" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLink" Target="other.xlsx" TargetMode="External"/>
            </Relationships>
            """;
        byte[] archive = new XlsxBuilder()
            .Add("[Content_Types].xml", XlsxBuilder.ContentTypes)
            .Add("_rels/.rels", XlsxBuilder.RootRels)
            .Add("xl/workbook.xml", XlsxBuilder.Workbook)
            .Add("xl/_rels/workbook.xml.rels", rels)
            .Add("xl/worksheets/sheet1.xml", XlsxBuilder.Sheet)
            .Build();

        Assert.Throws<ReadIssueException>(() => Workbook.Parse(archive));
    }

    [Fact]
    public void An_entity_declaration_is_refused()
    {
        const string sheet = """
            <?xml version="1.0"?>
            <!DOCTYPE worksheet [<!ENTITY x "boom">]>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData/></worksheet>
            """;
        byte[] archive = new XlsxBuilder()
            .Add("[Content_Types].xml", XlsxBuilder.ContentTypes)
            .Add("_rels/.rels", XlsxBuilder.RootRels)
            .Add("xl/workbook.xml", XlsxBuilder.Workbook)
            .Add("xl/_rels/workbook.xml.rels", XlsxBuilder.WorkbookRels)
            .Add("xl/worksheets/sheet1.xml", sheet)
            .Build();

        Assert.Throws<ReadIssueException>(() => Workbook.Parse(archive));
    }

    [Fact]
    public void Load_reads_a_real_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"workbook-{Guid.NewGuid():N}.xlsx");
        try
        {
            File.WriteAllBytes(path, XlsxBuilder.Standard());
            Workbook book = Workbook.Load(path);
            Assert.Equal("共享", book.Sheets[0].Cells["A1"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_file_that_is_not_xlsx_is_refused()
    {
        string path = Path.Combine(Path.GetTempPath(), $"workbook-{Guid.NewGuid():N}.xls");
        try
        {
            File.WriteAllBytes(path, XlsxBuilder.Standard());
            Assert.Throws<ReadIssueException>(() => Workbook.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class XlsxTextTests
{
    [Theory]
    [InlineData("普通文字")]
    [InlineData("带_下划线")]
    [InlineData("回车\r换行")]
    [InlineData("_x0041_形状")]
    public void Text_survives_a_round_trip(string value)
    {
        Assert.Equal(value, XlsxText.Decode(XlsxText.Encode(value)));
    }

    [Fact]
    public void A_stored_escape_is_read_back_as_the_character()
    {
        Assert.Equal("A", XlsxText.Decode("_x0041_"));
        Assert.Equal("\r", XlsxText.Decode("_x000D_"));
    }
}
