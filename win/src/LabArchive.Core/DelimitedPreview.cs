using System.Text;

namespace LabArchive.Core;

/// <summary>
/// Read-only table preview. It is deliberately more permissive than the editor (it never throws on
/// odd quoting) and never renders a partial logical record when the text was cut short.
/// </summary>
public static class DelimitedPreview
{
    public const int RowLimit = 300;
    public const int ColumnLimit = 30;

    public static List<List<string>> Parse(
        string input, char separator, bool truncated = false,
        int rowLimit = RowLimit, int columnLimit = ColumnLimit)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quote = false, fieldStarted = false;
        string text = input.Replace("\r\n", "\n").Replace('\r', '\n');

        void FieldEnd()
        {
            if (row.Count <= columnLimit) row.Add(field.ToString());
            field.Clear();
            fieldStarted = false;
        }

        void RowEnd()
        {
            FieldEnd();
            rows.Add(row);
            row = new List<string>();
        }

        int i = 0;
        while (i < text.Length && rows.Count <= rowLimit)
        {
            char ch = text[i];
            int next = i + 1;
            if (ch == '"')
            {
                if (quote && next < text.Length && text[next] == '"')
                {
                    field.Append('"');
                    i = next + 1;
                    continue;
                }
                if (quote || !fieldStarted) { quote = !quote; fieldStarted = true; }
                else field.Append(ch);
            }
            else if (ch == separator && !quote) FieldEnd();
            else if (ch == '\n' && !quote) RowEnd();
            else { field.Append(ch); fieldStarted = true; }
            i = next;
        }

        if (!truncated && (fieldStarted || field.Length != 0 || row.Count != 0) && rows.Count <= rowLimit)
            RowEnd();
        return rows;
    }
}
