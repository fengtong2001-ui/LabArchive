using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LabArchive.Core;

public sealed record AssaySummary(string Heading, string Note, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Read-only metadata previews for flow cytometry files. Event data is never parsed.</summary>
public static class AssayPreview
{
    public static AssaySummary Fcs(string path)
    {
        using var input = SpecialistFiles.Open(path);
        if (input.Stamp.Size < 58) throw new ReadIssueException("无法识别 FCS 文件头。");
        byte[] header = new byte[58];
        input.Stream.ReadExactly(header);
        string head = Encoding.ASCII.GetString(header);
        if (!new[] { "FCS2.0", "FCS3.0", "FCS3.1", "FCS3.2" }.Contains(head[..6], StringComparer.Ordinal))
            throw new ReadIssueException("无法识别 FCS 文件头。");
        if (!TryField(header, 10, 18, out ulong start) || !TryField(header, 18, 26, out ulong end) ||
            start < 58 || end < start || end >= (ulong)input.Stamp.Size || end - start >= 2_000_000)
            throw new ReadIssueException("FCS TEXT 区段无效或过大。");
        input.Stream.Position = (long)start;
        byte[] bytes = new byte[(int)(end - start + 1)];
        input.Stream.ReadExactly(bytes);
        byte delimiter = bytes[0];
        if (delimiter == 0 || delimiter >= 128) throw new ReadIssueException("FCS TEXT 分隔符无效。");
        var tokens = new List<byte[]>();
        var token = new List<byte>();
        for (int i = 1; i < bytes.Length; i++)
        {
            if (bytes[i] == delimiter)
            {
                if (i + 1 < bytes.Length && bytes[i + 1] == delimiter)
                {
                    token.Add(delimiter);
                    i++;
                }
                else
                {
                    tokens.Add(token.ToArray());
                    token.Clear();
                    if (tokens.Count > 24000) throw new ReadIssueException("无法安全读取 FCS 关键词。");
                }
            }
            else token.Add(bytes[i]);
        }
        if (token.Count != 0) tokens.Add(token.ToArray());
        if (tokens.Count % 2 != 0 || tokens.Count > 24000)
            throw new ReadIssueException("无法安全读取 FCS 关键词。");
        var utf8 = new UTF8Encoding(false);
        var words = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < tokens.Count; i += 2)
            words.TryAdd(utf8.GetString(tokens[i]).ToUpperInvariant(), utf8.GetString(tokens[i + 1]));
        if (!int.TryParse(words.GetValueOrDefault("$TOT"), NumberStyles.None, CultureInfo.InvariantCulture, out int total) || total < 0 ||
            !int.TryParse(words.GetValueOrDefault("$PAR"), NumberStyles.None, CultureInfo.InvariantCulture, out int parameters) ||
            parameters <= 0 || parameters > 1024)
            throw new ReadIssueException("找不到有效的事件数或通道数。");
        var rows = new List<IReadOnlyList<string>>();
        for (int i = 1; i <= Math.Min(parameters, 180); i++)
            rows.Add(new[] { i.ToString(CultureInfo.InvariantCulture), words.GetValueOrDefault($"$P{i}N") ?? "未命名",
                words.GetValueOrDefault($"$P{i}S") ?? "", words.GetValueOrDefault($"$P{i}R") ?? "" });
        input.Verify();
        input.VerifyPath();
        input.Dispose();
        return new($"{head[..6]} · {total:N0} 个事件 · {parameters} 个通道",
            "仅读取第一数据集的采集元数据，不执行补偿、门控或改写事件。",
            new[] { "通道", "参数", "标记", "量程" }, rows);
    }

    private static bool TryField(byte[] bytes, int start, int end, out ulong value) =>
        ulong.TryParse(Encoding.ASCII.GetString(bytes, start, end - start).Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out value);

    public static AssaySummary Workspace(string path, string? root = null)
    {
        byte[] data = SpecialistFiles.ReadAll(path, 12_000_000);
        XDocument document = SafeXml.Load(data, maxDepth: 100);
        if (document.Root?.Name.LocalName != "Workspace") throw new ReadIssueException("无法识别 FlowJo 的 XML 工作区。");
        var references = new List<string>();
        foreach (XElement element in document.Root.Descendants())
        {
            if (element.Name.LocalName is not ("Dataset" or "DataSet")) continue;
            foreach (string key in new[] { "uri", "URI", "path" })
                if (!string.IsNullOrEmpty(element.Attribute(key)?.Value)) { references.Add(element.Attribute(key)!.Value); break; }
            if (references.Count >= 200_000) throw new ReadIssueException("FlowJo 工作区结构过大。");
        }
        string parent = ArchivePathSpecialist.CanonicalParent(path);
        string scope = root is null ? parent : ArchivePath.Canonical(root);
        var rows = new List<IReadOnlyList<string>>();
        foreach (string reference in references.Take(200))
        {
            string? candidate = LocalReference(reference, parent);
            bool found = false;
            if (candidate is not null)
            {
                try
                {
                    candidate = ArchivePath.Canonical(candidate);
                    found = ArchivePath.Inside(candidate, scope) &&
                        string.Equals(Path.GetFullPath(candidate), candidate, ArchivePath.Comparison) &&
                        System.IO.File.Exists(candidate) && !new FileInfo(candidate).Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                        new FileInfo(candidate).LinkTarget is null;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            string display = candidate is null ? Path.GetFileName(Unescape(reference).TrimEnd('/', '\\')) : Path.GetFileName(candidate);
            if (display.Length > 150) display = string.Concat(display.EnumerateRunes().Take(150).Select(r => r.ToString()));
            rows.Add(new[] { (rows.Count + 1).ToString(CultureInfo.InvariantCulture), display, found ? "档案内可找到" : "未确认在档案内" });
        }
        return new($"{references.Count} 条样本引用",
            "WSP 本身不包含 FCS。迁移时请一并保留样本，必要时回 FlowJo 重新关联。不会访问远程或档案目录外的路径。",
            new[] { "序号", "样本文件", "检查" }, rows);
    }

    private static string? LocalReference(string reference, string parent)
    {
        string value = Unescape(reference);
        // Check drive-qualified paths before Uri.TryCreate, which interprets C: as a URI scheme.
        if (OperatingSystem.IsWindows() && value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':') return value;
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
        {
            if (!uri.Scheme.Equals(Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(uri.Host) && !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))) return null;
            return uri.LocalPath;
        }
        if (Path.IsPathRooted(value)) return value;
        return Path.GetFullPath(Path.Combine(parent, value));
    }

    private static string Unescape(string value)
    {
        try { return Uri.UnescapeDataString(value); }
        catch (UriFormatException) { return value; }
    }
}

public sealed record PrismSheet(string Id, string Name, IReadOnlyDictionary<string, string> Cells,
    IReadOnlyDictionary<string, string> EditableCells, IReadOnlyList<IReadOnlyList<string>> Table);

/// <summary>
/// PZFX preview and surgical numeric edits. Only the inner text of original writable numeric d
/// elements is replaced; templates, graphs, analyses, comments, and all other bytes are retained.
/// </summary>
public sealed class PrismBook
{
    private const int MaximumBytes = 12_000_000;
    private static readonly Regex DataTags = new(
        """(?s)<!--.*?-->|<!\[CDATA\[.*?\]\]>|<\?.*?\?>|<(?:[\w.-]+:)?d(?=[\s/>])(?:[^"'>]|"[^"]*"|'[^']*')*?(?:/>|>(.*?)</(?:[\w.-]+:)?d\s*>)""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    private static readonly Regex Numeric = new(
        @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant);
    private readonly string _source;
    private readonly byte[] _bom;
    private readonly SourceStamp _stamp;
    private readonly string _path;

    private PrismBook(string path, SourceStamp stamp, string source, byte[] bom, List<PrismSheet> sheets)
    {
        _path = path; _stamp = stamp; _source = source; _bom = bom; Sheets = sheets;
    }

    public IReadOnlyList<PrismSheet> Sheets { get; }
    public bool CanWrite => Sheets.Any(s => s.EditableCells.Count != 0);

    public static PrismBook Load(string path)
    {
        SourceStamp before = SourceStamps.Read(path);
        byte[] raw = SpecialistFiles.ReadAll(path, MaximumBytes);
        byte[] bom = raw.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>();
        byte[] body = raw[bom.Length..];
        string? source = TextFile.TryDecode(body, ArchiveEncoding.Utf8);
        if (source is null || source.Contains('\0')) throw new ReadIssueException("只支持 GraphPad 的 UTF-8 PZFX。");
        XDocument document = SafeXml.Load(body, maxDepth: 80);
        if (document.Root?.Name.LocalName != "GraphPadPrismFile") throw new ReadIssueException("不是 GraphPad Prism 的 PZFX 工作簿。");
        List<XElement> elements = document.Root.Descendants().Where(e => e.Name.LocalName == "d").ToList();
        bool hasScript = document.Root.Descendants().Any(e => e.Name.LocalName.Contains("script", StringComparison.OrdinalIgnoreCase));
        MatchCollection markers = DataTags.Matches(source);
        Match[] dataMarkers = markers.Cast<Match>().Where(m => !m.Value.StartsWith("<!", StringComparison.Ordinal) && !m.Value.StartsWith("<?", StringComparison.Ordinal)).ToArray();
        var locations = new Dictionary<XElement, (int Start, int Length)>();
        if (dataMarkers.Length == elements.Count && !hasScript)
        {
            for (int i = 0; i < dataMarkers.Length; i++)
            {
                Match match = dataMarkers[i];
                Group group = match.Groups[1];
                XElement element = elements[i];
                if (!group.Success || group.Length > 256 || IsExcluded(element)) continue;
                string inner = source.Substring(group.Index, group.Length).Trim();
                if ((inner.Length == 0 || Numeric.IsMatch(inner)) && inner == element.Value.Trim())
                    locations[element] = (group.Index, group.Length);
            }
        }
        var sheets = new List<PrismSheet>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement table in document.Root.Elements().Where(e => e.Name.LocalName is "Table" or "HugeTable").Take(100))
        {
            string? id = table.Attribute("ID")?.Value;
            if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
            string name = table.Elements().FirstOrDefault(e => e.Name.LocalName == "Title")?.Value ?? id;
            bool supported = table.Attribute("TableType")?.Value is "XY" or "OneWay" or "TwoWay" && table.Attribute("ExtTableType") is null;
            int columns = 0;
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            var editable = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement column in table.Elements().Where(e => e.Name.LocalName is "RowTitlesColumn" or "XColumn" or "YColumn" or "X2Column"))
            {
                string kind = column.Name.LocalName;
                XElement[] subs = column.Elements().Where(e => e.Name.LocalName == "Subcolumn").ToArray();
                bool writable = supported && kind is "YColumn" or "XColumn" &&
                    !(kind == "XColumn" && table.Attribute("XFormat")?.Value != "numbers");
                string title = column.Elements().FirstOrDefault(e => e.Name.LocalName == "Title")?.Value ??
                    (kind == "RowTitlesColumn" ? "行标题" : kind == "XColumn" ? "X" : "Y");
                for (int j = 0; j < subs.Length && columns < 128; j++)
                {
                    string letter = GridAddress.Column(columns++);
                    cells[letter + "1"] = title + (subs.Length > 1 ? " · " + (j + 1).ToString(CultureInfo.InvariantCulture) : "");
                    int row = 2;
                    foreach (XElement value in subs[j].Elements().Where(e => e.Name.LocalName == "d").Take(4999))
                    {
                        string key = letter + row++;
                        if (!string.IsNullOrEmpty(value.Value)) cells[key] = value.Value;
                        if (writable && locations.TryGetValue(value, out var range)) editable[key] = $"{range.Start}:{range.Length}";
                    }
                }
            }
            if (columns == 0) continue;
            int lastRow = cells.Keys.Select(k => GridAddress.Parse(k)?.Row ?? -1).DefaultIfEmpty(-1).Max();
            int lastColumn = cells.Keys.Select(k => GridAddress.Parse(k)?.Column ?? -1).DefaultIfEmpty(-1).Max();
            var grid = new List<IReadOnlyList<string>>();
            for (int r = 0; r <= Math.Min(299, lastRow); r++)
            {
                var line = new List<string>();
                for (int c = 0; c <= Math.Min(17, lastColumn); c++) line.Add(cells.GetValueOrDefault(GridAddress.Column(c) + (r + 1)) ?? "");
                grid.Add(line);
            }
            sheets.Add(new PrismSheet(id, name, cells, editable, grid));
        }
        if (sheets.Count == 0) throw new ReadIssueException("PZFX 内没有可预览的数据表。");
        return new PrismBook(path, before, source, bom, sheets);
    }

    public void Validate(string sheetId, IReadOnlyDictionary<string, string> edits)
    {
        PrismSheet sheet = Sheets.FirstOrDefault(s => s.Id == sheetId) ?? throw new ReadIssueException("找不到 Prism 数据表。");
        if (sheet.EditableCells.Count == 0) throw new ReadIssueException("该 Prism 数据表只读。");
        foreach ((string key, string raw) in edits)
        {
            if ((sheet.Cells.GetValueOrDefault(key) ?? "") == raw) continue;
            string trimmed = raw.Trim();
            if (!sheet.EditableCells.ContainsKey(key) || Encoding.UTF8.GetByteCount(trimmed) > 100 ||
                (trimmed.Length != 0 && !Numeric.IsMatch(trimmed)) ||
                (trimmed.Length != 0 && (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))))
                throw new ReadIssueException($"只改现有普通数值格或留空；表头、被排除单元格和表结构不改（{key}）。");
        }
    }

    public byte[] Encode(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> changes)
    {
        var replacements = new List<(int Start, int Length, string Value)>();
        foreach ((string id, IReadOnlyDictionary<string, string> edits) in changes)
        {
            if (edits.Count == 0) continue;
            Validate(id, edits);
            PrismSheet sheet = Sheets.First(s => s.Id == id);
            foreach ((string key, string raw) in edits)
            {
                if ((sheet.Cells.GetValueOrDefault(key) ?? "") == raw) continue;
                string[] range = sheet.EditableCells[key].Split(':');
                replacements.Add((int.Parse(range[0], CultureInfo.InvariantCulture), int.Parse(range[1], CultureInfo.InvariantCulture), raw.Trim()));
            }
        }
        var output = new StringBuilder(_source);
        foreach ((int start, int length, string value) in replacements.OrderByDescending(r => r.Start))
            output.Remove(start, length).Insert(start, value);
        byte[] encoded = new UTF8Encoding(false).GetBytes(output.ToString());
        var result = new byte[_bom.Length + encoded.Length];
        _bom.CopyTo(result, 0); encoded.CopyTo(result, _bom.Length);
        return result;
    }

    /// <summary>Writes a new .pzfx copy, never overwriting an existing file or modifying the source.</summary>
    public void Write(string outputPath, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> changes)
    {
        if (!Path.GetExtension(outputPath).Equals(".pzfx", StringComparison.OrdinalIgnoreCase))
            throw new ReadIssueException("仅写出 PZFX。");
        if (SourceStamps.TryRead(_path) != _stamp) throw new ReadIssueException("原 PZFX 已发生变化，请重新打开。");
        byte[] data = Encode(changes);
        if (SourceStamps.TryRead(_path) != _stamp) throw new ReadIssueException("原 PZFX 已发生变化，请重新打开。");
        using var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(data);
        stream.Flush(flushToDisk: true);
    }

    private static bool IsExcluded(XElement element) => element.Attributes().Any(a =>
        a.Name.LocalName == "Excluded" && a.Value.ToLowerInvariant() is "1" or "true");
}

internal static class SafeXml
{
    internal static XDocument Load(byte[] data, int maxDepth)
    {
        // Reject declarations even in comments/processing instructions before the XML reader runs.
        string ascii = Encoding.ASCII.GetString(data);
        if (ascii.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
            ascii.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase))
            throw new ReadIssueException("只读取无实体声明的 UTF-8 XML，不会加载外部内容。");
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersFromEntities = 0, MaxCharactersInDocument = 12_000_000, CheckCharacters = true };
            using var reader = new BoundedXmlReader(XmlReader.Create(new MemoryStream(data), settings), maxDepth);
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException error) { throw new ReadIssueException($"XML 无效：{error.Message}"); }
    }

    private sealed class BoundedXmlReader : XmlReader
    {
        private readonly XmlReader _inner;
        private readonly int _maxDepth;
        private int _elements;
        public BoundedXmlReader(XmlReader inner, int maxDepth) { _inner = inner; _maxDepth = maxDepth; }
        public override bool Read()
        {
            if (!_inner.Read()) return false;
            if (_inner.NodeType == XmlNodeType.Element && ++_elements > 200_000)
                throw new ReadIssueException("XML 结构过大。");
            if (_inner.Depth >= _maxDepth) throw new ReadIssueException("XML 嵌套过深。");
            return true;
        }
        public override XmlNodeType NodeType => _inner.NodeType;
        public override string Name => _inner.Name;
        public override string LocalName => _inner.LocalName;
        public override string NamespaceURI => _inner.NamespaceURI;
        public override string Prefix => _inner.Prefix;
        public override string Value => _inner.Value;
        public override string BaseURI => _inner.BaseURI;
        public override int Depth => _inner.Depth;
        public override bool IsEmptyElement => _inner.IsEmptyElement;
        public override bool IsDefault => _inner.IsDefault;
        public override XmlNameTable NameTable => _inner.NameTable;
        public override string GetAttribute(string name) => _inner.GetAttribute(name)!;
        public override bool MoveToAttribute(string name) => _inner.MoveToAttribute(name);
        public override bool MoveToFirstAttribute() => _inner.MoveToFirstAttribute();
        public override bool MoveToNextAttribute() => _inner.MoveToNextAttribute();
        public override bool MoveToElement() => _inner.MoveToElement();
        public override bool ReadAttributeValue() => _inner.ReadAttributeValue();
        public override bool CanResolveEntity => false;
        public override void ResolveEntity() => throw new InvalidOperationException("XML entities are forbidden.");
        public override string LookupNamespace(string prefix) => _inner.LookupNamespace(prefix)!;
        public override string GetAttribute(string localName, string? namespaceURI) => _inner.GetAttribute(localName, namespaceURI)!;
        public override bool MoveToAttribute(string localName, string? namespaceURI) => _inner.MoveToAttribute(localName, namespaceURI)!;
        public override ReadState ReadState => _inner.ReadState;
        public override bool EOF => _inner.EOF;
        public override int AttributeCount => _inner.AttributeCount;
        public override string GetAttribute(int i) => _inner.GetAttribute(i)!;
        public override string this[int i] => _inner[i]!;
        public override string this[string name] => _inner[name]!;
        public override string this[string name, string? namespaceURI] => _inner[name, namespaceURI]!;
        public override XmlReaderSettings Settings => _inner.Settings!;
        public override void Close() => _inner.Close();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
}

internal static class ArchivePathSpecialist
{
    internal static string CanonicalParent(string path) => ArchivePath.Canonical(ArchivePath.Parent(Path.GetFullPath(path)));
}

/// <summary>A validated folder beside one archived source file. Published results never overwrite.</summary>
public sealed class ExperimentDestination
{
    private readonly string _folder;
    private readonly string _root;
    private readonly DirectoryIdentity _folderIdentity;

    internal ExperimentDestination(string file, string folder, string root, DirectoryIdentity identity)
    {
        File = file; _folder = folder; _root = root; _folderIdentity = identity;
    }

    public string File { get; }
    public string Folder => _folder;
    public string Root => _root;

    public static ExperimentDestination Create(string file, string root)
    {
        string full = Path.GetFullPath(file);
        string folder = FolderArchive.ValidatedTarget(ArchivePathSpecialist.CanonicalParent(full), root);
        string canonical = ArchivePath.Canonical(full);
        if (System.IO.File.Exists(canonical) && new FileInfo(canonical).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new ReadIssueException("原件已移动，或不是普通文件。请刷新后再试。");
        SourceStamps.Read(full);
        return new ExperimentDestination(full, folder, FolderArchive.ValidatedTarget(root, root),
            DirectoryIdentitySource.Default.TryGet(folder) ?? throw new ReadIssueException("实验目录身份无法确认。"));
    }

    public void Check()
    {
        _ = FolderArchive.ValidatedTarget(_folder, _root);
        if (DirectoryIdentitySource.Default.TryGet(_folder) != _folderIdentity)
            throw new ReadIssueException("实验目录已被替换，未写入结果。");
    }

    public static string BoundedStem(string name, int bytes)
    {
        var result = new StringBuilder();
        int used = 0;
        foreach (Rune rune in name.EnumerateRunes())
        {
            string text = rune.ToString();
            if (used + Encoding.UTF8.GetByteCount(text) > bytes) break;
            result.Append(text); used += Encoding.UTF8.GetByteCount(text);
        }
        return result.ToString();
    }

    /// <summary>
    /// Copies a plain result through a same-directory stage, verifies it before publication, and
    /// installs it with a non-overwriting rename. Rejected results stay in their original location.
    /// </summary>
    internal string Put(string source, string proposedName, Func<byte[], string?>? verify, Action? confirm = null)
    {
        Check();
        using var input = SpecialistFiles.Open(source);
        if (input.Stamp.Size is < 1 or > 65536) throw new ReadIssueException("结果文件不是有效大小的普通文件。");
        using var data = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while (data.Length <= 65536 && (read = input.Stream.Read(buffer, 0, (int)Math.Min(buffer.Length, 65537 - data.Length))) > 0)
            data.Write(buffer, 0, read);
        input.Verify();
        if (data.Length != input.Stamp.Size || data.Length > 65536) throw new ReadIssueException("结果复制不完整或源文件刚刚发生了修改。");
        byte[] payload = data.ToArray();
        input.VerifyPath();
        input.Dispose();
        string? problem = verify?.Invoke(payload);
        if (problem is not null) throw new ReadIssueException(problem);
        string? stage = null;
        try
        {
            stage = Path.Combine(_folder, ".labarchive-result-" + Guid.NewGuid().ToString("N"));
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(data.GetBuffer(), 0, (int)data.Length);
                output.Flush(flushToDisk: true);
            }
            Check();
            if (SourceStamps.TryRead(source) != input.Stamp) throw new ReadIssueException("归档时源结果被移动、更改或替换。");
            for (int n = 1; n <= 999; n++)
            {
                string name = UniqueName(proposedName, n);
                Check();
                if (SourceStamps.TryRead(source) != input.Stamp) throw new ReadIssueException("归档时源结果被移动、更改或替换。");
                try
                {
                    System.IO.File.Move(stage!, Path.Combine(_folder, name), overwrite: false);
                    stage = null;
                    return Path.Combine(_folder, name);
                }
                catch (IOException error) when (n < 999 && (System.IO.File.Exists(Path.Combine(_folder, name)) || Directory.Exists(Path.Combine(_folder, name))))
                {
                    // A same-name result is never replaced. Other I/O failures are rethrown below.
                    if (error.HResult != unchecked((int)0x80070050) && error.HResult != unchecked((int)0x800700B7)) throw;
                }
            }
            throw new ReadIssueException("目标文件夹内同名结果太多。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReadIssueException("系统未能保存新结果；结果仍保留在原位置。");
        }
        finally
        {
            if (stage is not null) TryDeleteFile(stage);
        }
    }

    private static string UniqueName(string proposed, int number)
    {
        ValidateName(proposed);
        if (number == 1) return proposed;
        string extension = Path.GetExtension(proposed);
        string stem = Path.GetFileNameWithoutExtension(proposed);
        string suffix = $" ({number}){extension}";
        return BoundedStem(stem, 255 - Encoding.UTF8.GetByteCount(suffix)) + suffix;
    }

    internal static void ValidateName(string name)
    {
        string[] invalid = { "/", "\\", "\0", ":", "*", "?", "\"", "<", ">", "|" };
        string leaf = Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('.') || leaf != name || name.EndsWith('.') || name.EndsWith(' ') ||
            invalid.Any(name.Contains) || Encoding.UTF8.GetByteCount(name) > 255 ||
            Enum.GetNames<ConsoleColor>().Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ReadIssueException("结果文件名无效。");
        if (OperatingSystem.IsWindows() && Enum.GetNames<ReservedDevice>().Any(n => name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            throw new ReadIssueException("结果文件名无效。");
    }

    private enum ReservedDevice { CON, PRN, AUX, NUL, COM1, COM2, COM3, COM4, COM5, COM6, COM7, COM8, COM9, LPT1, LPT2, LPT3, LPT4, LPT5, LPT6, LPT7, LPT8, LPT9 }
    private static void TryDeleteFile(string path) { try { System.IO.File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

/// <summary>Binds one ImageJ handoff to the exact source file and experiment folder used at launch.</summary>
public sealed class ImageJReceipt
{
    public static readonly string[] Header = { "Image", "Scope", "Channel", "Slice", "Frame", "LengthUnit", "Area", "Mean", "Min", "Max", "StdDev" };
    private readonly ExperimentDestination _destination;
    private readonly SourceStamp _source;
    private readonly DirectoryIdentity _folder;
    internal ImageJReceipt(ExperimentDestination destination, SourceStamp source, DirectoryIdentity folder)
    {
        _destination = destination; _source = source; _folder = folder;
    }

    public string File => _destination.File;
    public string Folder => _destination.Folder;
    public bool IsCurrent
    {
        get
        {
            try
            {
                _destination.Check();
                return DirectoryIdentitySource.Default.TryGet(_destination.Folder) == _folder && SourceStamps.TryRead(File) == _source;
            }
            catch (ReadIssueException) { return false; }
        }
    }

    public static ImageJReceipt Create(string file, string root)
    {
        ExperimentDestination destination = ExperimentDestination.Create(file, root);
        SourceStamp source = SourceStamps.Read(file);
        DirectoryIdentity folder = DirectoryIdentitySource.Default.TryGet(destination.Folder) ?? throw new ReadIssueException("实验目录身份无法确认。");
        if (SourceStamps.TryRead(file) != source) throw new ReadIssueException("启动时原图发生变化，未启动测量。请重新打开原图。");
        return new ImageJReceipt(destination, source, folder);
    }

    public string Publish(string csv)
    {
        if (!Path.GetExtension(csv).Equals(".csv", StringComparison.OrdinalIgnoreCase)) throw new ReadIssueException("测量结果不是 CSV，未归档。");
        if (!IsCurrent) throw new ReadIssueException("原图已经移动、替换或修改，结果保留在临时位置，未写入实验目录。");
        byte[] bytes = SpecialistFiles.ReadAll(csv, 65536);
        if (bytes.Length == 0) throw new ReadIssueException("结果不是完整的 UTF-8 测量文件。");
        string? text = TextFile.TryDecode(bytes, ArchiveEncoding.Utf8);
        if (text is null || text.Contains('\0') || !text.EndsWith('\n')) throw new ReadIssueException("结果不是完整的 UTF-8 测量文件。");
        Verify(text, Path.GetFileName(File));
        if (!IsCurrent) throw new ReadIssueException("原图在归档期间发生变化，未保存结果。");
        return _destination.Put(csv, OutputName(File, csv), stagedBytes =>
        {
            string? staged = TextFile.TryDecode(stagedBytes, ArchiveEncoding.Utf8);
            if (staged is null || staged.Contains('\0') || !staged.EndsWith('\n'))
                throw new ReadIssueException("结果不是完整的 UTF-8 测量文件。");
            Verify(staged, Path.GetFileName(File));
            return null;
        });
    }

    public static string OutputName(string image, string payload)
    {
        string stem = ExperimentDestination.BoundedStem(Path.GetFileNameWithoutExtension(image).Trim(), 160);
        string key = Path.GetFileNameWithoutExtension(payload);
        string token = key.StartsWith("measurement-", StringComparison.Ordinal) ? key[12..] : "";
        bool safe = token.Length is > 0 and <= 45 && token.All(ch => ch is >= '0' and <= '9' || ch == '-');
        return (string.IsNullOrWhiteSpace(stem) || stem.StartsWith('.') ? "图像" : stem) + "-测量-" +
            (safe ? token : Guid.NewGuid().ToString("N")[..12]) + ".csv";
    }

    public static void Verify(string text, string image)
    {
        DelimitedTable table;
        try { table = DelimitedTable.Parse(new TextFile(text, ArchiveEncoding.Utf8, Array.Empty<byte>()), ','); }
        catch (ReadIssueException) { throw new ReadIssueException("测量 CSV 的表头或数据行不完整。"); }
        if (table.Rows.Count != 2 || !table.Rows[0].SequenceEqual(Header) || table.Rows[1].Count != Header.Length)
            throw new ReadIssueException("测量 CSV 的表头或数据行不完整。");
        IReadOnlyList<string> row = table.Rows[1];
        bool Positive(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0;
        bool Number(string value, out double number) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
        if (row[0] != image || row[1] is not ("whole-plane" or "area-roi") || !Positive(row[2]) || !Positive(row[3]) || !Positive(row[4]) ||
            row[5].Length == 0 || !Number(row[6], out double area) || !Number(row[7], out double mean) ||
            !Number(row[8], out double lo) || !Number(row[9], out double hi) || !Number(row[10], out double sd) ||
            area <= 0 || hi < lo || sd < 0 || !InMeasuredRange(mean, lo, hi))
            throw new ReadIssueException("测量结果与来源图像不一致，或包含无效数字。");
    }

    private static bool InMeasuredRange(double value, double lo, double hi)
    {
        if (value >= lo && value <= hi) return true;
        double tolerance = Math.Max(Math.Abs(lo), Math.Max(Math.Abs(hi), Math.Abs(value))) * 1e-9;
        return value < lo ? lo - value <= tolerance : value - hi <= tolerance;
    }
}

public sealed record ImageJDrainResult(IReadOnlyList<string> Files, IReadOnlyList<string> Pending, bool More);

/// <summary>Private-per-launch inbox. Partial, foreign, or malformed results are retained, never replayed.</summary>
public sealed class ImageJResultSpool
{
    private readonly ImageJReceipt _receipt;
    private readonly DirectoryIdentity _identity;
    private readonly object _gate = new();
    private readonly HashSet<string> _rejected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _delivered = new(StringComparer.OrdinalIgnoreCase);
    public string Folder { get; }

    public static ImageJResultSpool Create(string baseFolder, ImageJReceipt receipt)
    {
        _ = DirectoryIdentitySource.Default.TryGet(baseFolder) ?? throw new ReadIssueException("测量暂存目录不存在。");
        string folder = Path.Combine(baseFolder, "ImageJ-" + Guid.NewGuid().ToString("N"));
        try { Directory.CreateDirectory(folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new ReadIssueException("无法创建测量暂存目录。"); }
        var identity = DirectoryIdentitySource.Default.TryGet(folder) ?? throw new ReadIssueException("无法确认测量暂存目录身份。");
        return new ImageJResultSpool(receipt, folder, identity);
    }

    private ImageJResultSpool(ImageJReceipt receipt, string folder, DirectoryIdentity identity)
    {
        _receipt = receipt; Folder = folder; _identity = identity;
    }

    public ImageJDrainResult Drain(int limit = 24)
    {
        lock (_gate)
        {
            CheckFolder();
            string[] names = Directory.EnumerateFiles(Folder)
                .Select(p => Path.GetFileName(p)!)
                .Where(n => n!.StartsWith("measurement-", StringComparison.Ordinal) && n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) &&
                    !_rejected.Contains(n) && !_delivered.Contains(n))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray()!;
            int count = Math.Clamp(limit, 1, 128);
            var files = new List<string>(); var pending = new List<string>();
            foreach (string name in names.Take(count))
            {
                string path = Path.Combine(Folder, name);
                try
                {
                    CheckFolder();
                    SourceStamp before = SourceStamps.Read(path);
                    files.Add(_receipt.Publish(path));
                    _delivered.Add(name);
                    try
                    {
                        CheckFolder();
                        if (SourceStamps.TryRead(path) != before) throw new ReadIssueException("已归档的暂存项后来发生改变；不会删除新的文件。");
                        System.IO.File.Delete(path);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ReadIssueException)
                    { pending.Add(name + "：已归档，但无法清理暂存副本。"); }
                }
                catch (ReadIssueException error) { _rejected.Add(name); pending.Add(name + "：" + error.Message); }
            }
            return new ImageJDrainResult(files, pending, names.Length > count);
        }
    }

    public void RemoveIfEmpty()
    {
        lock (_gate)
        {
            CheckFolder();
            try { Directory.Delete(Folder, recursive: false); }
            catch (DirectoryNotFoundException) { throw new ReadIssueException("暂存目录已丢失，未处理其中任何结果。"); }
            catch (IOException) { /* Late, partial, rejected, or unknown files are intentionally retained. */ }
        }
    }

    private void CheckFolder()
    {
        if (DirectoryIdentitySource.Default.TryGet(Folder) != _identity)
            throw new ReadIssueException("测量暂存目录已被换成另一目录，未处理其中任何结果。");
    }
}

public sealed record ImageJRecoveryInventory(int Csv, int Partial, IReadOnlyList<string> Sessions);

public static class ImageJRecovery
{
    public static ImageJRecoveryInventory Read(string baseFolder)
    {
        if (!Directory.Exists(baseFolder) && !System.IO.File.Exists(baseFolder)) return new ImageJRecoveryInventory(0, 0, Array.Empty<string>());
        if (DirectoryIdentitySource.Default.TryGet(baseFolder) is null) throw new ReadIssueException("测量暂存目录不是普通文件夹，未打开。");
        int csv = 0, partial = 0;
        var sessions = new List<(string Path, DateTime Modified)>();
        foreach (string name in Directory.EnumerateDirectories(baseFolder).Select(p => Path.GetFileName(p)!))
        {
            if (!name!.StartsWith("ImageJ-", StringComparison.Ordinal) || !Guid.TryParseExact(name[7..], "N", out _)) continue;
            string folder = Path.Combine(baseFolder, name);
            if (DirectoryIdentitySource.Default.TryGet(folder) is null) continue;
            int before = csv + partial;
            foreach (string item in Directory.EnumerateFiles(folder).Select(p => Path.GetFileName(p)!))
            {
                if (!item!.StartsWith("measurement-", StringComparison.Ordinal)) continue;
                try
                {
                    if (SourceStamps.TryRead(Path.Combine(folder, item)) is null) continue;
                    if (item.EndsWith(".csv.part", StringComparison.OrdinalIgnoreCase)) partial++;
                    else if (item.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) csv++;
                }
                catch (ReadIssueException) { }
            }
            if (csv + partial > before) sessions.Add((folder, Directory.GetLastWriteTimeUtc(folder)));
        }
        return new ImageJRecoveryInventory(csv, partial, sessions.OrderByDescending(s => s.Modified).ThenBy(s => s.Path, StringComparer.OrdinalIgnoreCase).Select(s => s.Path).ToArray());
    }
}

/// <summary>
/// Optional external ImageJ/Fiji handoff. No ImageJ installation, Java runtime, macro protocol, or
/// result monitoring is assumed. Callers can launch ApplicationPath (or shell-open when null), then
/// explicitly Drain the spool. Merely opening an image never archives anything automatically.
/// </summary>
public sealed record ImageJLaunchRequest(string? ApplicationPath, string Arguments, string WorkingDirectory, bool UseShellExecute);

public sealed class ImageJHandoffPlan
{
    internal ImageJHandoffPlan(ImageJReceipt receipt, ImageJResultSpool spool, ImageJLaunchRequest request)
    { Receipt = receipt; Spool = spool; Request = request; }
    public ImageJReceipt Receipt { get; }
    public ImageJResultSpool Spool { get; }
    public ImageJLaunchRequest Request { get; }
}

public static class ImageJHandoff
{
    public static ImageJHandoffPlan Prepare(string file, string root, string? applicationPath = null)
    {
        string full = Path.GetFullPath(file);
        if (full.Contains('\n') || full.Contains('\r') || (applicationPath is not null && (applicationPath.Contains('\n') || applicationPath.Contains('\r'))))
            throw new ReadIssueException("路径包含换行符，不能安全交给外部应用。");
        if (applicationPath is not null)
        {
            _ = SourceStamps.Read(applicationPath);
            if (!Path.GetExtension(applicationPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                throw new ReadIssueException("请选择 ImageJ/Fiji 的 Windows 可执行文件。");
        }
        ImageJReceipt receipt = ImageJReceipt.Create(full, root);
        string baseFolder = Path.Combine(Path.GetTempPath(), "LabArchive-ImageJ-Spool");
        try { Directory.CreateDirectory(baseFolder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new ReadIssueException("无法创建测量暂存目录。"); }
        ImageJResultSpool spool = ImageJResultSpool.Create(baseFolder, receipt);
        return new ImageJHandoffPlan(receipt, spool, new ImageJLaunchRequest(applicationPath, full, receipt.Folder, true));
    }
}
