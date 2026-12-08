using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace LabArchive.Core;

/// <summary>How one cell style renders, read from the workbook's cellXfs table.</summary>
public sealed record SheetLook(bool Bold, int NumberFormat, string? Foreground, string? Background)
{
    public static SheetLook Plain { get; } = new(false, 0, null, null);

    /// <summary>Applies the stored number format so a raw value reads the way Excel shows it.</summary>
    public string Render(string value)
    {
        if (NumberFormat is not (2 or 4 or 10 or 11)) return value;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
            !double.IsFinite(number))
        {
            return value;
        }
        return NumberFormat switch
        {
            2 => number.ToString("0.00", CultureInfo.InvariantCulture),
            4 => number.ToString("#,##0.00", CultureInfo.InvariantCulture),
            10 => (number / 100).ToString("0.00%", CultureInfo.InvariantCulture),
            _ => number.ToString("0.00E+00", CultureInfo.InvariantCulture),
        };
    }
}

public sealed class WorkbookSheet
{
    internal WorkbookSheet(
        string id, string name, IReadOnlyDictionary<string, string> cells,
        IReadOnlyDictionary<string, int> styles, IReadOnlySet<string> formulas, IReadOnlySet<string> errors)
    {
        Id = id;
        Name = name;
        Cells = cells;
        Styles = styles;
        Formulas = formulas;
        Errors = errors;
    }

    public string Id { get; }
    public string Name { get; }
    public IReadOnlyDictionary<string, string> Cells { get; }
    public IReadOnlyDictionary<string, int> Styles { get; }
    public IReadOnlySet<string> Formulas { get; }
    public IReadOnlySet<string> Errors { get; }

    public int RowCount { get; internal set; }
    public int ColumnCount { get; internal set; }
}

/// <summary>
/// Reads and edits an .xlsx workbook without disturbing anything it does not have to. Only the
/// worksheet parts that actually change are re-serialised; every other entry is copied byte for
/// byte, and workbooks carrying macros, signatures, external data or protection are refused
/// rather than edited.
/// </summary>
public sealed class Workbook
{
    private const long FileLimit = 24L * 1024 * 1024;
    private const long PartLimit = 10L * 1024 * 1024;
    private const string SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string StrictSpreadsheetNs = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string StrictPackageRelNs = "http://purl.oclc.org/ooxml/package/relationships";
    private const string XmlNs = "http://www.w3.org/XML/1998/namespace";

    private static readonly Regex WorksheetPath =
        new(@"^xl/worksheets/[A-Za-z0-9_-][A-Za-z0-9_.-]*\.xml$", RegexOptions.Compiled);

    private static readonly Regex Numeric = new(
        @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$", RegexOptions.Compiled);

    private static readonly string[] ForbiddenFragments = { "vbaproject", "macrosheet" };
    private static readonly string[] ForbiddenPrefixes =
        { "_xmlsignatures/", "xl/externallinks/", "xl/querytables/", "xl/activex/" };

    private readonly byte[] _archive;
    private readonly IReadOnlyList<WorkbookSheet> _sheets;
    private readonly IReadOnlyDictionary<string, string> _sheetPaths;
    private readonly IReadOnlyList<SheetLook> _looks;

    private Workbook(
        byte[] archive, IReadOnlyList<WorkbookSheet> sheets,
        IReadOnlyDictionary<string, string> sheetPaths, IReadOnlyList<SheetLook> looks)
    {
        _archive = archive;
        _sheets = sheets;
        _sheetPaths = sheetPaths;
        _looks = looks;
    }

    public IReadOnlyList<WorkbookSheet> Sheets => _sheets;

    public SheetLook LookOf(string sheetId, string address)
    {
        WorkbookSheet? sheet = _sheets.FirstOrDefault(s => s.Id == sheetId);
        if (sheet is null || !sheet.Styles.TryGetValue(address, out int index)) return SheetLook.Plain;
        return index >= 0 && index < _looks.Count ? _looks[index] : SheetLook.Plain;
    }

    /// <summary>True when the cell may be edited: it exists and carries no formula or error.</summary>
    public static bool IsEditable(WorkbookSheet sheet, string address) =>
        sheet.Cells.ContainsKey(address) && !sheet.Formulas.Contains(address) && !sheet.Errors.Contains(address);

    public static Workbook Load(string path)
    {
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ReadIssueException("仅支持不超过 24 MB 的 .xlsx 工作簿。");
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > FileLimit)
            throw new ReadIssueException("仅支持不超过 24 MB 的 .xlsx 工作簿。");

        byte[] archive = File.ReadAllBytes(path);
        return Parse(archive);
    }

