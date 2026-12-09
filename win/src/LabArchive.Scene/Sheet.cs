using System.Text.Json.Serialization;

namespace LabArchive.Scene;

public enum SheetVariant
{
    Flat,
    CurledCorner,
    Creased,
}

/// <summary>
/// One sheet of paper. Sheets are rotated rectangles inside the desk plane; their hit area is
/// the rotated polygon, never the enclosing axis-aligned box.
/// </summary>
public sealed class Sheet : SceneObject
{
    public const double DefaultWidth = 330.0;

    public const double DefaultHeight = 440.0;

    public const double MaximumRotation = 20.0;

    public const double ContentInsetHorizontal = 0.09;

    public const double ContentInsetVertical = 0.07;

    public const double CornerCurlFraction = 0.12;

    private static readonly int[] ThicknessValues = [4, 8, 16, 32];

    public Sheet()
    {
        Size = new Vec2(DefaultWidth, DefaultHeight);
        Layer = SceneLayer.PropsNear;
        Thickness = 4;
    }

    public Sheet(string id, string? label, Vec2 position, double rotation = 0, SheetVariant variant = SheetVariant.Flat, int thickness = 4)
        : this()
    {
        Id = id;
        Label = label;
        Position = position;
        Rotation = rotation;
        Variant = variant;
        Thickness = thickness;
    }

    public SheetVariant Variant { get; set; }

    /// <summary>Paper stock thickness in pixels at 1x: 4, 8, 16 or 32.</summary>
    public int Thickness { get; set; }

    /// <summary>Fraction of the sheet consumed by the curled lower-right corner.</summary>
    public double CornerCurl { get; set; } = CornerCurlFraction;

    /// <summary>Position of the diagonal crease in [0, 1], measured across the sheet.</summary>
    public double CreasePosition { get; set; } = 0.5;

    [JsonIgnore]
    public bool HasCornerCurl => Variant == SheetVariant.CurledCorner;

    [JsonIgnore]
    public bool HasCrease => Variant == SheetVariant.Creased;

    [JsonIgnore]
    public bool IsRotationValid => Math.Abs(Rotation) <= MaximumRotation + 1e-9;

    public static bool IsAllowedThickness(int thickness) => Array.IndexOf(ThicknessValues, thickness) >= 0;

    /// <summary>Snaps an arbitrary stock value to the nearest allowed 4/8/16/32 thickness.</summary>
    public static int NormalizeThickness(int thickness)
    {
        int best = ThicknessValues[0];
        int bestDistance = Math.Abs(thickness - best);
        foreach (int candidate in ThicknessValues)
        {
            int distance = Math.Abs(thickness - candidate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    public static double ClampRotation(double degrees) => Math.Clamp(degrees, -MaximumRotation, MaximumRotation);
}
