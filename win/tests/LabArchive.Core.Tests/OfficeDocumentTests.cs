using System.IO.Compression;
using System.Text;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

/// <summary>Builds minimal, valid OOXML packages entirely in memory.</summary>
internal sealed class OoxmlBuilder
{
    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.Ordinal);

    public OoxmlBuilder Add(string name, string text)
    {
        _parts[name] = Encoding.UTF8.GetBytes(text);
        return this;
    }

    public OoxmlBuilder Add(string name, byte[] bytes)
    {
        _parts[name] = bytes;
        return this;
    }

    public byte[] Build()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] bytes) in _parts)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using Stream stream = entry.Open();
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        return buffer.ToArray();
    }

    public const string ContentTypes = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
          <Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/>
          <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>
        </Types>
        """;

    public const string RootRels = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
        </Relationships>
        """;

    public const string Core = """
        <?xml version="1.0" encoding="UTF-8"?>
        <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/">
          <dc:title>实验记录</dc:title>
        </cp:coreProperties>
        """;

    public const string DocumentRels = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"/>
        """;

    public const string Document = """
        <?xml version="1.0" encoding="UTF-8"?>
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
          <w:body><w:p><w:r><w:t>正文</w:t></w:r></w:p></w:body>
        </w:document>
        """;

    public static OoxmlBuilder Docx(string document) => new OoxmlBuilder()
        .Add("[Content_Types].xml", ContentTypes)
        .Add("_rels/.rels", RootRels)
        .Add("docProps/core.xml", Core)
        .Add("word/document.xml", document)
        .Add("word/_rels/document.xml.rels", DocumentRels);

    public const string PresentationRels = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide" Target="slides/slide1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide" Target="slides/slide2.xml"/>
        </Relationships>
        """;

    public const string Presentation = """
        <?xml version="1.0" encoding="UTF-8"?>
        <p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <p:sldIdLst><p:sldId id="256" r:id="rId2"/><p:sldId id="257" r:id="rId1"/></p:sldIdLst>
        </p:presentation>
        """;

    public const string Slide1 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
          <p:cSld><p:spTree><p:sp><p:txBody><a:p><a:r><a:t>第一页</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld>
        </p:sld>
        """;

    public const string Slide2 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
          <p:cSld><p:spTree><p:sp><p:txBody>
            <a:p><a:r><a:t>第二页</a:t></a:r><a:br/><a:r><a:t>换行</a:t></a:r></a:p>
            <a:p><a:r><a:t>项目</a:t></a:r><a:r><a:t>一</a:t></a:r></a:p>
          </p:txBody></p:sp></p:spTree></p:cSld>
        </p:sld>
        """;

    public static OoxmlBuilder Pptx() => new OoxmlBuilder()
        .Add("[Content_Types].xml", ContentTypes)
        .Add("_rels/.rels", RootRels.Replace("word/document.xml", "ppt/presentation.xml").Replace("wordprocessingml.document", "presentationml.presentation"))
        .Add("docProps/core.xml", Core)
        .Add("ppt/presentation.xml", Presentation)
        .Add("ppt/_rels/presentation.xml.rels", PresentationRels)
        .Add("ppt/slides/slide1.xml", Slide1)
        .Add("ppt/slides/slide2.xml", Slide2);
}

public class OfficeDocumentTests
{
    [Fact]
    public void Word_paragraphs_and_table_rows_are_read_in_document_order()
    {
        const string document = """
            <?xml version="1.0" encoding="UTF-8"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p><w:r><w:t>前</w:t><w:tab/><w:t>段</w:t></w:r><w:r><w:br/><w:t>第二行</w:t></w:r></w:p>
                <w:tbl>
                  <w:tr><w:tc><w:p><w:r><w:t>甲</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>乙</w:t></w:r></w:p></w:tc></w:tr>
                  <w:tr><w:tc><w:p><w:r><w:t>丙</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>丁</w:t></w:r></w:p></w:tc></w:tr>
                </w:tbl>
                <w:sdt><w:sdtContent><w:p><w:r><w:t>后</w:t></w:r></w:p></w:sdtContent></w:sdt>
              </w:body>
            </w:document>
            """;
        byte[] archive = OoxmlBuilder.Docx(document)
            .Add("word/header1.xml", "<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:p><w:r><w:t>页眉</w:t></w:r></w:p></w:hdr>")
            .Add("word/comments.xml", "<w:comments xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:comment><w:p><w:r><w:t>批注</w:t></w:r></w:p></w:comment></w:comments>")
            .Build();

        OfficeDocument office = OfficeDocument.Parse(archive);

        Assert.Equal(OfficeDocumentKind.Document, office.Kind);
        Assert.Equal("实验记录", office.Title);
        Assert.Equal(new[] { "前\t段\n第二行", "甲\t乙", "丙\t丁", "后" }, office.Paragraphs);
        Assert.Empty(office.Slides);
        Assert.Equal(string.Join(Environment.NewLine, office.Paragraphs), office.Text);
    }

    [Fact]
    public void Slides_follow_presentation_order_not_part_name_order()
    {
        OfficeDocument office = OfficeDocument.Parse(OoxmlBuilder.Pptx().Build());
        OfficeSlide[] slides = office.Slides.ToArray();

        Assert.Equal(OfficeDocumentKind.Presentation, office.Kind);
        Assert.Equal("实验记录", office.Title);
        Assert.Equal(new[] { 1, 2 }, slides.Select(s => s.Number));
        Assert.Equal("幻灯片 1", slides[0].Label);
        Assert.Equal(new[] { "第二页\n换行", "项目一" }, slides[0].Paragraphs);
        Assert.Equal(new[] { "第一页" }, slides[1].Paragraphs);
        Assert.Equal(new[] { "幻灯片 1", "第二页\n换行", "项目一", "幻灯片 2", "第一页" }, office.Paragraphs);
    }