    /// <summary>Reads a workbook that is already in memory, used to verify staged content.</summary>
    public static Workbook Parse(byte[] archive)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var order = new List<string>();
        using (var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = entry.FullName;
                if (entry.Length > PartLimit) throw new ReadIssueException("缺少工作簿部件，或单个部件超过 10 MB。");
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                entries[name] = buffer.ToArray();
                order.Add(name);
            }
        }

        if (!entries.ContainsKey("[Content_Types].xml"))
            throw new ReadIssueException("工作簿不完整，或含宏、签名、外部数据，暂不支持内置编辑。");
        foreach (string name in entries.Keys)
        {
            string lower = name.ToLowerInvariant();
            if (ForbiddenFragments.Any(lower.Contains) ||
                ForbiddenPrefixes.Any(lower.StartsWith) ||
                lower == "xl/connections.xml")
            {
                throw new ReadIssueException("工作簿不完整，或含宏、签名、外部数据，暂不支持内置编辑。");
            }
        }

        XmlDocument rels = ReadXml(entries, "xl/_rels/workbook.xml.rels");
        XmlDocument book = ReadXml(entries, "xl/workbook.xml");
        XmlElement relRoot = RequireRoot(rels, "Relationships", PackageRelNs, StrictPackageRelNs);
        XmlElement root = RequireRoot(book, "workbook", SpreadsheetNs, StrictSpreadsheetNs);

        XmlElement? sheetList = Children(root, "sheets").FirstOrDefault();
        if (sheetList is null) throw new ReadIssueException("无法读取工作表清单，或工作簿已受保护。");
        foreach (XmlElement protection in Children(root, "workbookProtection"))
            if (protection.Attributes.Count != 0 || protection.ChildNodes.Count != 0)
                throw new ReadIssueException("无法读取工作表清单，或工作簿已受保护。");

        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XmlElement relationship in Children(relRoot, "Relationship"))
        {
            string type = relationship.GetAttribute("Type");
            if (relationship.GetAttribute("TargetMode").Equals("external", StringComparison.OrdinalIgnoreCase) ||
                type.Contains("externallink", StringComparison.OrdinalIgnoreCase))
            {
                throw new ReadIssueException("含外部工作簿链接，暂不支持编辑。");
            }
            if (!type.EndsWith("/worksheet", StringComparison.Ordinal)) continue;
            string id = relationship.GetAttribute("Id");
            string target = relationship.GetAttribute("Target");
            if (id.Length == 0 || target.Length == 0 || targets.ContainsKey(id))
                throw new ReadIssueException("工作表关系无效。");
            string member = target.StartsWith('/') ? target[1..] : "xl/" + target;
            if (!WorksheetPath.IsMatch(member)) throw new ReadIssueException("工作表路径无效。");
            targets[id] = member;
        }

        var shared = new List<string>();
        if (entries.TryGetValue("xl/sharedStrings.xml", out byte[]? sharedBytes))
        {
            XmlElement sst = RequireRoot(ReadXml(sharedBytes), "sst", SpreadsheetNs, StrictSpreadsheetNs);
            foreach (XmlElement si in Children(sst, "si")) shared.Add(RichText(si));
        }

        var looks = new List<SheetLook>();
        if (entries.TryGetValue("xl/styles.xml", out byte[]? styleBytes))
            looks = ReadLooks(ReadXml(styleBytes));

        var declared = Children(sheetList, "sheet").ToList();
        if (declared.Count is < 1 or > 100) throw new ReadIssueException("工作表数量无效或超过 100 个。");

        var sheets = new List<WorkbookSheet>();
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlElement entry in declared)
        {
            string id = entry.GetAttribute("r:id");
            if (id.Length == 0) id = entry.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
            if (id.Length == 0 || !seenIds.Add(id)) throw new ReadIssueException("工作表关系无效。");
            if (!targets.TryGetValue(id, out string? member) || !entries.ContainsKey(member))
                throw new ReadIssueException("缺少工作簿部件，或单个部件超过 10 MB。");

            string name = entry.GetAttribute("name");
            if (name.Length == 0) name = id;
            paths[id] = member;
            sheets.Add(ReadSheet(id, name, ReadXml(entries[member]), shared));
        }

        return new Workbook(archive, sheets, paths, looks);
    }

    /// <summary>
    /// Produces the workbook bytes for <paramref name="changes"/>. Keys are sheet ids, values map a
    /// cell address to its new text; a cell that no longer matches its original is left alone.
    /// </summary>
    public byte[] Encoded(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> changes)
    {
        var edited = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach ((string sheetId, IReadOnlyDictionary<string, string> edits) in changes)
        {
            if (edits.Count == 0) continue;
            WorkbookSheet sheet = _sheets.FirstOrDefault(s => s.Id == sheetId)
                ?? throw new ReadIssueException("找不到要修改的工作表。");
            if (!_sheetPaths.TryGetValue(sheetId, out string? member))
                throw new ReadIssueException("找不到要修改的工作表。");

            XmlDocument document = ReadXml(Part(member));
            XmlElement root = document.DocumentElement
                ?? throw new ReadIssueException("工作表内容无效。");
            var cells = IndexCells(root);

            bool touched = false;
            foreach ((string address, string text) in edits)
            {
                if ((sheet.Cells.TryGetValue(address, out string? current) && current == text)) continue;
                if (!IsEditable(sheet, address))
                    throw new ReadIssueException($"只改现有单元格；公式和错误值不改（{address}）。");
                if (!cells.TryGetValue(address, out XmlElement? cell))
                    throw new ReadIssueException($"找不到要修改的单元格（{address}）。");
                ApplyEdit(document, cell, text);
                touched = true;
            }

            if (!touched) continue;

            using var buffer = new MemoryStream();
            var settings = new XmlWriterSettings { OmitXmlDeclaration = false, Encoding = new UTF8Encoding(false) };
            using (XmlWriter writer = XmlWriter.Create(buffer, settings))
            {
                document.Save(writer);
            }
            edited[member] = buffer.ToArray();
        }

        if (edited.Count == 0) return _archive;

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var source = new ZipArchive(new MemoryStream(_archive, writable: false), ZipArchiveMode.Read);
            foreach (ZipArchiveEntry entry in source.Entries)
            {
                ZipArchiveEntry copy = zip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using Stream target = copy.Open();
                if (edited.TryGetValue(entry.FullName, out byte[]? replacement))
                {
                    target.Write(replacement, 0, replacement.Length);
                    continue;
                }
                using Stream origin = entry.Open();
                origin.CopyTo(target);
            }
        }
        return output.ToArray();
    }

    private byte[] Part(string name)
    {
        using var zip = new ZipArchive(new MemoryStream(_archive, writable: false), ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(name)
            ?? throw new ReadIssueException("缺少工作簿部件，或单个部件超过 10 MB。");
        using Stream stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Dictionary<string, XmlElement> IndexCells(XmlElement root)
    {
        var cells = new Dictionary<string, XmlElement>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlElement row in Descendants(root, "row"))
            foreach (XmlElement cell in Children(row, "c"))
            {
                string address = cell.GetAttribute("r");
                if (address.Length != 0) cells[address] = cell;
            }
        return cells;
    }

    private static void ApplyEdit(XmlDocument document, XmlElement cell, string text)
    {
        foreach (XmlNode child in cell.ChildNodes.Cast<XmlNode>().ToArray())
            if (child is XmlElement element && element.LocalName is "v" or "is")
                cell.RemoveChild(child);

        string trimmed = text.Trim();
        string ns = cell.NamespaceURI;
        if (Numeric.IsMatch(trimmed) && double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
            double.IsFinite(number))
        {
            cell.RemoveAttribute("t");
            XmlElement value = document.CreateElement("v", ns);
            value.InnerText = trimmed;
            cell.AppendChild(value);
            return;
        }
        if (trimmed is "TRUE" or "FALSE")
        {
            cell.SetAttribute("t", "b");
            XmlElement value = document.CreateElement("v", ns);
            value.InnerText = trimmed == "TRUE" ? "1" : "0";
            cell.AppendChild(value);
            return;
        }
        // A string edit becomes an inline string so the shared table other cells point at stays intact.
        cell.SetAttribute("t", "inlineStr");
        XmlElement inline = document.CreateElement("is", ns);
        XmlElement run = document.CreateElement("t", ns);
        run.SetAttribute("space", XmlNs, "preserve");
        run.InnerText = XlsxText.Encode(text);
        inline.AppendChild(run);
        cell.AppendChild(inline);
    }

    private static WorkbookSheet ReadSheet(
        string id, string name, XmlDocument document, IReadOnlyList<string> shared)
    {
        XmlElement root = document.DocumentElement
            ?? throw new ReadIssueException("工作表内容无效。");
        var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var styles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var formulas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int rows = 0, columns = 0;

        foreach (XmlElement row in Descendants(root, "row"))
        {
            foreach (XmlElement cell in Children(row, "c"))
            {
                string address = cell.GetAttribute("r");
                if (address.Length == 0) continue;
                (int r, int c) = GridAddress.Parse(address) ?? (-1, -1);
                if (r < 0 || c < 0) continue;
                rows = Math.Max(rows, r + 1);
                columns = Math.Max(columns, c + 1);

                if (int.TryParse(cell.GetAttribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int style))
                    styles[address] = style;

                string type = cell.GetAttribute("t");
                if (Children(cell, "f").Any()) formulas.Add(address);
                if (type == "e") errors.Add(address);

                string? value = Resolve(cell, type, shared);
                XmlElement? formula = Children(cell, "f").FirstOrDefault();
                if (formula is not null && string.IsNullOrEmpty(value)) value = "=" + formula.InnerText;
                if (value is not null) cells[address] = value;
            }
        }

        return new WorkbookSheet(id, name, cells, styles, formulas, errors)
        {
            RowCount = rows,
            ColumnCount = columns,
        };
    }

    private static string? Resolve(XmlElement cell, string type, IReadOnlyList<string> shared)
    {
        switch (type)
        {
            case "inlineStr":
            {
                XmlElement? inline = Children(cell, "is").FirstOrDefault();
                return inline is null ? null : XlsxText.Decode(RichText(inline));
            }
            case "s":
            {
                XmlElement? value = Children(cell, "v").FirstOrDefault();
                if (value is null || !int.TryParse(value.InnerText, out int index)) return null;
                return index >= 0 && index < shared.Count ? XlsxText.Decode(shared[index]) : null;
            }
            case "b":
            {
                XmlElement? value = Children(cell, "v").FirstOrDefault();
                return value is null ? null : value.InnerText.Trim() == "1" ? "TRUE" : "FALSE";
            }
            default:
            {
                XmlElement? value = Children(cell, "v").FirstOrDefault();
                return value?.InnerText;
            }
        }
    }

    private static List<SheetLook> ReadLooks(XmlDocument document)
    {
        var looks = new List<SheetLook>();
        if (document.DocumentElement is not XmlElement style) return looks;
        List<XmlElement> fonts = Children(Children(style, "fonts").FirstOrDefault() ?? style, "font").ToList();
        List<XmlElement> fills = Children(Children(style, "fills").FirstOrDefault() ?? style, "fill").ToList();
        XmlElement? formats = Children(style, "cellXfs").FirstOrDefault();
        if (formats is null) return looks;

        foreach (XmlElement xf in Children(formats, "xf"))
        {
            int fontId = ReadIndex(xf.GetAttribute("fontId"));
            int fillId = ReadIndex(xf.GetAttribute("fillId"));
            XmlElement? font = fontId >= 0 && fontId < fonts.Count ? fonts[fontId] : null;
            XmlElement? fill = fillId >= 0 && fillId < fills.Count ? fills[fillId] : null;

            XmlElement? bold = font is null ? null : Children(font, "b").FirstOrDefault();
            string? colour = font is null ? null : Children(font, "color").FirstOrDefault()?.GetAttribute("rgb");
            XmlElement? pattern = fill is null ? null : Children(fill, "patternFill").FirstOrDefault();
            string? background = pattern is null || pattern.GetAttribute("patternType") != "solid"
                ? null
                : Children(pattern, "fgColor").FirstOrDefault()?.GetAttribute("rgb");

            looks.Add(new SheetLook(
                bold is not null && bold.GetAttribute("val") is not ("0" or "false"),
                ReadIndex(xf.GetAttribute("numFmtId")),
                colour is { Length: > 0 } ? colour : null,
                background is { Length: > 0 } ? background : null));
        }
        return looks;
    }

    private static int ReadIndex(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    private static XmlDocument ReadXml(IReadOnlyDictionary<string, byte[]> entries, string name)
    {
        if (!entries.TryGetValue(name, out byte[]? bytes))
            throw new ReadIssueException("缺少工作簿部件，或单个部件超过 10 MB。");
        return ReadXml(bytes);
    }

    private static XmlDocument ReadXml(byte[] bytes)
    {
        string text = new UTF8Encoding(false).GetString(bytes);
        if (text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase))
        {
            throw new ReadIssueException("只读取无实体声明的 XML，不会加载外部内容。");
        }
        var document = new XmlDocument { PreserveWhitespace = true };
        document.XmlResolver = null;
        document.LoadXml(text);
        return document;
    }

    private static XmlElement RequireRoot(XmlDocument document, string name, params string[] namespaces)
    {
        if (document.DocumentElement is not XmlElement root ||
            root.LocalName != name || !namespaces.Contains(root.NamespaceURI))
        {
            throw new ReadIssueException("无法读取工作簿结构。");
        }
        return root;
    }

    private static IEnumerable<XmlElement> Children(XmlElement parent, string name) =>
        parent.ChildNodes.OfType<XmlElement>().Where(child => child.LocalName == name);

    private static IEnumerable<XmlElement> Descendants(XmlElement parent, string name) =>
        parent.GetElementsByTagName(name, SpreadsheetNs).Cast<XmlElement>()
            .Concat(parent.GetElementsByTagName(name, StrictSpreadsheetNs).Cast<XmlElement>());

    private static string RichText(XmlElement parent)
    {
        var builder = new StringBuilder();
        foreach (XmlElement text in Descendants(parent, "t")) builder.Append(text.InnerText);
        return builder.ToString();
    }
}

/// <summary>
/// Office ST_Xstring escaping: a literal code-shaped underscore and a carriage return have to be
/// written as their escaped forms or Excel reads them back as escapes.
/// </summary>
public static class XlsxText
{
    private static readonly Regex LiteralEscape = new(@"_(?=[xX][0-9A-Fa-f]{4}_)", RegexOptions.Compiled);
    private static readonly Regex StoredEscape = new(@"_[xX]([0-9A-Fa-f]{4})_", RegexOptions.Compiled);

    public static string Encode(string value) =>
        LiteralEscape.Replace(value, "_x005F_").Replace("\r", "_x000D_");

    public static string Decode(string value)
    {
        if (!StoredEscape.IsMatch(value)) return value;
        var builder = new StringBuilder();
        int next = 0;
        foreach (Match match in StoredEscape.Matches(value))
        {
            if (!ushort.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort unit))
                continue;
            builder.Append(value, next, match.Index - next);
            builder.Append((char)unit);
            next = match.Index + match.Length;
        }
        builder.Append(value, next, value.Length - next);
        return builder.ToString();
    }
}
