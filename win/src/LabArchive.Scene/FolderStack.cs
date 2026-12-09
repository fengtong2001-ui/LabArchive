using System.Text.Json.Serialization;

namespace LabArchive.Scene;

public enum FolderStackState
{
    Closed,
    Half,
    Open,
}

/// <summary>
/// A pile of folders. Closed piles show only a thickness strip; half-open piles fan up to
/// five sheets between -14 and +14 degrees around the left rear corner.
/// </summary>
public sealed class FolderStack : SceneObject
{
    public const double DefaultWidth = 400.0;

    public const double DefaultHeight = 350.0;

    public const int MaximumFanSheets = 5;

    public const double MinimumFanAngle = -14.0;

    public const double MaximumFanAngle = 14.0;

    public const double BaseThickness = 8.0;

    public const double ThicknessPerFolder = 1.5;

    public const double MaximumThickness = 64.0;

    public FolderStack()
    {
        Size = new Vec2(DefaultWidth, DefaultHeight);
        Layer = SceneLayer.Stacks;
    }

    public FolderStack(string id, string? label, Vec2 position, int count, FolderStackState state = FolderStackState.Closed)
        : this()
    {
        Id = id;
        Label = label;
        Position = position;
        Count = count;
        State = state;
    }

    /// <summary>Number of folders represented by this pile; drives the rendered thickness.</summary>
    public int Count { get; set; }

    public FolderStackState State { get; set; }

    /// <summary>Stack thickness in world units. Grows with the folder count and is capped.</summary>
    [JsonIgnore]
    public double Thickness => ThicknessFor(Count);

    /// <summary>The left rear corner of the pile, the pivot of the fan.</summary>
    [JsonIgnore]
    public Vec2 LeftRearCorner => Bounds.LeftRear;

    [JsonIgnore]
    public int VisibleFanSheets => Math.Clamp(Count, 0, MaximumFanSheets);

    /// <summary>Fan angles relative to the pile, evenly spread from -14 to +14 degrees.</summary>
    [JsonIgnore]
    public IReadOnlyList<double> FanAngles => AnglesFor(VisibleFanSheets);

    /// <summary>Absolute rotations of the fanned sheets, including the pile rotation.</summary>
    [JsonIgnore]
    public IReadOnlyList<double> FanRotations
    {
        get
        {
            IReadOnlyList<double> angles = FanAngles;
            var rotations = new double[angles.Count];
            for (int index = 0; index < angles.Count; index++) rotations[index] = Rotation + angles[index];
            return rotations;
        }
    }

    [JsonIgnore]
    public bool IsFanned => State != FolderStackState.Closed;

    public static double ThicknessFor(int count)
    {
        int safeCount = Math.Max(0, count);
        return Math.Min(MaximumThickness, BaseThickness + safeCount * ThicknessPerFolder);
    }

    /// <summary>Evenly spreads <paramref name="sheets"/> angles across -14 to +14 degrees.</summary>
    public static IReadOnlyList<double> AnglesFor(int sheets)
    {
        int count = Math.Clamp(sheets, 0, MaximumFanSheets);
        if (count == 0) return Array.Empty<double>();
        if (count == 1) return new[] { 0.0 };

        var angles = new double[count];
        double step = (MaximumFanAngle - MinimumFanAngle) / (count - 1);
        for (int index = 0; index < count; index++) angles[index] = MinimumFanAngle + index * step;
        return angles;
    }

    /// <summary>World position of the n-th fanned sheet, rotated around the left rear corner.</summary>
    public Vec2 FanSheetPosition(int index)
    {
        IReadOnlyList<double> angles = FanAngles;
        if (index < 0 || index >= angles.Count) throw new ArgumentOutOfRangeException(nameof(index));

        Vec2 pivot = LeftRearCorner;
        Vec2 center = Bounds.Center;
        Vec2 offset = (center - pivot).Rotate(angles[index]);
        return pivot + offset;
    }
}
