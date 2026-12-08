namespace LabArchive.Core;

/// <summary>
/// Finder-like ordering: digit runs compare by numeric value and case is ignored, so
/// "图 2" sorts before "图 10" the way it does on macOS.
/// </summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static NaturalComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            char a = x[i], b = y[j];
            bool da = char.IsAsciiDigit(a), db = char.IsAsciiDigit(b);
            if (da && db)
            {
                int sa = i, sb = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                ReadOnlySpan<char> na = x.AsSpan(sa, i - sa).TrimStart('0');
                ReadOnlySpan<char> nb = y.AsSpan(sb, j - sb).TrimStart('0');
                if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                int byValue = na.SequenceCompareTo(nb);
                if (byValue != 0) return byValue;
                // Equal value: the shorter run keeps the earlier position ("a1" before "a01").
                if (i - sa != j - sb) return i - sa < j - sb ? -1 : 1;
                continue;
            }
            int byChar = char.ToUpperInvariant(a).CompareTo(char.ToUpperInvariant(b));
            if (byChar != 0) return byChar;
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
