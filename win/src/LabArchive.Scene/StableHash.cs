using System.Text;

namespace LabArchive.Scene;

/// <summary>
/// Process-independent FNV-1a hashing. String.GetHashCode is randomized per process, so it
/// must never be used for layout decisions that have to survive restarts or round trips.
/// </summary>
public static class StableHash
{
    private const uint OffsetBasis = 2166136261;

    private const uint Prime = 16777619;

    public static uint Of(string value)
    {
        uint hash = OffsetBasis;
        foreach (byte current in Encoding.UTF8.GetBytes(value ?? string.Empty))
        {
            hash ^= current;
            hash *= Prime;
        }

        return hash;
    }

    /// <summary>Returns a deterministic value in [0, 1).</summary>
    public static double Unit(string value, int salt = 0)
    {
        uint hash = Of(value + "#" + salt.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return (hash & 0xFFFFFF) / 16777216.0;
    }

    /// <summary>Returns a deterministic value in [minimum, maximum).</summary>
    public static double Range(string value, double minimum, double maximum, int salt = 0) =>
        minimum + Unit(value, salt) * (maximum - minimum);

    /// <summary>Returns -1 or +1 deterministically.</summary>
    public static int Sign(string value, int salt = 0) => (Of(value + "#" + salt.ToString(System.Globalization.CultureInfo.InvariantCulture)) & 1) == 0 ? -1 : 1;
}
