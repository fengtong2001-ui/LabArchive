using System.Text;

namespace LabArchive.Core;

/// <summary>
/// CSV/TSV model that keeps every untouched field exactly as it was written, so saving an edited
/// cell preserves the original quoting, delimiters and mixed record terminators.
/// </summary>
public sealed class DelimitedTable
{
    public const int MaxColumns = 128;
    public const int MaxRows = 5000;

    private readonly List<List<string>> _rows;
    private readonly List<List<string>> _rawRows;
    private readonly List<string> _terminators;

    private DelimitedTable(
        TextFile source,
        char separator,
        string newline,
        bool trailing,
        List<List<string>> rows,
        List<List<string>> rawRows,
        List<string> terminators)
    {
        Source = source;
        Separator = separator;
        Newline = newline;
        Trailing = trailing;
        _rows = rows;
        _rawRows = rawRows;
        _terminators = terminators;
    }

    public TextFile Source { get; }
    public char Separator { get; }
    public string Newline { get; }
    public bool Trailing { get; }
    public IReadOnlyList<IReadOnlyList<string>> Rows => _rows;

    public static DelimitedTable Load(string path)
    {
        TextFile source = TextFile.Load(path);
        char separator = DelimiterFor(Path.GetExtension(path).TrimStart('.'), source.Value);
        return Parse(source, separator);
    }

    /// <summary>
    /// Picks ';' only when the first logical record uses semicolons and no commas, so a quoted
    /// header that contains the other separator cannot mislead the choice.
    /// </summary>
    public static char DelimiterFor(string extension, string text)
    {
        if (extension.Equals("tsv", StringComparison.OrdinalIgnoreCase)) return '\t';
        bool quoted = false, comma = false, semicolon = false;
        foreach (char ch in text)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (IsNewline(ch)) break;
            if (ch == ',') comma = true;
            if (ch == ';') semicolon = true;
        }
        return semicolon && !comma ? ';' : ',';
    }

    public static DelimitedTable Parse(TextFile source, char separator)
    {
        string text = source.Value;
        int i = 0, fieldStart = 0;
        bool quoted = false, afterQuote = false;
        var field = new StringBuilder();
        var row = new List<string>();
        var rawRow = new List<string>();
        var table = new List<List<string>>();
        var rawTable = new List<List<string>>();
        var endings = new List<string>();

        void Push(int rawEnd)
        {
            row.Add(field.ToString());
            rawRow.Add(text[fieldStart..rawEnd]);
            field.Clear();
            afterQuote = false;
        }

        void Finish(int rawEnd, string ending)
        {
            Push(rawEnd);
            if (row.Count > MaxColumns || table.Count >= MaxRows)
                throw new ReadIssueException("表格超过可编辑上限（5,000 行或 128 列）；未改动原文件。");
            table.Add(row);
            rawTable.Add(rawRow);
            endings.Add(ending);
            row = new List<string>();
            rawRow = new List<string>();
        }

        while (i < text.Length)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; }
                    else { quoted = false; afterQuote = true; i++; }
                }
                else { field.Append(ch); i++; }
            }
            else if (ch == separator)
            {
                Push(i);
                fieldStart = i + 1;
                if (row.Count > MaxColumns) throw new ReadIssueException("表格超过 128 列。");
                i++;
            }
            else if (IsNewline(ch))
            {
                string ending = ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : ch.ToString();
                Finish(i, ending);
                fieldStart = i + ending.Length;
                i += ending.Length;
            }
            else if (afterQuote)
            {
                throw new ReadIssueException("发现不标准的引号。请用默认应用编辑，以免改坏原表。");
            }
            else if (ch == '"' && field.Length == 0)
            {
                quoted = true;
                i++;
            }
            else
            {
                field.Append(ch);
                i++;
            }
        }

        if (quoted) throw new ReadIssueException("发现未闭合的引号，已停止编辑。");
        if (field.Length != 0 || row.Count != 0 || afterQuote) Finish(text.Length, "");

        string newline = endings.FirstOrDefault(e => e.Length != 0) ?? "\n";
        bool trailing = endings.Count != 0 && endings[^1].Length != 0;
        return new DelimitedTable(source, separator, newline, trailing, table, rawTable, endings);
    }

    /// <summary>Non-empty cells keyed by address, matching the editor's change-set format.</summary>
    public IReadOnlyDictionary<string, string> Cells
    {
        get
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int r = 0; r < _rows.Count; r++)
            {
                for (int c = 0; c < _rows[r].Count; c++)
                {
                    string value = _rows[r][c];
                    if (value.Length != 0) result[GridAddress.Column(c) + (r + 1)] = value;
                }
            }
            return result;
        }
    }

    public byte[] Encoded(IReadOnlyDictionary<string, string> changes)
    {
        var next = _rows.Select(r => new List<string>(r)).ToList();
        foreach ((string key, string value) in changes)
        {
            var address = GridAddress.Parse(key) ?? throw new ReadIssueException("超出表格可编辑范围。");
            (int r, int c) = address;
            if (r >= MaxRows || c >= MaxColumns) throw new ReadIssueException("超出表格可编辑范围。");
            while (next.Count <= r) next.Add(new List<string>());
            while (next[r].Count <= c) next[r].Add("");
            next[r][c] = value;
        }

        var output = new StringBuilder();
        for (int r = 0; r < next.Count; r++)
        {
            var cells = new List<string>(next[r].Count);
            for (int c = 0; c < next[r].Count; c++)
            {
                string value = next[r][c];
                string? original = r < _rows.Count && c < _rows[r].Count ? _rawRows[r][c] : null;
                if (original is not null && _rows[r][c] == value)
                {
                    cells.Add(original);
                    continue;
                }
                bool quote = (original is { Length: > 0 } && original[0] == '"')
                    || value.Contains(Separator)
                    || (Separator == ';' && value.Contains(','))
                    || value.Contains('"')
                    || value.Any(IsNewline);
                cells.Add(quote ? "\"" + value.Replace("\"", "\"\"") + "\"" : value);
            }
            string joined = string.Join(Separator, cells);
            string originalEnding = r < _terminators.Count ? _terminators[r] : "";
            string ending = originalEnding.Length != 0
                ? originalEnding
                : (r + 1 < next.Count || Trailing ? Newline : "");
            // At end of file an unquoted empty record is indistinguishable from no record.
            output.Append(joined.Length == 0 && ending.Length == 0 ? "\"\"" : joined).Append(ending);
        }
        return Source.Encoded(output.ToString());
    }

    internal static bool IsNewline(char ch) =>
        ch is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029';
}
