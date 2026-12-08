using System.IO.Compression;
using System.Text;
using System.Xml;

namespace LabArchive.Core;

public enum OfficeDocumentKind
{
    Document,
    Presentation
}

public sealed record OfficeSlide(int Number, IReadOnlyList<string> Paragraphs)
{
    public string Label => $"幻灯片 {Number}";
    public string Text => string.Join(Environment.NewLine, Paragraphs);
}

/// <summary>Read-only text extracted from a DOCX or PPTX package. No package parts are executed.</summary>
public sealed class OfficeDocument
{
    internal const long FileLimit = 32L * 1024 * 1024;
    internal const long PartLimit = 10L * 1024 * 1024;
    internal const long ExpandedLimit = 64L * 1024 * 1024;
    internal const int EntryLimit = 2048;
    internal const int ItemLimit = 20_000;
    internal const int TextLimit = 2_000_000;
    internal const int SlideLimit = 500;

    private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string StrictPackageRelNs = "http://purl.oclc.org/ooxml/package/2006/relationships";
    private const string ContentTypeNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string StrictContentTypeNs = "http://purl.oclc.org/ooxml/package/2006/content-types";
    private const string RelationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string StrictRelationshipNs = "http://purl.oclc.org/ooxml/officeDocument/2006/relationships";
    private const string WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string StrictWordNs = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    private const string PresentationNs = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string StrictPresentationNs = "http://purl.oclc.org/ooxml/presentationml/main";
    private const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string StrictDrawingNs = "http://purl.oclc.org/ooxml/drawingml/main";
    private const string CoreNs = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private const string DcNs = "http://purl.org/dc/elements/1.1/";

    private const string DocumentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    private const string PresentationType = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";

    private static readonly string[] ForbiddenFragments =
        { "vbaproject", "macrosheet", "_xmlsignatures/", "activex/", "embeddings/", "externallinks/" };

    private static readonly string[] ForbiddenContentTypes =
        { "macroenabled", "vbaproject", "activex", "oleobject" };

    private OfficeDocument(OfficeDocumentKind kind, string title, IReadOnlyList<string> paragraphs,
        IReadOnlyList<OfficeSlide> slides)
    {
        Kind = kind;
        Title = title;
        Paragraphs = paragraphs;
        Slides = slides;
    }

    public OfficeDocumentKind Kind { get; }
    public string Title { get; }
    public IReadOnlyList<string> Paragraphs { get; }
    public IReadOnlyList<OfficeSlide> Slides { get; }

    /// <summary>Convenience text for a read-only TextBlock or TextBox.</summary>
    public string Text => string.Join(Environment.NewLine, Kind == OfficeDocumentKind.Document
        ? Paragraphs
        : Slides.SelectMany(slide => new[] { slide.Label }.Concat(slide.Paragraphs)));

    public static OfficeDocument Load(string path)
    {
        if (!path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase))
        {
            throw new ReadIssueException("仅支持不超过 32 MB 的 .docx 或 .pptx 文档。");
        }

