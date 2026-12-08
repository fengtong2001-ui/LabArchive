namespace LabArchive.Core;

/// <summary>Spreadsheet-style addresses ("B2") used by the editor, the preview and change sets.</summary>
public static class GridAddress
{
    public static string Column(int index)
    {
        int n = index + 1;
        string output = "";
        while (n > 0)
        {
            n--;
            output = (char)('A' + n % 26) + output;
            n /= 26;
        }
        return output;
    }

    /// <summary>Zero-based (row, column), or null when the text is not a valid address.</summary>
    public static (int Row, int Column)? Parse(string key)
    {
        int column = 0, number = 0, part = 0;
        foreach (char ch in key)
        {
            if (ch is >= 'A' and <= 'Z' && part == 0)
            {
                column = column * 26 + (ch - 'A' + 1);
                if (column > 16384) return null;
            }
            else if (ch is >= '0' and <= '9')
            {
                part = 1;
                number = number * 10 + (ch - '0');
                if (number > 1048576) return null;
            }
            else
            {
                return null;
            }
        }
        if (number == 0 || column == 0) return null;
        return (number - 1, column - 1);
    }
}