    [Fact]
    public void Strict_ooxml_namespaces_are_supported()
    {
        const string document = """
            <?xml version="1.0" encoding="UTF-8"?>
            <w:document xmlns:w="http://purl.oclc.org/ooxml/wordprocessingml/main">
              <w:body><w:p><w:r><w:t>严格格式</w:t></w:r></w:p></w:body>
            </w:document>
            """;
        byte[] archive = OoxmlBuilder.Docx(document)
            .Add("[Content_Types].xml", OoxmlBuilder.ContentTypes.Replace(
                "http://schemas.openxmlformats.org/package/2006/content-types",
                "http://purl.oclc.org/ooxml/package/2006/content-types"))
            .Build();

        Assert.Equal("严格格式", Assert.Single(OfficeDocument.Parse(archive).Paragraphs));
    }

    [Theory]
    [InlineData("word/vbaProject.bin")]
    [InlineData("word/activeX/control.xml")]
    [InlineData("word/embeddings/workbook.xlsx")]
    [InlineData("_xmlsignatures/origin.xml")]
    [InlineData("word/externalLinks/link.xml")]
    public void Unsafe_package_parts_are_rejected(string name)
    {
        byte[] archive = OoxmlBuilder.Docx(OoxmlBuilder.Document).Add(name, "unsafe").Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void Macro_enabled_content_type_is_rejected()
    {
        byte[] archive = OoxmlBuilder.Docx(OoxmlBuilder.Document)
            .Add("[Content_Types].xml", OoxmlBuilder.ContentTypes.Replace(
                "wordprocessingml.document.main+xml", "wordprocessingml.document.macroEnabled.main+xml"))
            .Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Theory]
    [InlineData("../escape.xml")]
    [InlineData("word/../../escape.xml")]
    [InlineData("/absolute.xml")]
    [InlineData("word\\backslash.xml")]
    public void Unsafe_part_paths_are_rejected(string name)
    {
        byte[] archive = OoxmlBuilder.Docx(OoxmlBuilder.Document).Add(name, "unsafe").Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void Duplicate_parts_are_rejected()
    {
        byte[] archive = OoxmlBuilder.Docx(OoxmlBuilder.Document)
            .Add("WORD/DOCUMENT.XML", OoxmlBuilder.Document).Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void Entity_declarations_are_rejected_without_resolving_them()
    {
        const string document = """
            <?xml version="1.0"?>
            <!DOCTYPE w:document [<!ENTITY xxe SYSTEM "file:///C:/Windows/win.ini">]>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>&xxe;</w:t></w:r></w:p></w:body>
            </w:document>
            """;
        byte[] archive = OoxmlBuilder.Docx(document).Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void An_oversized_part_is_rejected_even_when_the_zip_is_small()
    {
        string document = OoxmlBuilder.Document.Replace("正文", new string('x', (int)OfficeDocument.PartLimit + 1));
        byte[] archive = OoxmlBuilder.Docx(document).Build();

        Assert.True(archive.Length < OfficeDocument.FileLimit);
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void An_oversized_archive_is_rejected()
    {
        byte[] archive = new byte[(int)OfficeDocument.FileLimit + 1];
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void Too_many_parts_are_rejected()
    {
        var builder = OoxmlBuilder.Docx(OoxmlBuilder.Document);
        for (int i = 0; i < OfficeDocument.EntryLimit; i++) builder.Add($"extra/part{i}.xml", "<x/>");
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(builder.Build()));
    }

    [Fact]
    public void Excessive_extracted_text_is_rejected()
    {
        string document = OoxmlBuilder.Document.Replace("正文", new string('x', OfficeDocument.TextLimit + 1));
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(OoxmlBuilder.Docx(document).Build()));
    }

    [Fact]
    public void An_external_slide_target_is_rejected()
    {
        byte[] archive = OoxmlBuilder.Pptx()
            .Add("ppt/_rels/presentation.xml.rels", OoxmlBuilder.PresentationRels.Replace(
                "Target=\"slides/slide1.xml\"", "Target=\"https://example.invalid/slide.xml\" TargetMode=\"External\""))
            .Build();
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(archive));
    }

    [Fact]
    public void Invalid_zip_and_missing_parts_fail_with_read_issues()
    {
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(Encoding.UTF8.GetBytes("not a zip")));
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(new byte[] { 0x50, 0x4b, 0x03, 0x04 }));
        Assert.Throws<ReadIssueException>(() => OfficeDocument.Parse(OoxmlBuilder.Docx(OoxmlBuilder.Document)
            .Add("word/document.xml", "<broken").Build()));
    }

    [Fact]
    public void Load_reads_a_docx_without_modifying_it()
    {
        string path = Path.Combine(Path.GetTempPath(), $"office-{Guid.NewGuid():N}.docx");
        byte[] archive = OoxmlBuilder.Docx(OoxmlBuilder.Document).Build();
        try
        {
            File.WriteAllBytes(path, archive);
            OfficeDocument office = OfficeDocument.Load(path);
            Assert.Equal("正文", Assert.Single(office.Paragraphs));
            Assert.Equal("实验记录", office.Title);
            Assert.Equal(archive, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_rejects_other_extensions()
    {
        string path = Path.Combine(Path.GetTempPath(), $"office-{Guid.NewGuid():N}.doc");
        try
        {
            File.WriteAllBytes(path, OoxmlBuilder.Docx(OoxmlBuilder.Document).Build());
            Assert.Throws<ReadIssueException>(() => OfficeDocument.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