        var info = new FileInfo(path);
        if (!info.Exists || info.Length > FileLimit)
            throw new ReadIssueException("仅支持不超过 32 MB 的 .docx 或 .pptx 文档。");
        return Parse(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Reads an in-memory package, useful for staged files and tests.</summary>
    public static OfficeDocument Parse(byte[] archive) => Parse(archive, string.Empty);

    private static OfficeDocument Parse(byte[] archive, string fallbackTitle)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (archive.Length is 0 || archive.Length > FileLimit)
            throw new ReadIssueException("文档为空或超过 32 MB。");

        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (names.Count >= EntryLimit)
                    throw new ReadIssueException($"文档部件超过 {EntryLimit} 个。");
                ValidateEntryName(entry.FullName);
                if (!names.Add(entry.FullName))
                    throw new ReadIssueException("文档包含重复的部件名称。");
                string lower = entry.FullName.ToLowerInvariant();
                if (ForbiddenFragments.Any(lower.Contains))
                    throw new ReadIssueException("文档含宏、签名、嵌入对象或外部链接部件，暂不预览。");
                if (entry.FullName.EndsWith('/')) continue;
                if (entry.Length > PartLimit)
                    throw new ReadIssueException("单个部件超过 10 MB，或解压后总大小超过 64 MB。");
                byte[] bytes = ReadEntryBytes(entry);
                expanded += bytes.Length;
                if (expanded > ExpandedLimit)
                    throw new ReadIssueException("单个部件超过 10 MB，或解压后总大小超过 64 MB。");
                entries.Add(entry.FullName, bytes);
            }
        }
        catch (InvalidDataException)
        {
            throw new ReadIssueException("无法读取 Office 文档包。");
        }

        if (!entries.ContainsKey("[Content_Types].xml") || !entries.ContainsKey("_rels/.rels"))
            throw new ReadIssueException("Office 文档包不完整。");

        Dictionary<string, string> contentTypes = ReadContentTypes(ReadXml(entries, "[Content_Types].xml"));
        string mainPath = ReadMainPath(ReadXml(entries, "_rels/.rels"));
        if (!contentTypes.TryGetValue(mainPath, out string? contentType))
            throw new ReadIssueException("Office 文档主部件缺少有效的内容类型。");

        OfficeDocumentKind kind;
        if (contentType == DocumentType) kind = OfficeDocumentKind.Document;
        else if (contentType == PresentationType) kind = OfficeDocumentKind.Presentation;
        else throw new ReadIssueException("仅支持未启用宏的 .docx 和 .pptx 文档。");

        XmlDocument mainRels = ReadXml(entries, RelationshipPath(mainPath));
        string title = ReadTitle(entries, ReadXml(entries, "_rels/.rels"), fallbackTitle);
        if (kind == OfficeDocumentKind.Document)
        {
            var paragraphs = new List<string>();
            int characters = 0;
            XmlElement root = RequireRoot(ReadXml(entries, mainPath), "document", WordNs, StrictWordNs);
            XmlElement body = Children(root, "body").SingleOrDefault()
                ?? throw new ReadIssueException("无法读取 Word 文档正文。");
            ReadBlocks(body, WordNs, StrictWordNs, paragraphs, ref characters);
            return new OfficeDocument(kind, title, paragraphs, Array.Empty<OfficeSlide>());
        }

        var slides = new List<OfficeSlide>();
        int slideCharacters = 0;
        ReadSlides(entries, mainPath, mainRels, slides, ref slideCharacters);
        var previewParagraphs = slides.SelectMany(slide => new[] { slide.Label }.Concat(slide.Paragraphs)).ToList();
        return new OfficeDocument(kind, title, previewParagraphs, slides);
    }

    private static Dictionary<string, string> ReadContentTypes(XmlDocument document)
    {
        XmlElement root = RequireRoot(document, "Types", ContentTypeNs, StrictContentTypeNs);
        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlElement item in Children(root, "Override"))
        {
            string name = item.GetAttribute("PartName");
            string type = item.GetAttribute("ContentType");
            if (name.Length < 2 || name[0] != '/' || type.Length == 0)
                throw new ReadIssueException("Office 文档内容类型无效。");
            string member = NormalizeMember(name[1..]);
            if (!types.TryAdd(member, type)) throw new ReadIssueException("Office 文档内容类型重复。");
        }
        foreach (string type in types.Values.Concat(Children(root, "Default").Select(e => e.GetAttribute("ContentType"))))
        {
            if (ForbiddenContentTypes.Any(type.Contains))
                throw new ReadIssueException("文档含宏、ActiveX 或嵌入对象，暂不预览。");
        }
        return types;
    }

    private static string ReadMainPath(XmlDocument document)
    {
        XmlElement root = RequireRoot(document, "Relationships", PackageRelNs, StrictPackageRelNs);
        var office = new List<string>();
        foreach (XmlElement relationship in Children(root, "Relationship"))
        {
            if (relationship.GetAttribute("Type").EndsWith("/officeDocument", StringComparison.Ordinal))
            {
                if (relationship.GetAttribute("TargetMode").Equals("External", StringComparison.OrdinalIgnoreCase))
                    throw new ReadIssueException("Office 文档主部件不能是外部链接。");
                office.Add(relationship.GetAttribute("Target"));
            }
        }
        if (office.Count != 1) throw new ReadIssueException("Office 文档主部件关系无效。");
        return NormalizeMember(ResolveTarget(string.Empty, office[0]));
    }

    private static string ReadTitle(IReadOnlyDictionary<string, byte[]> entries,
        XmlDocument rootRels, string fallback)
    {
        XmlElement root = RequireRoot(rootRels, "Relationships", PackageRelNs, StrictPackageRelNs);
        foreach (XmlElement relationship in Children(root, "Relationship"))
        {
            if (!relationship.GetAttribute("Type").EndsWith("/metadata/core-properties", StringComparison.Ordinal) ||
                relationship.GetAttribute("TargetMode").Equals("External", StringComparison.OrdinalIgnoreCase)) continue;
            string path = NormalizeMember(ResolveTarget(string.Empty, relationship.GetAttribute("Target")));
            XmlDocument core = ReadXml(entries, path);
            XmlElement coreRoot = RequireRoot(core, "coreProperties", CoreNs);
            string? title = Children(coreRoot, "title").FirstOrDefault()?.InnerText.Trim();
            if (!string.IsNullOrWhiteSpace(title)) return title.Length <= 512 ? title : title[..512];
        }
        return fallback;
    }

    private static void ReadSlides(IReadOnlyDictionary<string, byte[]> entries, string mainPath,
        XmlDocument relationships, List<OfficeSlide> slides, ref int characters)
    {
        var targets = RelationshipTargets(relationships);
        XmlElement presentation = RequireRoot(ReadXml(entries, mainPath), "presentation", PresentationNs, StrictPresentationNs);
        XmlElement? list = Children(presentation, "sldIdLst").SingleOrDefault()
            ?? throw new ReadIssueException("演示文稿缺少幻灯片清单。");
        List<XmlElement> ids = Children(list, "sldId").ToList();
        if (ids.Count is < 1 or > SlideLimit) throw new ReadIssueException($"幻灯片数量无效或超过 {SlideLimit} 个。");

        int number = 0;
        foreach (XmlElement id in ids)
        {
            number++;
            string relationshipId = RelationshipId(id);
            if (!targets.TryGetValue(relationshipId, out string? target))
                throw new ReadIssueException("幻灯片关系无效。");
            string path = NormalizeMember(ResolveTarget(PackageDirectory(mainPath), target));
            if (!System.Text.RegularExpressions.Regex.IsMatch(path, @"^ppt/slides/[^/]+\.xml$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                throw new ReadIssueException("幻灯片部件路径无效。");
            XmlElement slide = RequireRoot(ReadXml(entries, path), "sld", PresentationNs, StrictPresentationNs);
            var paragraphs = new List<string>();
            foreach (XmlElement paragraph in Elements(slide, "p", DrawingNs, StrictDrawingNs))
            {
                string text = ParagraphText(paragraph, DrawingNs, StrictDrawingNs, presentation: true);
                AddItem(paragraphs, text, ref characters);
            }
            slides.Add(new OfficeSlide(number, paragraphs));
            characters += slides[^1].Label.Length;
            if (characters > TextLimit) throw new ReadIssueException("文档文字超过预览上限。");
        }
    }

    private static void ReadBlocks(XmlElement parent, string ns, string strictNs, List<string> output,
        ref int characters)
    {
        foreach (XmlElement child in parent.ChildNodes.OfType<XmlElement>())
        {
            string name = child.LocalName;
            if (name == "del") continue;
            if (name == "p")
            {
                AddItem(output, ParagraphText(child, ns, strictNs, presentation: false), ref characters);
            }
            else if (name == "tbl")
            {
                foreach (XmlElement row in Children(child, "tr"))
                {
                    var cells = new List<string>();
                    foreach (XmlElement cell in Children(row, "tc"))
                    {
                        var cellText = new List<string>();
                        int cellCharacters = 0;
                        ReadBlocks(cell, ns, strictNs, cellText, ref cellCharacters);
                        cells.Add(string.Join("\n", cellText));
                    }
                    AddItem(output, string.Join("\t", cells), ref characters);
                }
            }
            else if (name is "sdt" or "sdtContent" or "customXml" or "ins" or "smartTag" or "dir" or "bdo")
            {
                ReadBlocks(child, ns, strictNs, output, ref characters);
            }
        }
    }

    private static string ParagraphText(XmlElement paragraph, string ns, string strictNs, bool presentation)
    {
        var builder = new StringBuilder();
        WalkText(paragraph, builder);
        return builder.ToString();
        void WalkText(XmlElement element, StringBuilder text)
        {
            foreach (XmlNode node in element.ChildNodes)
            {
                if (node is not XmlElement child) continue;
                string name = child.LocalName;
                if (name == "del" || name == "instrText" || name == "delText") continue;
                if (name == "t" && (child.NamespaceURI == ns || child.NamespaceURI == strictNs))
                    Append(child.InnerText);
                else if (name == "tab") Append("\t");
                else if (name is "br" or "cr") Append("\n");
                else if (!presentation && name == "noBreakHyphen") Append("\u2011");
                else if (!presentation && name == "softHyphen") Append("\u00ad");
                else if (!(name == "p" || name == "tbl")) WalkText(child, text);
            }
        }

        void Append(string value)
        {
            if (builder.Length + value.Length > TextLimit)
                throw new ReadIssueException("文档文字超过预览上限。");
            builder.Append(value);
        }
    }

    private static void AddItem(List<string> items, string text, ref int characters)
    {
        if (items.Count >= ItemLimit) throw new ReadIssueException($"文档段落或表格行超过 {ItemLimit} 个。");
        characters += text.Length;
        if (characters > TextLimit) throw new ReadIssueException("文档文字超过预览上限。");
        if (text.Length != 0) items.Add(text);
    }

    private static Dictionary<string, string> RelationshipTargets(XmlDocument document)
    {
        XmlElement root = RequireRoot(document, "Relationships", PackageRelNs, StrictPackageRelNs);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XmlElement relationship in Children(root, "Relationship"))
        {
            string id = relationship.GetAttribute("Id");
            if (id.Length == 0 || !result.TryAdd(id, relationship.GetAttribute("Target")))
                throw new ReadIssueException("Office 文档关系无效。");
        }
        return result;
    }

    private static string RelationshipId(XmlElement element)
    {
        string id = element.GetAttribute("id", RelationshipNs);
        if (id.Length == 0) id = element.GetAttribute("id", StrictRelationshipNs);
        if (id.Length == 0) throw new ReadIssueException("幻灯片关系标识无效。");
        return id;
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        using Stream source = entry.Open();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[65536];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > PartLimit)
                throw new ReadIssueException("单个部件超过 10 MB。");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static XmlDocument ReadXml(IReadOnlyDictionary<string, byte[]> entries, string name)
    {
        if (!entries.TryGetValue(name, out byte[]? bytes))
            throw new ReadIssueException("Office 文档包缺少必要部件。");

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = PartLimit,
                IgnoreComments = true,
                IgnoreWhitespace = true,
                CloseInput = true
            };
            using XmlReader reader = XmlReader.Create(new MemoryStream(bytes, writable: false), settings);
            var document = new XmlDocument { XmlResolver = null };
            document.Load(reader);
            return document;
        }
        catch (XmlException)
        {
            throw new ReadIssueException("Office 文档 XML 无效，或含不允许的实体声明。");
        }
    }

    private static string ResolveTarget(string sourcePart, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Contains('\\') || target.Contains('\0') ||
            target.Contains('?') || target.Contains('#'))
        {
            throw new ReadIssueException("Office 文档部件路径无效。");
        }
        string decoded = Uri.UnescapeDataString(target);
        string combined = decoded.StartsWith('/') ? decoded[1..] : PackageDirectory(sourcePart) + decoded;
        return NormalizeMember(combined);
    }

    private static string NormalizeMember(string name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('/') || name.Contains('\\') || name.Contains('\0') ||
            name.Contains(':'))
        {
            throw new ReadIssueException("Office 文档部件路径无效。");
        }
        string[] parts = name.Split('/');
        var normalized = new List<string>();
        foreach (string part in parts)
        {
            if (part is "." or "") continue;
            if (part == "..")
            {
                if (normalized.Count == 0) throw new ReadIssueException("Office 文档部件路径越界。");
                normalized.RemoveAt(normalized.Count - 1);
            }
            else normalized.Add(part);
        }
        return normalized.Count == 0 ? throw new ReadIssueException("Office 文档部件路径无效。") : string.Join('/', normalized);
    }

    private static string RelationshipPath(string mainPath) =>
        PackageDirectory(mainPath) + "_rels/" + Path.GetFileName(mainPath) + ".rels";

    private static string PackageDirectory(string part)
    {
        int slash = part.LastIndexOf('/');
        return slash < 0 ? string.Empty : part[..(slash + 1)];
    }

    private static void ValidateEntryName(string name)
    {
        if (name.EndsWith('/'))
        {
            name = name[..^1];
            if (name.StartsWith('/') || name.Contains('\\') || name.Split('/').Any(p => p is "" or "." or ".."))
                throw new ReadIssueException("Office 文档包含不安全的部件路径。");
            return;
        }
        string normalized = NormalizeMember(name);
        if (normalized != name || name.Any(char.IsControl))
            throw new ReadIssueException("Office 文档包含不安全的部件路径。");
    }

    private static XmlElement RequireRoot(XmlDocument document, string name, params string[] namespaces)
    {
        if (document.DocumentElement is not XmlElement root || root.LocalName != name ||
            !namespaces.Contains(root.NamespaceURI))
        {
            throw new ReadIssueException("无法读取 Office 文档结构。");
        }
        return root;
    }

    private static IEnumerable<XmlElement> Children(XmlElement parent, string name) =>
        parent.ChildNodes.OfType<XmlElement>().Where(child => child.LocalName == name);

    private static IEnumerable<XmlElement> Elements(XmlElement parent, string name, string ns, string strictNs) =>
        parent.GetElementsByTagName("*").Cast<XmlElement>()
            .Where(element => element.LocalName == name &&
                (element.NamespaceURI == ns || element.NamespaceURI == strictNs));
}
